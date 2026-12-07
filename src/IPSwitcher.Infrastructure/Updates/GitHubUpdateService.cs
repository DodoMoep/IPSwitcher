using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using IPSwitcher.Core.Updates;

namespace IPSwitcher.Infrastructure.Updates;

/// <summary>Finds updates in the GitHub releases of the project. Sends nothing but the request itself.</summary>
public sealed partial class GitHubUpdateService : IUpdateService, IDisposable
{
    private const long MaxPackageBytes = 500 * 1024 * 1024;
    private const int MaxTextBytes = 5 * 1024 * 1024;

    private readonly UpdateOptions _options;
    private readonly HttpClient _client;

    public GitHubUpdateService(UpdateOptions options, HttpMessageHandler? handler = null)
    {
        _options = options;
        _client = new HttpClient(handler ?? new SocketsHttpHandler(), disposeHandler: true) { Timeout = TimeSpan.FromMinutes(30) };

        // GitHub rejects requests without a user agent.
        _client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("IPSwitcher", options.CurrentVersion.ToString()));
    }

    public bool IsConfigured => RepositoryPattern().IsMatch(_options.Repository);

    public SemanticVersion CurrentVersion => _options.CurrentVersion;

    public async Task<ReleaseInfo?> FindUpdateAsync(CancellationToken cancellationToken)
    {
        if (!IsConfigured)
        {
            throw new InvalidOperationException("No repository is configured.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            using var response = await _client.GetAsync(
                new Uri($"https://api.github.com/repos/{_options.Repository}/releases/latest"), HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            response.EnsureSuccessStatusCode();
            var release = Parse(await ReadLimitedAsync(response, MaxTextBytes, timeout.Token).ConfigureAwait(false));
            return release is not null && release.Version > CurrentVersion ? release : null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new HttpRequestException("The server did not answer in time.");
        }
    }

    public async Task<VerifiedUpdate> DownloadAsync(ReleaseInfo release, IProgress<double> progress, CancellationToken cancellationToken)
    {
        // The local name comes from the convention and not from the server, so it cannot point to another folder.
        var name = ReleaseFiles.GetName(_options.Kind, release.Version, _options.Architecture);
        var package = FindAsset(release, name);
        var checksums = FindAsset(release, ReleaseFiles.Checksums);
        if (package.Size > MaxPackageBytes)
        {
            throw new UpdateVerificationException("The package is unexpectedly large.");
        }

        string expected;
        using (var response = await GetAsync(checksums.Url, cancellationToken).ConfigureAwait(false))
        {
            var text = System.Text.Encoding.UTF8.GetString(await ReadLimitedAsync(response, MaxTextBytes, cancellationToken).ConfigureAwait(false));
            expected = ReleaseFiles.FindChecksum(text, name) ?? throw new UpdateVerificationException($"There is no checksum for {name}.");
        }

        Directory.CreateDirectory(_options.DownloadDirectory);
        var path = Path.Combine(_options.DownloadDirectory, name);
        var temporary = path + ".download";
        try
        {
            var actual = await DownloadAsync(package, temporary, progress, cancellationToken).ConfigureAwait(false);
            if (actual != expected)
            {
                throw new UpdateVerificationException("The checksum of the download does not match.");
            }

            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }

        return new VerifiedUpdate(path, expected, _options.Kind, release.Version);
    }

    public void StartInstaller(VerifiedUpdate update)
    {
        if (update.Kind != PackageKind.Installer)
        {
            throw new InvalidOperationException("Only an installer can be started.");
        }

        // While this handle is open, nobody can replace the file between the check and the start.
        using var file = new FileStream(update.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (Convert.ToHexString(SHA256.HashData(file)) != update.Sha256)
        {
            throw new UpdateVerificationException("The installer was changed after the download.");
        }

        // Checksum and package come from the same place. Once the app is signed, the signature proves the origin.
        var ownPublisher = Environment.ProcessPath is { } own ? Authenticode.GetTrustedPublisher(own) : null;
        if (ownPublisher is not null && Authenticode.GetTrustedPublisher(update.Path) != ownPublisher)
        {
            throw new UpdateVerificationException("The installer is not signed by the publisher of this app.");
        }

        using var process = Process.Start(new ProcessStartInfo(update.Path) { UseShellExecute = true });
    }

    public void Dispose() => _client.Dispose();

    internal static ReleaseInfo? Parse(byte[] json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (!SemanticVersion.TryParse(root.GetProperty("tag_name").GetString(), out var version))
            {
                return null;
            }

            var notes = root.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String ? body.GetString()! : string.Empty;
            var assets = root.GetProperty("assets").EnumerateArray()
                .Select(a => new ReleaseAsset(
                    a.GetProperty("name").GetString()!, new Uri(a.GetProperty("browser_download_url").GetString()!), a.GetProperty("size").GetInt64()))
                .ToList();
            return new ReleaseInfo(version, notes, assets);
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentNullException)
        {
            throw new HttpRequestException("The server sent an unexpected answer.", exception);
        }
    }

    private ReleaseAsset FindAsset(ReleaseInfo release, string name)
    {
        var asset = release.Assets.FirstOrDefault(a => a.Name == name) ?? throw new UpdateVerificationException($"The release does not contain {name}.");
        var expectedPath = $"/{_options.Repository}/releases/download/";
        return asset.Url.Scheme == Uri.UriSchemeHttps && asset.Url.Host == "github.com"
            && asset.Url.AbsolutePath.StartsWith(expectedPath, StringComparison.OrdinalIgnoreCase)
            ? asset
            : throw new UpdateVerificationException("The download address does not belong to the project.");
    }

    /// <summary>GitHub redirects downloads to its storage. The handler never follows a redirect from HTTPS to HTTP.</summary>
    private async Task<HttpResponseMessage> GetAsync(Uri url, CancellationToken cancellationToken)
    {
        var response = await _client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        return response.EnsureSuccessStatusCode();
    }

    private async Task<string> DownloadAsync(ReleaseAsset asset, string path, IProgress<double> progress, CancellationToken cancellationToken)
    {
        using var response = await GetAsync(asset.Url, cancellationToken).ConfigureAwait(false);
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var target = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[128 * 1024];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > asset.Size)
            {
                throw new UpdateVerificationException("The download is larger than announced.");
            }

            hash.AppendData(buffer, 0, read);
            await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            progress.Report((double)total / asset.Size);
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static async Task<byte[]> ReadLimitedAsync(HttpResponseMessage response, int limit, CancellationToken cancellationToken)
    {
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var result = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (result.Length + read > limit)
            {
                throw new HttpRequestException("The answer is too large.");
            }

            result.Write(buffer, 0, read);
        }

        return result.ToArray();
    }

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9-]*/[A-Za-z0-9._-]+\z")]
    private static partial Regex RepositoryPattern();
}

using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IPSwitcher.Core.Updates;
using IPSwitcher.Infrastructure.Storage;
using IPSwitcher.Infrastructure.Updates;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

public sealed class UpdateTests : IDisposable
{
    private const string Setup = "IPSwitcher-Setup-v1.1.0-x64.exe";
    private const string Base = "https://github.com/owner/IPSwitcher/releases/download/v1.1.0/";

    private readonly TemporaryDirectory _directory = new();
    private readonly FakeServer _server = new();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose() => _directory.Dispose();

    [Theory]
    [InlineData("v1.1.0", true)]
    [InlineData("v1.0.0", false)]
    [InlineData("v0.9.0", false)]
    [InlineData("nightly", false)]
    public async Task Finds_only_newer_versions(string tag, bool expected)
    {
        Publish(tag);
        using var service = Service();
        Assert.Equal(expected, await service.FindUpdateAsync(Cancel) is not null);
    }

    [Fact]
    public async Task Handles_a_project_without_releases_and_server_errors()
    {
        using var service = Service();
        Assert.Null(await service.FindUpdateAsync(Cancel));
        _server.Responses["https://api.github.com/repos/owner/IPSwitcher/releases/latest"] = (HttpStatusCode.OK, "[]"u8.ToArray());
        await Assert.ThrowsAsync<HttpRequestException>(() => service.FindUpdateAsync(Cancel));
        _server.Responses["https://api.github.com/repos/owner/IPSwitcher/releases/latest"] = (HttpStatusCode.Forbidden, []);
        await Assert.ThrowsAsync<HttpRequestException>(() => service.FindUpdateAsync(Cancel));
    }

    [Theory]
    [InlineData("")]
    [InlineData("owner")]
    [InlineData("owner/name/extra")]
    [InlineData("../x")]
    [InlineData("owner/na me")]
    public async Task Never_connects_without_a_valid_repository(string repository)
    {
        using var service = Service(repository);
        Assert.False(service.IsConfigured);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.FindUpdateAsync(Cancel));
        Assert.Empty(_server.Requests);
    }

    [Theory]
    [InlineData(PackageKind.Installer, "x64", Setup)]
    [InlineData(PackageKind.Portable, "arm64", "IPSwitcher-Portable-v1.1.0-arm64.zip")]
    public async Task Downloads_and_verifies_the_matching_package(PackageKind kind, string architecture, string name)
    {
        var content = Publish("v1.1.0");
        using var service = Service(kind: kind, architecture: architecture);
        var update = await service.DownloadAsync((await service.FindUpdateAsync(Cancel))!, new Progress<double>(), Cancel);
        Assert.Equal((name, kind), (Path.GetFileName(update.Path), update.Kind));
        Assert.Equal(content, await File.ReadAllBytesAsync(update.Path, Cancel));
        Assert.Single(Directory.GetFiles(_directory.Path));
    }

    [Fact]
    public async Task Deletes_a_package_with_a_wrong_checksum()
    {
        Publish("v1.1.0");
        _server.Responses[Base + Setup] = (HttpStatusCode.OK, "evil"u8.ToArray());
        await AssertRejectedAsync();
    }

    [Fact]
    public async Task Rejects_a_package_without_checksum()
    {
        Publish("v1.1.0");
        _server.Responses[Base + ReleaseFiles.Checksums] = (HttpStatusCode.OK, "nothing here"u8.ToArray());
        await AssertRejectedAsync();
    }

    [Fact]
    public async Task Rejects_more_data_than_announced()
    {
        Publish("v1.1.0");
        _server.Responses[Base + Setup] = (HttpStatusCode.OK, new byte[100_000]);
        await AssertRejectedAsync();
    }

    [Theory]
    [InlineData("http://github.com/owner/IPSwitcher/releases/download/v1.1.0/")]
    [InlineData("https://example.com/owner/IPSwitcher/releases/download/v1.1.0/")]
    [InlineData("https://github.com/other/IPSwitcher/releases/download/v1.1.0/")]
    public async Task Rejects_foreign_download_addresses(string address)
    {
        Publish("v1.1.0", address);
        await AssertRejectedAsync();
        Assert.Single(_server.Requests);
    }

    [Fact]
    public async Task Does_not_start_an_installer_that_was_changed_afterwards()
    {
        Publish("v1.1.0");
        using var service = Service();
        var update = await service.DownloadAsync((await service.FindUpdateAsync(Cancel))!, new Progress<double>(), Cancel);
        await File.AppendAllTextAsync(update.Path, "x", Cancel);
        Assert.Throws<UpdateVerificationException>(() => service.StartInstaller(update));
        Assert.Throws<InvalidOperationException>(() => service.StartInstaller(update with { Kind = PackageKind.Portable }));
    }

    [Theory]
    [InlineData("{0}  a.exe", true)]
    [InlineData("{0} *a.exe", true)]
    [InlineData("{0}  b.exe\r\n{0}  a.exe\r\n", true)]
    [InlineData("{0}  a.exe\n{0}  a.exe", false)]
    [InlineData("{0}  a.exe.bak", false)]
    [InlineData("1234  a.exe", false)]
    [InlineData("", false)]
    public void Reads_checksum_files(string format, bool expected)
    {
        var hash = new string('a', 64);
        Assert.Equal(expected ? hash.ToUpperInvariant() : null, ReleaseFiles.FindChecksum(format.Replace("{0}", hash, StringComparison.Ordinal), "a.exe"));
    }

    [Fact]
    public void Recognizes_signatures()
    {
        var dotnet = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
        Assert.SkipUnless(File.Exists(dotnet), "No signed program available.");
        Assert.Contains("O=Microsoft Corporation", Authenticode.GetTrustedPublisher(dotnet), StringComparison.Ordinal);

        // A changed copy still carries the certificate, but the signature no longer fits.
        var copy = _directory.File("dotnet.exe");
        var content = File.ReadAllBytes(dotnet);
        content[content.Length / 2] ^= 0xFF;
        File.WriteAllBytes(copy, content);
        Assert.Null(Authenticode.GetTrustedPublisher(copy));
        File.WriteAllText(_directory.File("plain.exe"), "x");
        Assert.Null(Authenticode.GetTrustedPublisher(_directory.File("plain.exe")));
    }

    [Fact]
    public void A_marker_file_selects_the_portable_mode()
    {
        Assert.False(AppPaths.IsPortable(_directory.Path));
        File.WriteAllText(_directory.File("portable.txt"), string.Empty);
        Assert.True(AppPaths.IsPortable(_directory.Path));
        Assert.Equal(_directory.File("data"), AppPaths.ForProgram(_directory.Path).Root);
    }

    private async Task AssertRejectedAsync()
    {
        using var service = Service();
        var release = await service.FindUpdateAsync(Cancel);
        await Assert.ThrowsAsync<UpdateVerificationException>(() => service.DownloadAsync(release!, new Progress<double>(), Cancel));
        Assert.Empty(Directory.GetFiles(_directory.Path));
    }

    private GitHubUpdateService Service(string repository = "owner/IPSwitcher", PackageKind kind = PackageKind.Installer, string architecture = "x64") =>
        new(new UpdateOptions(repository, new SemanticVersion(1, 0, 0), kind, architecture, _directory.Path), _server);

    private byte[] Publish(string tag, string address = Base)
    {
        var content = Encoding.UTF8.GetBytes("package content");
        string[] names = [Setup, "IPSwitcher-Portable-v1.1.0-arm64.zip"];
        var checksums = Encoding.UTF8.GetBytes(string.Concat(names.Select(n => $"{Convert.ToHexStringLower(SHA256.HashData(content))}  {n}\n")));
        _server.Responses[address + ReleaseFiles.Checksums] = (HttpStatusCode.OK, checksums);
        foreach (var name in names)
        {
            _server.Responses[address + name] = (HttpStatusCode.OK, content);
        }

        _server.Responses["https://api.github.com/repos/owner/IPSwitcher/releases/latest"] = (HttpStatusCode.OK, JsonSerializer.SerializeToUtf8Bytes(new
        {
            tag_name = tag,
            body = "Notes",
            assets = names.Append(ReleaseFiles.Checksums).Select(n => new { name = n, browser_download_url = address + n, size = n == ReleaseFiles.Checksums ? checksums.Length : content.Length }),
        }));
        return content;
    }

    private sealed class FakeServer : HttpMessageHandler
    {
        public Dictionary<string, (HttpStatusCode Status, byte[] Content)> Responses { get; } = [];

        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!.ToString());
            var (status, content) = Responses.GetValueOrDefault(request.RequestUri.ToString(), (HttpStatusCode.NotFound, []));
            return Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent(content) });
        }

        /// <summary>Several services share this server in one test.</summary>
        protected override void Dispose(bool disposing)
        {
        }
    }
}

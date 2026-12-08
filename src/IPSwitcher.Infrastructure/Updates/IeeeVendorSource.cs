using System.Net.Http.Headers;
using System.Text;
using IPSwitcher.Core.Scanning;

namespace IPSwitcher.Infrastructure.Updates;

/// <summary>The public lists of the IEEE Registration Authority. Sends nothing but the request itself.</summary>
public sealed class IeeeVendorSource : IVendorSource, IDisposable
{
    private const int MaxListBytes = 30 * 1024 * 1024;

    private static readonly Uri[] _lists =
    [
        new("https://standards-oui.ieee.org/oui/oui.csv"),
        new("https://standards-oui.ieee.org/oui28/mam.csv"),
        new("https://standards-oui.ieee.org/oui36/oui36.csv"),
    ];

    private static readonly TimeSpan _timeout = TimeSpan.FromMinutes(2);

    private readonly HttpClient _client;

    public IeeeVendorSource(string version, HttpMessageHandler? handler = null)
    {
        _client = new HttpClient(handler ?? new SocketsHttpHandler(), disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
        _client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("IPSwitcher", version));
    }

    public async Task<IReadOnlyList<VendorList>> DownloadAsync(CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(_timeout);
        var result = new List<VendorList>();
        try
        {
            foreach (var url in _lists)
            {
                using var response = await _client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                var content = await LimitedContent.ReadAsync(response, MaxListBytes, limit.Token).ConfigureAwait(false);
                result.Add(new(VendorCsv.Parse(Encoding.UTF8.GetString(content)), response.Content.Headers.LastModified));
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new HttpRequestException("The server did not answer in time.");
        }
        catch (IOException exception)
        {
            throw new HttpRequestException(exception.Message, exception);
        }

        return result;
    }

    public async Task<IReadOnlyList<VendorList>> ReadFilesAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        var result = new List<VendorList>();
        foreach (var path in paths)
        {
            var file = new FileInfo(path);
            if (file.Length > MaxListBytes)
            {
                throw new InvalidDataException("The file is too large.");
            }

            var text = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            result.Add(new(VendorCsv.Parse(text), file.LastWriteTimeUtc));
        }

        return result;
    }

    public void Dispose() => _client.Dispose();
}

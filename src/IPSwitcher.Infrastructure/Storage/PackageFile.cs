using System.Text.Json;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Models;

namespace IPSwitcher.Infrastructure.Storage;

public sealed class PackageFile : IPackageFile
{
    /// <summary>Thousands of profiles fit in; anything larger is not an export.</summary>
    private const long MaxBytes = 20 * 1024 * 1024;

    public async Task<ExportPackage> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        if (new FileInfo(path).Length > MaxBytes)
        {
            throw new InvalidDataException("The file is too large.");
        }

        var content = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        try
        {
            var package = JsonDocumentStore<ExportPackage>.Parse(path, content, []);
            return package.Kind == ExportPackage.ExpectedKind ? package : throw new InvalidDataException("The file is not an export.");
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException(exception.Message, exception);
        }
    }

    public Task WriteAsync(string path, ExportPackage package, CancellationToken cancellationToken = default) =>
        new JsonDocumentStore<ExportPackage>(path, () => package).SaveAsync(package, cancellationToken);
}

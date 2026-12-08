using System.Text;
using IPSwitcher.Core.Abstractions;

namespace IPSwitcher.Infrastructure.Storage;

public sealed class ExportFile : IExportFile
{
    public Task WriteAsync(string path, string text, bool withByteOrderMark, CancellationToken cancellationToken = default)
    {
        var encoding = new UTF8Encoding(withByteOrderMark);
        return AtomicFile.WriteAsync(Path.GetFullPath(path), (byte[])[.. encoding.GetPreamble(), .. encoding.GetBytes(text)], cancellationToken);
    }
}

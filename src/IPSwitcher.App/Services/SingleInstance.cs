using System.Security.Cryptography;
using System.Text;

namespace IPSwitcher.App.Services;

/// <summary>Ensures one instance per data directory and user session.</summary>
public sealed class SingleInstance : IDisposable
{
    private readonly EventWaitHandle _signal;
    private RegisteredWaitHandle? _registration;

    public SingleInstance(string dataDirectory)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(dataDirectory.ToUpperInvariant())))[..16];
        _signal = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\IPSwitcher-{hash}", out var isFirst);
        IsFirst = isFirst;
        if (isFirst)
        {
            _registration = ThreadPool.RegisterWaitForSingleObject(
                _signal, (_, _) => Activated?.Invoke(this, EventArgs.Empty), null, Timeout.Infinite, executeOnlyOnce: false);
        }
    }

    /// <summary>Another instance was started. Raised on a thread pool thread.</summary>
    public event EventHandler? Activated;

    public bool IsFirst { get; }

    public void ActivateFirst() => _signal.Set();

    public void Dispose()
    {
        _registration?.Unregister(null);
        _registration = null;
        _signal.Dispose();
    }
}

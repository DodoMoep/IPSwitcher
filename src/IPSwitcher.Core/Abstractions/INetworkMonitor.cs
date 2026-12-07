using IPSwitcher.Core.Models;

namespace IPSwitcher.Core.Abstractions;

/// <summary>Keeps an up-to-date list of all adapters.</summary>
public interface INetworkMonitor
{
    /// <summary>Raised on any thread, only if something visible has changed.</summary>
    event EventHandler? Changed;

    IReadOnlyList<NetworkAdapterInfo> Adapters { get; }

    Task RefreshAsync();
}

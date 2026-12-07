using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Ipc;
using IPSwitcher.Core.Models;

namespace IPSwitcher.Core.Abstractions;

/// <summary>Reads adapters and their configuration. Must work without administrator rights.</summary>
public interface INetworkReader
{
    Task<IReadOnlyList<NetworkAdapterInfo>> GetAdaptersAsync(CancellationToken cancellationToken = default);

    Task<NetworkAdapterInfo?> GetAdapterAsync(Guid interfaceGuid, CancellationToken cancellationToken = default);
}

/// <summary>
/// Changes exactly one interface. Requires administrator rights and is used only by the elevated helper.
/// </summary>
public interface INetworkWriter
{
    Task ExecuteAsync(Guid interfaceGuid, ConfigurationStep step);

    Task AddRouteAsync(Guid interfaceGuid, StaticRoute route);

    Task SetAdapterEnabledAsync(Guid interfaceGuid, bool enabled);

    Task RenameAdapterAsync(Guid interfaceGuid, string newName);

    Task RenewDhcpLeaseAsync(Guid interfaceGuid);
}

/// <summary>Runs one operation in the elevated helper.</summary>
public interface IPrivilegedNetworkClient
{
    /// <param name="saveBackup">
    /// Stores the state captured by the helper. The helper changes nothing until this has completed successfully.
    /// </param>
    Task<OperationResult> ExecuteAsync(HelperRequest request, Func<InterfaceSnapshot, Task> saveBackup);
}

public interface IRemoteSessionDetector
{
    /// <summary>True if changing the adapter might cut off a remote desktop connection to this computer.</summary>
    bool MayCarryRemoteSession(NetworkAdapterInfo adapter);
}

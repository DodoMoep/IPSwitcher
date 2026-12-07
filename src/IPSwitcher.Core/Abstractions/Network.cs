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
    Task<OperationResult> ExecuteAsync(HelperRequest request, IChangeParticipant participant);
}

/// <summary>What the helper needs from the app while a change is running.</summary>
public interface IChangeParticipant
{
    /// <summary>Stores the state captured by the helper, which changes nothing until this has completed successfully.</summary>
    Task SaveBackupAsync(InterfaceSnapshot snapshot);

    /// <summary>Asks whether to keep the change.</summary>
    /// <param name="cancellationToken">Cancelled when the helper has decided by itself because the time is up.</param>
    Task<bool> ConfirmAsync(TimeSpan timeLimit, CancellationToken cancellationToken);
}

public interface IRemoteSessionDetector
{
    /// <summary>True if changing the adapter might cut off a remote desktop connection to this computer.</summary>
    bool MayCarryRemoteSession(NetworkAdapterInfo adapter);
}

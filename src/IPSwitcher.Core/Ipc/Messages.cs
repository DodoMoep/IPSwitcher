using System.Text.Json.Serialization;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Models;

namespace IPSwitcher.Core.Ipc;

/// <summary>Messages from the app to the helper. The set of types is closed on purpose.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(ApplyConfigurationRequest), "applyConfiguration")]
[JsonDerivedType(typeof(SetAdapterStateRequest), "setAdapterState")]
[JsonDerivedType(typeof(RenameAdapterRequest), "renameAdapter")]
[JsonDerivedType(typeof(RenewDhcpLeaseRequest), "renewDhcpLease")]
[JsonDerivedType(typeof(BackupAcknowledgement), "backupAcknowledgement")]
public abstract record AppMessage;

public abstract record HelperRequest : AppMessage
{
    public required Guid InterfaceGuid { get; init; }
}

public sealed record ApplyConfigurationRequest : HelperRequest
{
    public required InterfaceTarget Target { get; init; }
}

public sealed record SetAdapterStateRequest : HelperRequest
{
    public required bool Enabled { get; init; }
}

public sealed record RenameAdapterRequest : HelperRequest
{
    public required string NewName { get; init; }
}

public sealed record RenewDhcpLeaseRequest : HelperRequest;

public sealed record BackupAcknowledgement : AppMessage
{
    public required bool Saved { get; init; }
}

/// <summary>Messages from the helper to the app.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(BackupCreated), "backupCreated")]
[JsonDerivedType(typeof(OperationCompleted), "operationCompleted")]
public abstract record HelperMessage;

public sealed record BackupCreated : HelperMessage
{
    public required InterfaceSnapshot Snapshot { get; init; }
}

public sealed record OperationCompleted : HelperMessage
{
    public required OperationResult Result { get; init; }
}

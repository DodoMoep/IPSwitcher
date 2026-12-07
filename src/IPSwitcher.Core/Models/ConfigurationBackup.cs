namespace IPSwitcher.Core.Models;

public enum ChangeReason
{
    ProfileApplied,
    ManualChange,
    DhcpEnabled,
    Restore,
    AddressesAdded,
    AddressesRemoved,
    AdapterEnabled,
    AdapterDisabled,
    AdapterRenamed,
    LeaseRenewed,
}

public sealed record ConfigurationBackup
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>The change this backup was taken for.</summary>
    public required ChangeReason Reason { get; init; }

    public string? ProfileName { get; init; }

    public required InterfaceSnapshot Snapshot { get; init; }
}

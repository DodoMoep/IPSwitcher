namespace IPSwitcher.Core.Models;

/// <summary>A completed change. If it altered the configuration, it shares its ID with the backup taken for it.</summary>
public sealed record HistoryEntry
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public required DateTimeOffset CreatedAt { get; init; }

    public required ChangeReason Reason { get; init; }

    public string? ProfileName { get; init; }

    public required InterfaceIdentity Interface { get; init; }

    /// <summary>Null for operations that do not touch the configuration, such as renaming.</summary>
    public InterfaceSnapshot? Before { get; init; }

    public InterfaceSnapshot? After { get; init; }

    public required OperationStatus Status { get; init; }

    public OperationErrorCode? Error { get; init; }

    public string? ErrorDetail { get; init; }

    public IReadOnlyList<OperationWarning> Warnings { get; init; } = [];
}

/// <summary>
/// Remembers a change whose confirmation is outstanding. It survives a crash or restart, after which the app can
/// offer to restore the backup.
/// </summary>
public sealed record PendingChange
{
    public Guid? BackupId { get; init; }
}

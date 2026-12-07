namespace IPSwitcher.Core.Models;

public enum OperationStatus
{
    Succeeded,
    FailedNothingChanged,
    FailedRolledBack,
    FailedRollbackIncomplete,

    /// <summary>Applied, then undone because the user asked for it.</summary>
    RevertedOnRequest,

    /// <summary>Applied, then undone because nobody confirmed it in time or the app disappeared.</summary>
    RevertedUnconfirmed,

    /// <summary>The operation failed or the connection to the helper was lost; the resulting state is not known.</summary>
    Unknown,
}

public enum OperationErrorCode
{
    InvalidRequest,
    InterfaceNotFound,
    InterfaceDisabled,
    Ipv6Unavailable,
    BackupFailed,
    ChangeFailed,
    VerificationFailed,
    ElevationDeclined,
    HelperUnavailable,
    HelperConnectionLost,
}

public enum OperationWarningCode
{
    DuplicateAddress,
    NoDhcpLease,
    StaticRouteLost,
}

public sealed record OperationWarning(OperationWarningCode Code, string? Value = null);

public sealed record OperationResult
{
    public required OperationStatus Status { get; init; }

    public OperationErrorCode? Error { get; init; }

    /// <summary>Technical detail, typically the message from Windows.</summary>
    public string? ErrorDetail { get; init; }

    public IReadOnlyList<OperationWarning> Warnings { get; init; } = [];

    /// <summary>Steps performed by the helper, which does not write log files itself.</summary>
    public IReadOnlyList<string> Log { get; init; } = [];

    /// <summary>Configuration after the operation, if it could be read.</summary>
    public InterfaceSnapshot? FinalState { get; init; }

    public bool IsSuccess => Status == OperationStatus.Succeeded;

    public static OperationResult NothingChanged(OperationErrorCode error, string? detail = null) =>
        new() { Status = OperationStatus.FailedNothingChanged, Error = error, ErrorDetail = detail };
}

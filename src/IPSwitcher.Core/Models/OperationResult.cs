namespace IPSwitcher.Core.Models;

public enum OperationStatus
{
    Succeeded,
    FailedNothingChanged,
    FailedRolledBack,
    FailedRollbackIncomplete,

    /// <summary>The operation failed or the connection to the helper was lost; the resulting state is not known.</summary>
    Unknown,
}

public enum OperationErrorCode
{
    InvalidRequest,
    InterfaceNotFound,
    InterfaceDisabled,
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

    public bool IsSuccess => Status == OperationStatus.Succeeded;

    public static OperationResult NothingChanged(OperationErrorCode error, string? detail = null) =>
        new() { Status = OperationStatus.FailedNothingChanged, Error = error, ErrorDetail = detail };
}

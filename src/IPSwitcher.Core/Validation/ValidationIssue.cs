namespace IPSwitcher.Core.Validation;

public enum ValidationCode
{
    NameRequired,
    NameTooLong,
    NothingConfigured,
    AddressRequired,
    TooManyEntries,
    InvalidAddress,
    AddressNotAssignable,
    InvalidPrefixLength,
    AddressIsNetworkAddress,
    AddressIsBroadcastAddress,
    DuplicateAddress,
    InvalidGateway,
    GatewayEqualsAddress,
    GatewayOutsideSubnets,
    InvalidMetric,
    DnsServerRequired,
    InvalidDnsServer,
    DuplicateDnsServer,
    InvalidDnsSuffix,
    InvalidRoute,
}

public enum ValidationSeverity
{
    Error,
    Warning,
}

public enum ValidationField
{
    General,
    Name,
    Addresses,
    Gateway,
    GatewayMetric,
    InterfaceMetric,
    DnsServers,
    DnsSuffix,
    Routes,
}

/// <param name="Index">Position within a list field.</param>
public sealed record ValidationIssue(
    ValidationCode Code,
    ValidationField Field,
    string? Value = null,
    int? Index = null,
    ValidationSeverity Severity = ValidationSeverity.Error);

public static class ValidationIssueExtensions
{
    public static bool HasErrors(this IEnumerable<ValidationIssue> issues) =>
        issues.Any(issue => issue.Severity == ValidationSeverity.Error);
}

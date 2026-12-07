namespace IPSwitcher.Core.Validation;

public enum ValidationCode
{
    NameRequired,
    NameTooLong,
    NameInUse,
    DescriptionTooLong,
    NothingConfigured,
    AddressRequired,
    TooManyEntries,
    InvalidAddress,
    AddressNotAssignable,
    InvalidPrefixLength,
    InvalidIpv6Address,
    InvalidIpv6PrefixLength,
    InvalidIpv6Gateway,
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
    InvalidRouteDestination,
    RouteIsDefaultRoute,
    RouteHasHostBits,
    InvalidRouteNextHop,
    DuplicateRoute,
    RouteNextHopOutsideSubnets,
    ConflictingModes,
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
    Description,
    Addresses,
    Gateway,
    GatewayMetric,
    Ipv6Addresses,
    Ipv6Gateway,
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

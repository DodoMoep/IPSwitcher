using IPSwitcher.Core.Models;

namespace IPSwitcher.Core.Validation;

public static class ProfileValidator
{
    public const int MaxNameLength = 100;

    public const int MaxDescriptionLength = 2000;

    /// <summary>The range Windows offers in its own dialogs.</summary>
    public const int MaxMetric = 9999;

    public static IReadOnlyList<ValidationIssue> Validate(NetworkProfile profile)
    {
        var issues = new List<ValidationIssue>();
        if (string.IsNullOrWhiteSpace(profile.Name))
        {
            issues.Add(new(ValidationCode.NameRequired, ValidationField.Name));
        }
        else if (profile.Name.Length > MaxNameLength)
        {
            issues.Add(new(ValidationCode.NameTooLong, ValidationField.Name));
        }

        if (profile.Description.Length > MaxDescriptionLength)
        {
            issues.Add(new(ValidationCode.DescriptionTooLong, ValidationField.Description));
        }

        issues.AddRange(ValidateSettings(profile.Ipv4, profile.Dns, profile.Ipv6, profile.Routes));
        return issues;
    }

    public static IReadOnlyList<ValidationIssue> ValidateSettings(
        Ipv4Settings ipv4, DnsSettings dns, Ipv6Settings? ipv6 = null, IReadOnlyList<StaticRoute>? routes = null)
    {
        ipv6 ??= new Ipv6Settings();
        routes ??= [];
        var issues = new List<ValidationIssue>();
        if (ipv4.Mode == Ipv4Mode.Static)
        {
            if (ipv4.Addresses.Count == 0)
            {
                issues.Add(new(ValidationCode.AddressRequired, ValidationField.Addresses));
            }

            issues.AddRange(ConfigurationRules.Addresses(ipv4.Addresses));
            if (!string.IsNullOrEmpty(ipv4.Gateway))
            {
                issues.AddRange(ConfigurationRules.Gateway(ipv4.Gateway, ipv4.Addresses));
                issues.AddRange(ConfigurationRules.Metric(ipv4.GatewayMetric, ValidationField.GatewayMetric, 0, MaxMetric));
            }
        }

        if (ipv4.InterfaceMetric.Mode == MetricMode.Manual)
        {
            issues.AddRange(ConfigurationRules.Metric(ipv4.InterfaceMetric.Value ?? 0, ValidationField.InterfaceMetric, 1, MaxMetric));
        }

        if (ipv6.Mode == Ipv6Mode.Static)
        {
            if (ipv6.Addresses.Count == 0)
            {
                issues.Add(new(ValidationCode.AddressRequired, ValidationField.Ipv6Addresses));
            }

            issues.AddRange(ConfigurationRules.Ipv6Addresses(ipv6.Addresses));
            if (!string.IsNullOrEmpty(ipv6.Gateway))
            {
                issues.AddRange(ConfigurationRules.Ipv6Gateway(ipv6.Gateway, ipv6.Addresses));
            }
        }

        if (dns.Mode == DnsMode.Manual)
        {
            if (dns.Servers.Count == 0)
            {
                issues.Add(new(ValidationCode.DnsServerRequired, ValidationField.DnsServers));
            }

            issues.AddRange(ConfigurationRules.DnsServers(dns.Servers));
        }

        issues.AddRange(ConfigurationRules.DnsSuffix(dns.Suffix));
        issues.AddRange(ConfigurationRules.ProfileRoutes(routes, ipv4.Mode == Ipv4Mode.Static ? ipv4.Addresses : [], MaxMetric));

        if (routes.Count == 0 && ipv4.Mode == Ipv4Mode.Unchanged && ipv6.Mode == Ipv6Mode.Unchanged && ipv4.InterfaceMetric.Mode == MetricMode.Unchanged
            && dns is { Mode: DnsMode.Unchanged, Suffix: null, RegisterAddresses: null })
        {
            issues.Add(new(ValidationCode.NothingConfigured, ValidationField.General, Severity: ValidationSeverity.Warning));
        }

        return issues;
    }
}

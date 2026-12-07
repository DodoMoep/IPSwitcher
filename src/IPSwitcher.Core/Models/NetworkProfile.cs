namespace IPSwitcher.Core.Models;

public enum Ipv4Mode
{
    Unchanged,
    Dhcp,
    Static,
}

public enum MetricMode
{
    Unchanged,
    Automatic,
    Manual,
}

public enum DnsMode
{
    Unchanged,
    Automatic,
    Manual,
}

public sealed record MetricSetting(MetricMode Mode, int? Value = null)
{
    public static readonly MetricSetting Unchanged = new(MetricMode.Unchanged);
}

public sealed record Ipv4Settings
{
    public Ipv4Mode Mode { get; init; }

    public IReadOnlyList<Ipv4AddressEntry> Addresses { get; init; } = [];

    public string? Gateway { get; init; }

    public int? GatewayMetric { get; init; }

    public MetricSetting InterfaceMetric { get; init; } = MetricSetting.Unchanged;
}

public sealed record DnsSettings
{
    public DnsMode Mode { get; init; }

    public IReadOnlyList<string> Servers { get; init; } = [];

    /// <summary>Null leaves the suffix unchanged, an empty string removes it.</summary>
    public string? Suffix { get; init; }

    /// <summary>Null leaves the registration setting unchanged.</summary>
    public bool? RegisterAddresses { get; init; }
}

public sealed record NetworkProfile
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Name { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    public InterfaceIdentity? PreferredInterface { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset ModifiedAt { get; init; }

    public DateTimeOffset? LastUsedAt { get; init; }

    public Ipv4Settings Ipv4 { get; init; } = new();

    public DnsSettings Dns { get; init; } = new();
}

namespace IPSwitcher.Core.Models;

public enum Ipv4Mode
{
    Unchanged,
    Dhcp,
    Static,
}

public enum Ipv6Mode
{
    Unchanged,

    /// <summary>No manual addresses or gateways; the network configures the interface.</summary>
    Automatic,

    /// <summary>Manual addresses in addition to those configured by the network, as in the Windows dialogs.</summary>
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

/// <summary>Whether a change is undone unless the user confirms it in time.</summary>
public enum ConfirmationMode
{
    /// <summary>As chosen in the application settings.</summary>
    Default,
    Always,
    Never,
}

public enum ProfileColor
{
    None,
    Blue,
    Teal,
    Green,
    Yellow,
    Orange,
    Red,
    Purple,
}

public enum ProfileIcon
{
    None,
    Home,
    Office,
    Server,
    Router,
    Tools,
    Lab,
}

public sealed record MetricSetting(MetricMode Mode, int? Value = null)
{
    public static readonly MetricSetting Unchanged = new(MetricMode.Unchanged);
}

public sealed record Ipv4Settings
{
    public Ipv4Mode Mode { get; init; }

    public IReadOnlyList<AddressEntry> Addresses { get; init; } = [];

    public string? Gateway { get; init; }

    public int? GatewayMetric { get; init; }

    public MetricSetting InterfaceMetric { get; init; } = MetricSetting.Unchanged;
}

public sealed record Ipv6Settings
{
    public Ipv6Mode Mode { get; init; }

    public IReadOnlyList<AddressEntry> Addresses { get; init; } = [];

    public string? Gateway { get; init; }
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

    public Guid? CategoryId { get; init; }

    public ProfileColor Color { get; init; }

    public ProfileIcon Icon { get; init; }

    public bool IsFavorite { get; init; }

    public InterfaceIdentity? PreferredInterface { get; init; }

    public ConfirmationMode Confirmation { get; init; }

    /// <summary>Scan that is offered after the profile was applied. It may not exist any more.</summary>
    public Guid? ScanProfileId { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset ModifiedAt { get; init; }

    public DateTimeOffset? LastUsedAt { get; init; }

    public Ipv4Settings Ipv4 { get; init; } = new();

    public Ipv6Settings Ipv6 { get; init; } = new();

    public DnsSettings Dns { get; init; } = new();

    public IReadOnlyList<StaticRoute> Routes { get; init; } = [];
}

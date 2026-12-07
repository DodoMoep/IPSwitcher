using System.Globalization;
using IPSwitcher.App.Localization;
using IPSwitcher.Core.Models;
using Wpf.Ui.Controls;

namespace IPSwitcher.App.ViewModels;

public sealed record DetailRow(string Label, string Value);

/// <summary>Display form of an adapter. Created anew whenever the adapter changes.</summary>
public sealed class AdapterItem(NetworkAdapterInfo adapter)
{
    public NetworkAdapterInfo Adapter { get; } = adapter;

    public string Name => Adapter.Name;

    public string Description => Adapter.Identity.Description;

    public string StatusText => Loc.Of(Adapter.Status);

    public bool IsConnected => Adapter.IsConnected;

    public bool IsConfigurable => Adapter.Configuration is not null;

    public bool UsesDhcp => Adapter.Configuration?.Ipv4.DhcpEnabled == true;

    public bool CanEnableDhcp => IsConfigurable && !UsesDhcp;

    public bool CanEnable => Adapter.Status == AdapterStatus.Disabled;

    public bool CanDisable => Adapter.Status is AdapterStatus.Connected or AdapterStatus.Disconnected;

    public string AddressText => Adapter switch
    {
        { IsConnected: true, Ipv4Addresses.Count: > 0 } => string.Join(", ", Adapter.Ipv4Addresses.Select(a => $"{a.Address}/{a.PrefixLength}")),
        { IsConnected: false, Configuration.Ipv4.StaticAddresses: { Count: > 0 } configured } => string.Join(", ", configured),
        _ => Loc.Get("Value_NoAddress"),
    };

    public string AssignmentText => Adapter.Configuration is null ? string.Empty : Loc.Get(UsesDhcp ? "Value_Dhcp" : "Value_Static");

    public string Summary => string.Join(" · ", new[] { StatusText, IsConfigurable ? AddressText : string.Empty }.Where(t => t.Length > 0));

    public SymbolRegular Icon => Adapter.Kind switch
    {
        AdapterKind.Wireless => SymbolRegular.Wifi124,
        AdapterKind.Cellular => SymbolRegular.CellularData124,
        AdapterKind.Bluetooth => SymbolRegular.Bluetooth24,
        AdapterKind.Virtual => SymbolRegular.VirtualNetwork20,
        _ => Adapter.IsConnected ? SymbolRegular.PlugConnected24 : SymbolRegular.PlugDisconnected24,
    };

    /// <summary>Read out by screen readers for list entries.</summary>
    public override string ToString() => Name;

    public IReadOnlyList<DetailRow> Details => [.. GetDetails()
        .Where(d => !string.IsNullOrEmpty(d.Value))
        .Select(d => new DetailRow(Loc.Get(d.Key), d.Value!))];

    /// <summary>Everything shown for the adapter as plain text.</summary>
    public string ToReport() => string.Join(
        Environment.NewLine,
        Details
            .Select(d => $"{d.Label}: {d.Value.Replace(Environment.NewLine, ", ", StringComparison.Ordinal)}")
            .Prepend(Name));

    private IEnumerable<(string Key, string? Value)> GetDetails()
    {
        yield return ("Detail_Description", Description);
        yield return ("Detail_Status", StatusText);
        yield return ("Detail_Speed", Adapter.SpeedBitsPerSecond is { } speed ? Describe.Speed(speed) : null);
        if (Adapter.Configuration is { } configuration)
        {
            var dns = configuration.Dns;
            yield return ("Detail_Dhcp", AssignmentText);
            yield return ("Detail_Ipv4", IsConnected ? Lines(Adapter.Ipv4Addresses.Select(Describe.AddressWithMask)) : AddressText);
            yield return ("Detail_Gateway", Lines(Adapter.Ipv4Gateways.Union(configuration.Ipv4.Gateways.Select(g => g.NextHop))) ?? Loc.Get("Common_None"));
            yield return ("Detail_Dns", Lines(Adapter.DnsServers) ?? Loc.Get("Common_None"));
            yield return ("Detail_DnsAssignment", Loc.Get(dns.StaticIpv4Servers.Count + dns.StaticIpv6Servers.Count == 0 ? "Value_Automatic" : "Value_Static"));
            yield return ("Detail_DnsSuffix", dns.Suffix);
            yield return ("Detail_Ipv6", Lines(configuration.Ipv6?.Addresses.Select(a => $"{a.Address}/{a.PrefixLength}") ?? []));
            yield return ("Detail_Ipv6Gateway", Lines(configuration.Ipv6?.Gateways.Select(g => g.NextHop) ?? []));
            yield return ("Detail_Metric", Loc.Format(configuration.Ipv4.AutomaticMetric ? "Value_MetricAutomatic" : "Value_MetricManual", configuration.Ipv4.InterfaceMetric));
            yield return ("Detail_Routes", Lines(configuration.StaticRoutes.Select(r => $"{r.DestinationPrefix} → {r.NextHop}")));
        }

        yield return ("Detail_Mac", Adapter.MacAddress);
        yield return ("Detail_Guid", Adapter.Id.ToString("B").ToUpperInvariant());
        yield return ("Detail_Index", Adapter.InterfaceIndex.ToString(CultureInfo.InvariantCulture));
    }

    private static string? Lines(IEnumerable<string> values)
    {
        var text = string.Join(Environment.NewLine, values);
        return text.Length == 0 ? null : text;
    }
}

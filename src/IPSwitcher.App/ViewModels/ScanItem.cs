using System.Globalization;
using IPSwitcher.App.Localization;
using IPSwitcher.Core.Net;
using IPSwitcher.Core.Scanning;

namespace IPSwitcher.App.ViewModels;

/// <summary>Display form of a scan result. Replaced whenever the address is checked again.</summary>
/// <param name="previous">What was shown for the address before.</param>
/// <param name="note">What the user wrote about the device.</param>
/// <param name="known">When the device was seen in earlier scans; null if never.</param>
public sealed class ScanItem(ScanResult result, string? vendor, ScanItem? previous = null, DeviceNote? note = null, KnownDevice? known = null)
{
    public ScanResult Result { get; } = result;

    /// <summary>As a number, because text would put .10 before .2.</summary>
    public uint SortKey { get; } = Ipv4.TryParse(result.Address, out var value) ? value : 0;

    /// <summary>Stays true if a device does not answer any more, so that it does not vanish from the table unnoticed.</summary>
    public bool WasFound { get; } = result.Status == HostStatus.Reachable || result.FullName is not null || previous?.WasFound == true;

    /// <summary>True if the device is in none of the stored scans.</summary>
    public bool IsNew => known is null && WasFound;

    public DeviceNote? Note => note;

    public string CustomName => note?.Name ?? string.Empty;

    public string CustomDescription => note?.Description ?? string.Empty;

    public string Address => Result.Address;

    public string StatusText { get; } = Loc.Of(result.Status);

    public string HostName { get; } = result.HostName ?? string.Empty;

    public string FullName => Result.FullName ?? string.Empty;

    public string Mac => Result.MacAddress ?? string.Empty;

    public string Vendor { get; } = MacAddress.IsLocallyAdministered(result.MacAddress) ? Loc.Get("Scan_LocalMac") : vendor ?? string.Empty;

    public long? Milliseconds => Result.Milliseconds;

    public string TimeText => Milliseconds switch
    {
        null => string.Empty,
        0 => "< 1 ms",
        { } value => $"{value} ms",
    };

    public int OpenPortCount => Result.Ports?.Open.Count ?? 0;

    public string OpenPortsText { get; } = PortList.Format(result.Ports?.Open ?? []);

    /// <summary>What usually belongs to the open ports, and what the device announces itself.</summary>
    public string ServicesText { get; } = string.Join(
        ", ",
        (result.Ports?.Open ?? []).Select(KnownPorts.GetService).OfType<string>()
            .Concat(result.Services.Select(s => s.Type.Split('.')[0].TrimStart('_')))
            .Distinct(StringComparer.OrdinalIgnoreCase));

    public string MethodText { get; } = string.Join(", ", result.DetectedBy.Select(m => Loc.Of(m)));

    public string InterfaceName => Result.InterfaceName;

    public DateTimeOffset CheckedAt => Result.CheckedAt;

    public string CheckedText => FormatTime(CheckedAt);

    public DateTimeOffset? FirstSeenAt { get; } = known?.FirstSeenAt ?? previous?.FirstSeenAt ?? (result.Status == HostStatus.Reachable ? result.CheckedAt : null);

    public string FirstSeenText => FormatTime(FirstSeenAt);

    public DateTimeOffset? LastSeenAt { get; } = result.Status == HostStatus.Reachable ? result.CheckedAt : previous?.LastSeenAt ?? known?.LastSeenAt;

    public string LastSeenText => FormatTime(LastSeenAt);

    /// <summary>Everything that is known, without empty values.</summary>
    public IReadOnlyList<DetailRow> Details => [.. GetDetails().Where(d => !string.IsNullOrEmpty(d.Value)).Select(d => new DetailRow(d.Label, d.Value!))];

    public bool Contains(string search) =>
        new[] { Address, HostName, FullName, Mac, Vendor, StatusText, MethodText, OpenPortsText, ServicesText, CustomName, CustomDescription }
            .Any(t => t.Contains(search, StringComparison.CurrentCultureIgnoreCase));

    public string ToReport() => string.Join(
        Environment.NewLine, Details.Select(d => $"{d.Label}: {d.Value.Replace(Environment.NewLine, ", ", StringComparison.Ordinal)}"));

    public ExportedDevice ToExport(int? prefixLength) => new()
    {
        Address = Address,
        PrefixLength = prefixLength,
        Status = Result.Status,
        Name = ToNull(CustomName),
        Description = ToNull(CustomDescription),
        HostName = Result.HostName,
        FullName = Result.FullName,
        MacAddress = Result.MacAddress,
        Vendor = MacAddress.IsLocallyAdministered(Result.MacAddress) ? null : ToNull(Vendor),
        Milliseconds = Milliseconds,
        NetBiosName = Result.NetBios?.ComputerName,
        NetBiosGroup = Result.NetBios?.Group,
        MdnsName = Result.MdnsName,
        Services = Result.Services,
        Ports = Result.Ports,
        DetectedBy = Result.DetectedBy,
        InterfaceName = InterfaceName,
        FirstSeenAt = FirstSeenAt,
        LastSeenAt = LastSeenAt,
        CheckedAt = CheckedAt,
    };

    /// <summary>Read out by screen readers for rows.</summary>
    public override string ToString() => $"{Address} {HostName}".TrimEnd();

    private static string? ToNull(string text) => text.Length == 0 ? null : text;

    /// <summary>The date matters only for results of other days.</summary>
    private static string FormatTime(DateTimeOffset? time) =>
        time?.LocalDateTime is { } local ? local.ToString(local.Date == DateTime.Today ? "T" : "g", CultureInfo.CurrentCulture) : string.Empty;

    private static string FormatPort(int port) =>
        KnownPorts.GetService(port) is { } service ? string.Create(CultureInfo.InvariantCulture, $"{port} ({service})") : port.ToString(CultureInfo.InvariantCulture);

    private static string FormatService(AnnouncedService service) =>
        service.Port is { } port ? Loc.Format("Device_Service", service.Name, service.Type, port) : $"{service.Name} ({service.Type})";

    private IEnumerable<(string Label, string? Value)> GetDetails()
    {
        yield return (Loc.Get("Tools_Address"), Address);
        yield return (Loc.Get("Detail_Status"), Result.IsComplete ? StatusText : $"{StatusText} · {Loc.Get("Device_Incomplete")}");
        yield return (Loc.Get("Scan_HostName"), HostName);
        yield return (Loc.Get("Device_DnsName"), FullName);
        yield return (Loc.Get("Device_NetBiosName"), Result.NetBios?.ComputerName);
        yield return (Loc.Get(Result.NetBios is { IsDomainController: true } ? "Device_Domain" : "Device_Group"), Result.NetBios?.Group);
        yield return (Loc.Get("Device_MdnsName"), Result.MdnsName);
        yield return (Loc.Get("Detail_Mac"), Mac);
        yield return (Loc.Get("Scan_Vendor"), Vendor);
        foreach (var method in Result.UsedMethods)
        {
            var text = !Result.DetectedBy.Contains(method) ? Loc.Get(method == DetectionMethod.Tcp ? "Device_NoOpenPort" : "HostStatus_NoAnswer")
                : method == DetectionMethod.Ping ? Loc.Format("Device_AnsweredIn", TimeText)
                : Loc.Get(method == DetectionMethod.Tcp ? "Device_HasOpenPort" : "Device_Answered");
            yield return (Loc.Of(method), text);
        }

        if (Result.Ports is { } ports)
        {
            yield return (Loc.Get("Scan_OpenPorts"), string.Join(", ", ports.Open.Select(FormatPort)));
            yield return (Loc.Get("Device_ClosedPorts"), ports.Closed);
            yield return (Loc.Get("Device_SilentPorts"), ports.NoAnswer);
            yield return (Loc.Get("Device_UncheckedPorts"), ports.NotChecked);
        }

        yield return (Loc.Get("Device_Announced"), string.Join(Environment.NewLine, Result.Services.Select(FormatService)));
        yield return (Loc.Get("Apply_Interface"), InterfaceName);
        yield return (Loc.Get("Scan_FirstSeen"), FirstSeenText);
        yield return (Loc.Get("Scan_LastSeen"), LastSeenText);
        yield return (Loc.Get("Scan_CheckedAt"), CheckedText);
    }
}

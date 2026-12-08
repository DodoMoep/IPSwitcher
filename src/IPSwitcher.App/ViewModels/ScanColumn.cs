using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using IPSwitcher.App.Localization;
using IPSwitcher.Core.Scanning;

namespace IPSwitcher.App.ViewModels;

/// <summary>A column of the result table that can be hidden and moved.</summary>
/// <param name="name">Property the column is sorted by. It is stored in the settings and must not change.</param>
/// <param name="getText">Content of the column in an export.</param>
public sealed partial class ScanColumn(string name, string header, bool isVisible, Func<ScanItem, string> getText) : ObservableObject
{
    public string Name => name;

    public string Header => header;

    /// <summary>Without an address nobody could tell the rows apart.</summary>
    public bool CanHide => name != nameof(ScanItem.SortKey);

    public string GetText(ScanItem item) => getText(item);

    [ObservableProperty]
    public partial bool IsVisible { get; set; } = isVisible;

    /// <summary>All columns in the stored order. Those added by an update follow at the end.</summary>
    public static IReadOnlyList<ScanColumn> Create(IReadOnlyList<ColumnSetting> stored)
    {
        ScanColumn[] all =
        [
            new(nameof(ScanItem.SortKey), Loc.Get("Tools_Address"), true, i => i.Address),
            new(nameof(ScanItem.StatusText), Loc.Get("Detail_Status"), true, i => i.StatusText),
            new(nameof(ScanItem.HostName), Loc.Get("Scan_HostName"), true, i => i.HostName),
            new(nameof(ScanItem.CustomName), Loc.Get("Scan_CustomName"), true, i => i.CustomName),
            new(nameof(ScanItem.Mac), Loc.Get("Detail_Mac"), true, i => i.Mac),
            new(nameof(ScanItem.Vendor), Loc.Get("Scan_Vendor"), true, i => i.Vendor),
            new(nameof(ScanItem.Milliseconds), Loc.Get("Scan_Time"), true, i => i.TimeText),
            new(nameof(ScanItem.OpenPortCount), Loc.Get("Scan_OpenPorts"), true, i => i.OpenPortsText),
            new(nameof(ScanItem.ServicesText), Loc.Get("Scan_Services"), true, i => i.ServicesText),
            new(nameof(ScanItem.MethodText), Loc.Get("Scan_Method"), true, i => i.MethodText),
            new(nameof(ScanItem.FullName), "FQDN", true, i => i.FullName),
            new(nameof(ScanItem.CustomDescription), Loc.Get("Editor_Description"), false, i => i.CustomDescription),
            new(nameof(ScanItem.InterfaceName), Loc.Get("Apply_Interface"), false, i => i.InterfaceName),
            new(nameof(ScanItem.FirstSeenAt), Loc.Get("Scan_FirstSeen"), false, i => FormatTime(i.FirstSeenAt)),
            new(nameof(ScanItem.LastSeenAt), Loc.Get("Scan_LastSeen"), false, i => FormatTime(i.LastSeenAt)),
            new(nameof(ScanItem.CheckedAt), Loc.Get("Scan_CheckedAt"), false, i => FormatTime(i.CheckedAt)),
        ];
        var known = stored.DistinctBy(s => s.Name).Where(s => all.Any(c => c.Name == s.Name)).ToList();
        foreach (var setting in known)
        {
            var column = all.Single(c => c.Name == setting.Name);
            column.IsVisible = setting.IsVisible || !column.CanHide;
        }

        return [.. all.OrderBy(c => known.FindIndex(s => s.Name == c.Name) is var index and >= 0 ? index : int.MaxValue)];
    }

    private static string FormatTime(DateTimeOffset? time) => time?.LocalDateTime.ToString("g", CultureInfo.CurrentCulture) ?? string.Empty;
}

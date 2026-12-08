using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using IPSwitcher.App.Localization;
using IPSwitcher.Core.Scanning;

namespace IPSwitcher.App.ViewModels;

public enum ScanExportScope
{
    Filtered,
    Selected,
    Reachable,
    All,
}

/// <summary>Choice of what to export from the results of a scan, and how.</summary>
public sealed partial class ScanExportViewModel : ObservableObject
{
    private readonly Dictionary<ScanExportScope, IReadOnlyList<ScanItem>> _items;

    public ScanExportViewModel(ScanExportFormat format, IReadOnlyCollection<ScanItem> all, Func<ScanItem, bool> isVisible, IReadOnlyCollection<ScanItem> selected)
    {
        Format = format;
        _items = new()
        {
            [ScanExportScope.Filtered] = [.. all.Where(isVisible)],
            [ScanExportScope.Selected] = [.. selected],
            [ScanExportScope.Reachable] = [.. all.Where(i => i.Result.Status == HostStatus.Reachable)],
            [ScanExportScope.All] = [.. all],
        };
        Scopes = [.. _items.Where(i => i.Value.Count > 0).Select(i => new Option<ScanExportScope>(i.Key, $"{Loc.Of(i.Key)} ({i.Value.Count:N0})"))];

        // Whoever has selected several rows most likely wants to export exactly these.
        Scope = selected.Count > 1 ? ScanExportScope.Selected : Scopes[0].Value;
    }

    public IReadOnlyList<Option<ScanExportFormat>> Formats { get; } = Options.Of<ScanExportFormat>();

    public IReadOnlyList<Option<ScanExportScope>> Scopes { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Hint))]
    public partial ScanExportFormat Format { get; set; }

    [ObservableProperty]
    public partial ScanExportScope Scope { get; set; }

    public string Hint => Loc.Get(Format == ScanExportFormat.Json ? "ScanExport_AllFields" : "ScanExport_VisibleColumns");

    /// <param name="columns">Visible columns in their order.</param>
    /// <param name="prefixLength">Prefix length of the local network for addresses in it.</param>
    public string CreateText(DateTimeOffset now, DateTimeOffset? startedAt, string ranges, IReadOnlyList<ScanColumn> columns, Func<ScanItem, int?> prefixLength)
    {
        var items = _items[Scope].OrderBy(i => i.SortKey).ToList();
        if (Format == ScanExportFormat.Json)
        {
            return new ScanExport { ExportedAt = now, StartedAt = startedAt, Ranges = ranges, Devices = [.. items.Select(i => i.ToExport(prefixLength(i)))] }.ToJson();
        }

        string[] headers = [.. columns.Select(c => c.Header)];
        var rows = items.Select(i => (IReadOnlyList<string>)[.. columns.Select(c => c.GetText(i))]);
        return Format == ScanExportFormat.Csv
            ? TableExport.ToCsv(headers, rows, CultureInfo.CurrentCulture.TextInfo.ListSeparator)
            : TableExport.ToHtml(
                Loc.Get("ScanExport_Title"),
                [Loc.Format("ScanExport_Range", ranges), Loc.Format("ScanExport_Started", startedAt?.LocalDateTime), Loc.Format("ScanExport_Count", items.Count)],
                headers,
                rows,
                Loc.Get("Common_LanguageCode"));
    }
}

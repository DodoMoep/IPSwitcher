using System.Collections;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Localization;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Scanning;

namespace IPSwitcher.App.ViewModels;

public sealed class ScanHistoryItem(ScanSummary scan)
{
    public ScanSummary Scan => scan;

    public DateTimeOffset StartedAt => scan.StartedAt;

    public string StartedText { get; } = scan.StartedAt.LocalDateTime.ToString("g", CultureInfo.CurrentCulture);

    public TimeSpan Duration => scan.Duration;

    public string DurationText { get; } = Describe.Duration(scan.Duration);

    public string ProfileName => scan.ProfileName ?? string.Empty;

    public string InterfaceName => scan.Configuration.Interface?.Name ?? string.Empty;

    public string Ranges => scan.Configuration.Ranges;

    public string Methods { get; } = Describe.Methods(scan.Configuration.Options);

    public int FoundCount => scan.FoundCount;

    public string StatusText { get; } = Loc.Of(scan.End);

    public bool Contains(string search) =>
        new[] { StartedText, ProfileName, InterfaceName, Ranges, Methods, StatusText, scan.Configuration.SourceAddress ?? string.Empty }
            .Any(t => t.Contains(search, StringComparison.CurrentCultureIgnoreCase));

    /// <summary>Read out by screen readers for rows.</summary>
    public override string ToString() => $"{StartedText} {Ranges}";
}

public sealed partial class ScanHistoryViewModel(ScannerViewModel scanner, ScanHistoryService history, IUserInterface ui) : ObservableObject
{
    private IReadOnlyList<ScanHistoryItem> _all = [];

    /// <summary>Raised when the window should close.</summary>
    public event EventHandler? Finished;

    [ObservableProperty]
    public partial IReadOnlyList<ScanHistoryItem> Items { get; private set; } = [];

    [ObservableProperty]
    public partial string Search { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EmptyText { get; private set; } = string.Empty;

    partial void OnSearchChanged(string value) => Update();

    private static bool HasOne(IList? selection) => selection is { Count: 1 };

    private static bool HasTwo(IList? selection) => selection is { Count: 2 };

    private static bool HasAny(IList? selection) => selection is { Count: > 0 };

    public void NotifySelectionChanged()
    {
        ShowCommand.NotifyCanExecuteChanged();
        RepeatCommand.NotifyCanExecuteChanged();
        CompareCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
    }

    private void Update()
    {
        Items = [.. _all.Where(i => i.Contains(Search.Trim()))];
        EmptyText = Items.Count > 0 ? string.Empty : Loc.Get(_all.Count == 0 ? "ScanHistory_Empty" : "ScanHistory_NoMatch");
    }

    private async Task<ScanRecord?> ReadAsync(object? item)
    {
        var record = await history.LoadAsync(((ScanHistoryItem)item!).Scan.Id);
        if (record is null)
        {
            await ui.ShowErrorAsync(Loc.Get("Error_Title"), Loc.Get("ScanHistory_Unreadable"));
        }

        return record;
    }

    private async Task<bool> IsFreeAsync()
    {
        if (scanner.IsScanning)
        {
            await ui.ShowErrorAsync(Loc.Get("ScanHistory_Title"), Loc.Get("Scan_StillRunning"));
        }

        return !scanner.IsScanning;
    }

    [RelayCommand]
    private void Open() => ui.ShowScanHistory(this);

    [RelayCommand]
    private async Task LoadAsync()
    {
        _all = [.. (await history.LoadAsync()).Select(s => new ScanHistoryItem(s))];
        Update();
    }

    /// <summary>Puts the results into the table of the scanner.</summary>
    [RelayCommand(CanExecute = nameof(HasOne))]
    private async Task ShowAsync(IList? selection)
    {
        if (await IsFreeAsync() && await ReadAsync(selection![0]) is { } record)
        {
            await scanner.ShowAsync(record);
            Finished?.Invoke(this, EventArgs.Empty);
        }
    }

    [RelayCommand(CanExecute = nameof(HasOne))]
    private async Task RepeatAsync(IList? selection)
    {
        if (await IsFreeAsync())
        {
            var scan = ((ScanHistoryItem)selection![0]!).Scan;
            Finished?.Invoke(this, EventArgs.Empty);
            await scanner.RepeatAsync(scan.Configuration);
        }
    }

    [RelayCommand(CanExecute = nameof(HasTwo))]
    private async Task CompareAsync(IList? selection)
    {
        var ordered = selection!.Cast<ScanHistoryItem>().OrderBy(i => i.StartedAt).ToList();
        if (await ReadAsync(ordered[0]) is { } before && await ReadAsync(ordered[1]) is { } after)
        {
            ui.ShowComparison(new ScanComparisonViewModel(before, after));
        }
    }

    [RelayCommand(CanExecute = nameof(HasAny))]
    private async Task DeleteAsync(IList? selection)
    {
        var ids = selection!.Cast<ScanHistoryItem>().Select(i => i.Scan.Id).ToList();
        if (!await ui.ConfirmAsync(Loc.Get("ScanHistory_DeleteTitle"), Loc.Format("ScanHistory_DeleteText", ids.Count), Loc.Get("Common_Delete")))
        {
            return;
        }

        try
        {
            await history.DeleteAsync(ids);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            await ui.ShowErrorAsync(Loc.Get("Error_Title"), exception.Message);
        }

        await LoadAsync();
    }
}

public sealed class ScanChangeItem(DeviceChange change)
{
    public DeviceChangeKind Kind => change.Kind;

    public string KindText { get; } = Loc.Of(change.Kind);

    public uint SortKey { get; } = ScanRanges.ToRange(change.Device.Address)?.First ?? 0;

    public string Address => change.Device.Address;

    public string HostName => change.Device.HostName ?? string.Empty;

    public string Mac => change.Device.MacAddress ?? string.Empty;

    public string Details { get; } = string.Join(" · ", GetDetails(change));

    /// <summary>Read out by screen readers for rows.</summary>
    public override string ToString() => $"{KindText} {Address}";

    private static IEnumerable<string> GetDetails(DeviceChange change)
    {
        if (change.AddressChanged)
        {
            yield return Loc.Format("Compare_Address", change.Before!.Address, change.After!.Address);
        }

        if (change.MacChanged)
        {
            yield return Loc.Format("Compare_Mac", change.Before!.MacAddress, change.After!.MacAddress);
        }

        if (change.NameChanged)
        {
            yield return Loc.Format("Compare_Name", change.Before!.HostName, change.After!.HostName);
        }

        if (change.OpenedPorts.Count > 0)
        {
            yield return Loc.Format("Compare_Opened", PortList.Format(change.OpenedPorts));
        }

        if (change.ClosedPorts.Count > 0)
        {
            yield return Loc.Format("Compare_Closed", PortList.Format(change.ClosedPorts));
        }
    }
}

public sealed class ScanComparisonViewModel
{
    /// <param name="before">The older one of the two scans.</param>
    public ScanComparisonViewModel(ScanRecord before, ScanRecord after)
    {
        var comparison = ScanComparer.Compare(before, after);
        Items = [.. comparison.Changes.Select(c => new ScanChangeItem(c))];
        Title = Loc.Format("Compare_Title", before.StartedAt.LocalDateTime, after.StartedAt.LocalDateTime);
        Summary = Loc.Format(
            "Compare_Summary",
            comparison.Changes.Count(c => c.Kind == DeviceChangeKind.New),
            comparison.Changes.Count(c => c.Kind == DeviceChangeKind.Missing),
            comparison.Changes.Count(c => c.Kind == DeviceChangeKind.Changed),
            comparison.Unchanged);
        Notes = string.Join(
            Environment.NewLine,
            new[]
            {
                comparison.HasDifferentMethods ? Loc.Format("Compare_Methods", Describe.Methods(before.Configuration.Options), Describe.Methods(after.Configuration.Options)) : null,
                comparison.HasDifferentRanges ? Loc.Format("Compare_Ranges", comparison.Incomparable) : null,
            }.OfType<string>());
    }

    public string Title { get; }

    public string Summary { get; }

    public string Notes { get; }

    public IReadOnlyList<ScanChangeItem> Items { get; }
}

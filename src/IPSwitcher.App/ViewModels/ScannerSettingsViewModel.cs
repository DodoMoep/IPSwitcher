using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using IPSwitcher.App.Localization;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Scanning;

namespace IPSwitcher.App.ViewModels;

/// <summary>The scanner in the settings. Methods, ports and limits are the same as on the page of the scanner.</summary>
public sealed class ScannerSettingsViewModel : ObservableObject
{
    private readonly ScannerSettingsService _settings;
    private readonly INetworkMonitor _monitor;

    public ScannerSettingsViewModel(ScannerSettingsService settings, ScannerViewModel scanner, INetworkMonitor monitor, IUserInterface ui)
    {
        _settings = settings;
        _monitor = monitor;
        Scanner = scanner;
        UpdateChoices();
        settings.Replaced += (_, _) => ui.Post(UpdateChoices);
        monitor.Changed += (_, _) => ui.Post(UpdateChoices);
    }

    public ScannerViewModel Scanner { get; }

    public IReadOnlyList<Option<ScanExportFormat>> Formats { get; } = Options.Of<ScanExportFormat>();

    public IReadOnlyList<Option<Guid?>> Interfaces { get; private set; } = [];

    public IReadOnlyList<Option<int>> Counts { get; private set; } = [];

    public IReadOnlyList<Option<int>> Ages { get; private set; } = [];

    public Guid? DefaultInterface
    {
        get => _settings.Current.DefaultInterface?.InterfaceGuid;
        set
        {
            // While the list is replaced, the combo box reports an empty selection that is not listed.
            if (value != DefaultInterface && Interfaces.Any(i => i.Value == value))
            {
                var identity = _monitor.Adapters.FirstOrDefault(a => a.Id == value)?.Identity;
                Change(s => s with { DefaultInterface = identity });
            }
        }
    }

    public bool SavesScans
    {
        get => _settings.Current.SavesScans;
        set => Change(s => s with { SavesScans = value });
    }

    public bool SavesCancelledScans
    {
        get => _settings.Current.SavesCancelledScans;
        set => Change(s => s with { SavesCancelledScans = value });
    }

    public int MaxScans
    {
        get => _settings.Current.MaxScans;
        set => Change(s => s with { MaxScans = value });
    }

    public int MaxScanAgeDays
    {
        get => _settings.Current.MaxScanAgeDays;
        set => Change(s => s with { MaxScanAgeDays = value });
    }

    public ScanExportFormat ExportFormat
    {
        get => _settings.Current.ExportFormat;
        set => Change(s => s with { ExportFormat = value });
    }

    private async void Change(Func<ScannerSettings, ScannerSettings> change) => await _settings.UpdateAsync(change);

    private void UpdateChoices()
    {
        var chosen = _settings.Current.DefaultInterface;
        Interfaces =
        [
            new(null, Loc.Get("ScannerSettings_Automatic")),
            .. _monitor.Adapters.Where(a => a.Status != AdapterStatus.NotPresent && a.Id != chosen?.InterfaceGuid).Select(a => a.Identity)
                .Concat(chosen is null ? [] : [chosen])
                .OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(i => new Option<Guid?>(i.InterfaceGuid, i.Name)),
        ];
        Counts = [.. new[] { 20, 50, 100, 500, 1000 }.Append(MaxScans).Distinct().Order().Select(c => new Option<int>(c, c.ToString("N0", CultureInfo.CurrentCulture)))];
        Ages = [.. new[] { 30, 90, 365, 1095, 0 }.Append(MaxScanAgeDays).Distinct().OrderBy(d => d == 0 ? int.MaxValue : d)
            .Select(d => new Option<int>(d, d == 0 ? Loc.Get("ScannerSettings_Unlimited") : Loc.Format("ScannerSettings_Days", d)))];
        OnPropertyChanged(string.Empty);
    }
}

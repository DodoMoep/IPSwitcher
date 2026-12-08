using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Localization;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Models;
using IPSwitcher.Infrastructure.Storage;
using IPSwitcher.Infrastructure.Windows;

namespace IPSwitcher.App.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private static readonly int[] _durations = [10, 15, 30, 60, 120, 300];

    private readonly SettingsService _settings;
    private readonly AppPaths _paths;
    private readonly AutoStart _autoStart;
    private readonly TransferActions _transfer;
    private readonly IUserInterface _ui;
    private readonly AppLanguage _initialLanguage;

    public SettingsViewModel(SettingsService settings, AppPaths paths, AutoStart autoStart, TransferActions transfer, ScannerSettingsViewModel scanner, IUserInterface ui)
    {
        _settings = settings;
        _paths = paths;
        _autoStart = autoStart;
        _transfer = transfer;
        _ui = ui;
        Scanner = scanner;
        _initialLanguage = settings.Current.Language;

        // Restoring a complete backup replaces the settings from outside.
        settings.Changed += (_, _) => ui.Post(() => OnPropertyChanged(string.Empty));
    }

    public IReadOnlyList<Option<AppTheme>> Themes { get; } = Options.Of<AppTheme>();

    public IReadOnlyList<Option<AppLanguage>> Languages { get; } = Options.Of<AppLanguage>();

    public IReadOnlyList<Option<int>> Durations { get; private set; } = CreateDurations(30);

    public ScannerSettingsViewModel Scanner { get; }

    public string DataFolder => _paths.Root;

    public AppTheme Theme
    {
        get => _settings.Current.Theme;
        set => Change(s => s with { Theme = value });
    }

    public AppLanguage Language
    {
        get => _settings.Current.Language;
        set => Change(s => s with { Language = value });
    }

    public bool NeedsRestart => Language != _initialLanguage;

    public bool ConfirmChanges
    {
        get => _settings.Current.ConfirmChanges;
        set => Change(s => s with { ConfirmChanges = value });
    }

    public int ConfirmationSeconds
    {
        get
        {
            // An imported file can contain a value that is not offered here.
            if (Durations.All(d => d.Value != _settings.Current.ConfirmationSeconds))
            {
                Durations = CreateDurations(_settings.Current.ConfirmationSeconds);
                OnPropertyChanged(nameof(Durations));
            }

            return _settings.Current.ConfirmationSeconds;
        }

        set => Change(s => s with { ConfirmationSeconds = value });
    }

    public bool CloseToTray
    {
        get => _settings.Current.CloseToTray;
        set => Change(s => s with { CloseToTray = value });
    }

    public bool StartWithWindows
    {
        get => _autoStart.IsEnabled;
        set
        {
            _autoStart.IsEnabled = value;
            OnPropertyChanged();
        }
    }

    private static IReadOnlyList<Option<int>> CreateDurations(int current) =>
        [.. _durations.Append(current).Distinct().Order().Select(s => new Option<int>(s, Loc.Format("Settings_Seconds", s)))];

    private async void Change(Func<AppSettings, AppSettings> change)
    {
        // Bindings write back the value they have just read; that is not a change.
        if (change(_settings.Current) != _settings.Current)
        {
            await _settings.UpdateAsync(change);
        }
    }

    [RelayCommand]
    private void OpenFolder() => _ui.OpenFolder(_paths.Root);

    [RelayCommand]
    private Task BackUpAsync() => _transfer.BackUpAllAsync();

    [RelayCommand]
    private Task RestoreAsync() => _transfer.RestoreAllAsync();
}

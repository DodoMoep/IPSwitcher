using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Models;
using IPSwitcher.Infrastructure.Storage;

namespace IPSwitcher.App.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly AppPaths _paths;
    private readonly IUserInterface _ui;
    private readonly AppLanguage _initialLanguage;

    public SettingsViewModel(SettingsService settings, AppPaths paths, IUserInterface ui)
    {
        _settings = settings;
        _paths = paths;
        _ui = ui;
        _initialLanguage = settings.Current.Language;
        Theme = settings.Current.Theme;
        Language = settings.Current.Language;
    }

    public IReadOnlyList<Option<AppTheme>> Themes { get; } = Options.Of<AppTheme>();

    public IReadOnlyList<Option<AppLanguage>> Languages { get; } = Options.Of<AppLanguage>();

    public string DataFolder => _paths.Root;

    [ObservableProperty]
    public partial AppTheme Theme { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsRestart))]
    public partial AppLanguage Language { get; set; }

    public bool NeedsRestart => Language != _initialLanguage;

    async partial void OnThemeChanged(AppTheme value)
    {
        if (value != _settings.Current.Theme)
        {
            await _settings.UpdateAsync(s => s with { Theme = value });
        }
    }

    async partial void OnLanguageChanged(AppLanguage value)
    {
        if (value != _settings.Current.Language)
        {
            await _settings.UpdateAsync(s => s with { Language = value });
        }
    }

    [RelayCommand]
    private void OpenFolder() => _ui.OpenFolder(_paths.Root);
}

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Localization;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Scanning;

namespace IPSwitcher.App.ViewModels;

/// <summary>Which TCP ports a scan checks: those of a profile, or whatever is typed in.</summary>
public sealed partial class PortSelectionViewModel : ObservableObject
{
    private static readonly Option<PortProfile?> _custom = new(null, Loc.Get("Ports_Custom"));

    private readonly PortProfileService _service;
    private readonly PortProfilesViewModel _manager;
    private readonly IUserInterface _ui;
    private bool _isUpdating;

    public PortSelectionViewModel(PortProfileService service, PortProfilesViewModel manager, ScannerSettingsService settings, IUserInterface ui)
    {
        _service = service;
        _manager = manager;
        _ui = ui;
        UpdateProfiles(null);
        Load(settings.Current.Options, settings.Current.PortProfileId);
        service.Changed += (_, _) => ui.Post(() => UpdateProfiles(Profile?.Value?.Id));
    }

    [ObservableProperty]
    public partial bool IsEnabled { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<Option<PortProfile?>> Profiles { get; private set; } = [];

    /// <summary>Null only for a moment while the list is being replaced.</summary>
    [ObservableProperty]
    public partial Option<PortProfile?>? Profile { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Error))]
    [NotifyCanExecuteChangedFor(nameof(SaveAsProfileCommand))]
    public partial string Text { get; set; } = string.Empty;

    /// <summary>Number of chosen ports; zero if the input is not valid.</summary>
    public int Count => PortList.TryParse(Text, out var ports, out _) ? ports.Count : 0;

    public string Error => GetError(Text);

    private bool IsValid => Error.Length == 0;

    public static string GetError(string text) =>
        PortList.TryParse(text, out _, out var invalid) ? string.Empty
        : invalid.Length == 0 ? Loc.Get("Ports_Missing")
        : Loc.Format("Ports_Invalid", invalid);

    /// <param name="profileId">Ignored if the profile has other ports by now.</param>
    public void Load(ScanOptions options, Guid? profileId)
    {
        var standard = PortProfileService.BuiltIn[BuiltInPortProfile.Standard];
        var (text, id) = options.Ports.Length == 0 ? (standard.Ports, standard.Id) : (options.Ports, profileId);
        IsEnabled = options.ChecksPorts;
        Text = text;
        Profile = Profiles.FirstOrDefault(p => p.Value is { } profile && profile.Id == id && profile.Ports == text) ?? _custom;
    }

    partial void OnProfileChanged(Option<PortProfile?>? value)
    {
        if (!_isUpdating && value?.Value is { } profile)
        {
            Text = profile.Ports;
        }
    }

    /// <summary>As soon as the user types something else, it is no longer the selection of the profile.</summary>
    partial void OnTextChanged(string value)
    {
        if (Profile?.Value is { } profile && profile.Ports != value)
        {
            Profile = _custom;
        }
    }

    private void UpdateProfiles(Guid? selected)
    {
        _isUpdating = true;
        Profiles = [_custom, .. PortProfilesViewModel.GetItems(_service).Select(i => new Option<PortProfile?>(i.Profile, i.DisplayName))];
        Profile = Profiles.FirstOrDefault(p => p.Value is not null && p.Value.Id == selected) ?? _custom;
        _isUpdating = false;

        // The chosen profile may have been edited just now. A deleted one leaves its ports behind.
        OnProfileChanged(Profile);
    }

    [RelayCommand(CanExecute = nameof(IsValid))]
    private async Task SaveAsProfileAsync()
    {
        if (await _manager.CreateAsync(Text) is { } created)
        {
            Profile = Profiles.First(p => p.Value?.Id == created.Id);
        }
    }

    [RelayCommand]
    private void Manage() => _ui.ShowPortProfiles(_manager);
}

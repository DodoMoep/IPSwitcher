using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Localization;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Profiles;

namespace IPSwitcher.App.ViewModels;

public sealed partial class ProfilesViewModel : ObservableObject
{
    private readonly ProfileService _profiles;
    private readonly INetworkMonitor _monitor;
    private readonly IUserInterface _ui;

    public ProfilesViewModel(ProfileService profiles, INetworkMonitor monitor, IUserInterface ui)
    {
        _profiles = profiles;
        _monitor = monitor;
        _ui = ui;
        profiles.Changed += (_, _) => ui.Post(Update);
        Update();
    }

    [ObservableProperty]
    public partial IReadOnlyList<ProfileItem> Profiles { get; private set; } = [];

    [ObservableProperty]
    public partial string Search { get; set; } = string.Empty;

    /// <summary>Explains an empty list; empty if there are entries.</summary>
    [ObservableProperty]
    public partial string EmptyText { get; private set; } = string.Empty;

    partial void OnSearchChanged(string value) => Update();

    private void Update()
    {
        Profiles = [.. _profiles.Profiles
            .Select(p => new ProfileItem(p))
            .Where(p => p.Matches(Search))
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];
        EmptyText = Profiles.Count > 0 ? string.Empty : Loc.Get(_profiles.Profiles.Count == 0 ? "Profiles_Empty" : "Profiles_NoMatch");
    }

    [RelayCommand]
    private Task CreateAsync() => EditAsync(ProfileEditorViewModel.ForProfile(ProfileEditorViewModel.CreateTemplate(), isNew: true, _monitor.Adapters));

    [RelayCommand]
    private Task EditAsync(ProfileItem item) => EditAsync(ProfileEditorViewModel.ForProfile(item.Profile, isNew: false, _monitor.Adapters));

    [RelayCommand]
    private Task DuplicateAsync(ProfileItem item) => _profiles.DuplicateAsync(item.Profile);

    [RelayCommand]
    private void Apply(ProfileItem item) => _ui.ShowApply(ChangeRequest.ForProfile(item.Profile), null);

    [RelayCommand]
    private async Task DeleteAsync(ProfileItem item)
    {
        if (await _ui.ConfirmAsync(Loc.Get("Profiles_DeleteTitle"), Loc.Format("Profiles_DeleteText", item.Name), Loc.Get("Common_Delete")))
        {
            await _profiles.DeleteAsync(item.Profile.Id);
        }
    }

    private async Task EditAsync(ProfileEditorViewModel editor)
    {
        if (_ui.ShowEditor(editor))
        {
            await _profiles.SaveAsync(editor.ToProfile());
        }
    }
}

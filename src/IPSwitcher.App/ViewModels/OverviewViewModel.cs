using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Profiles;

namespace IPSwitcher.App.ViewModels;

public sealed partial class OverviewViewModel : ObservableObject
{
    private const int RecentCount = 5;

    private readonly INetworkMonitor _monitor;
    private readonly ProfileService _profiles;
    private readonly AdapterActions _actions;
    private readonly IUserInterface _ui;

    public OverviewViewModel(INetworkMonitor monitor, ProfileService profiles, AdapterActions actions, IUserInterface ui)
    {
        _monitor = monitor;
        _profiles = profiles;
        _actions = actions;
        _ui = ui;
        monitor.Changed += (_, _) => ui.Post(UpdateAdapters);
        profiles.Changed += (_, _) => ui.Post(UpdateProfiles);
        UpdateAdapters();
        UpdateProfiles();
    }

    [ObservableProperty]
    public partial IReadOnlyList<AdapterItem> ActiveAdapters { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ProfileItem> RecentProfiles { get; private set; } = [];

    private void UpdateAdapters() =>
        ActiveAdapters = [.. _monitor.Adapters.Where(a => a.IsConnected).OrderBy(a => a.Kind == AdapterKind.Virtual).ThenBy(a => a.Name).Select(a => new AdapterItem(a))];

    private void UpdateProfiles() =>
        RecentProfiles = [.. _profiles.Profiles.Where(p => p.LastUsedAt is not null).OrderByDescending(p => p.LastUsedAt).Take(RecentCount).Select(p => new ProfileItem(p))];

    [RelayCommand]
    private void ApplyToAdapter(AdapterItem item) => _actions.ApplyProfile(item);

    [RelayCommand]
    private void EnableDhcp(AdapterItem item) => _actions.EnableDhcp(item);

    [RelayCommand]
    private void ApplyProfile(ProfileItem item) => _ui.ShowApply(ChangeRequest.ForProfile(item.Profile), null);

    [RelayCommand]
    private async Task CreateProfileAsync()
    {
        var editor = ProfileEditorViewModel.ForProfile(ProfileEditorViewModel.CreateTemplate(), isNew: true, _monitor.Adapters);
        if (_ui.ShowEditor(editor))
        {
            await _profiles.SaveAsync(editor.ToProfile());
        }
    }
}

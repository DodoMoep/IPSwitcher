using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Localization;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Profiles;
using IPSwitcher.Core.Scanning;

namespace IPSwitcher.App.ViewModels;

/// <param name="IsAll">Distinguishes "all profiles" from "without category", which both have no ID.</param>
public sealed record CategoryFilter(string Text, Guid? Id = null, bool IsAll = false)
{
    /// <summary>Read out by screen readers.</summary>
    public override string ToString() => Text;
}

public sealed partial class ProfilesViewModel : ObservableObject
{
    private static readonly CategoryFilter _all = new(Loc.Get("Profiles_AllCategories"), IsAll: true);

    private readonly ProfileService _profiles;
    private readonly CategoryService _categories;
    private readonly ScanProfileService _scanProfiles;
    private readonly INetworkMonitor _monitor;
    private readonly SettingsService _settings;
    private readonly TransferActions _transfer;
    private readonly ScannerActions _scanner;
    private readonly IUserInterface _ui;

    public ProfilesViewModel(
        ProfileService profiles,
        CategoryService categories,
        ScanProfileService scanProfiles,
        INetworkMonitor monitor,
        SettingsService settings,
        TransferActions transfer,
        ScannerActions scanner,
        IUserInterface ui)
    {
        _profiles = profiles;
        _categories = categories;
        _scanProfiles = scanProfiles;
        _monitor = monitor;
        _settings = settings;
        _transfer = transfer;
        _scanner = scanner;
        _ui = ui;
        Sort = settings.Current.ProfileSort;
        profiles.Changed += (_, _) => ui.Post(Update);
        categories.Changed += (_, _) => ui.Post(UpdateFilters);
        UpdateFilters();
    }

    public IReadOnlyList<Option<ProfileSort>> Sorts { get; } = Options.Of<ProfileSort>();

    [ObservableProperty]
    public partial IReadOnlyList<ProfileItem> Profiles { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<CategoryFilter> Filters { get; private set; } = [_all];

    /// <summary>Null only for a moment while the list of filters is being replaced.</summary>
    [ObservableProperty]
    public partial CategoryFilter? Filter { get; set; } = _all;

    [ObservableProperty]
    public partial string Search { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool FavoritesOnly { get; set; }

    [ObservableProperty]
    public partial ProfileSort Sort { get; set; }

    /// <summary>Explains an empty list; empty if there are entries.</summary>
    [ObservableProperty]
    public partial string EmptyText { get; private set; } = string.Empty;

    partial void OnSearchChanged(string value) => Update();

    partial void OnFavoritesOnlyChanged(bool value) => Update();

    partial void OnFilterChanged(CategoryFilter? value)
    {
        if (value is not null)
        {
            Update();
        }
    }

    async partial void OnSortChanged(ProfileSort value)
    {
        Update();
        if (value != _settings.Current.ProfileSort)
        {
            await _settings.UpdateAsync(s => s with { ProfileSort = value });
        }
    }

    private void UpdateFilters()
    {
        var selected = Filter;
        Filters =
        [
            _all,
            .. _categories.Categories.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).Select(c => new CategoryFilter(c.Name, c.Id)),
            new CategoryFilter(Loc.Get("Profiles_NoCategory")),
        ];
        Filter = Filters.FirstOrDefault(f => f.Id == selected?.Id && f.IsAll == selected?.IsAll) ?? _all;
        Update();
    }

    private void Update()
    {
        var items = _profiles.Profiles
            .Where(p => !FavoritesOnly || p.IsFavorite)
            .Where(p => Filter is null or { IsAll: true } || p.CategoryId == Filter.Id)
            .Select(p => new ProfileItem(p, _categories.GetName(p.CategoryId)))
            .Where(p => p.Matches(Search));
        var sorted = Sort switch
        {
            ProfileSort.LastUsed => items.OrderByDescending(p => p.Profile.LastUsedAt ?? DateTimeOffset.MinValue),
            ProfileSort.Modified => items.OrderByDescending(p => p.Profile.ModifiedAt),
            _ => items.OrderByDescending(p => p.Profile.IsFavorite),
        };
        Profiles = [.. sorted.ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];
        EmptyText = Profiles.Count > 0 ? string.Empty : Loc.Get(_profiles.Profiles.Count == 0 ? "Profiles_Empty" : "Profiles_NoMatch");
    }

    /// <summary>A new profile starts in the category that is being looked at.</summary>
    [RelayCommand]
    private Task CreateAsync() => EditAsync(ProfileEditorViewModel.CreateTemplate() with { CategoryId = Filter?.Id }, isNew: true);

    [RelayCommand]
    private Task EditAsync(ProfileItem item) => EditAsync(item.Profile, isNew: false);

    [RelayCommand]
    private Task DuplicateAsync(ProfileItem item) => _profiles.DuplicateAsync(item.Profile);

    [RelayCommand]
    private Task ToggleFavoriteAsync(ProfileItem item) => _profiles.SetFavoriteAsync(item.Profile.Id, !item.Profile.IsFavorite);

    [RelayCommand]
    private void Apply(ProfileItem item) => _ui.ShowApply(ChangeRequest.ForProfile(item.Profile), null);

    /// <summary>Opens the scanner for the network of the profile.</summary>
    [RelayCommand]
    private Task ScanAsync(ProfileItem item) => _scanner.OpenAsync(item.Profile);

    [RelayCommand]
    private Task ExportProfileAsync(ProfileItem item) => _transfer.ExportAsync(item.Profile);

    [RelayCommand]
    private Task ExportAsync() => _transfer.ExportSelectionAsync();

    [RelayCommand]
    private Task ImportAsync() => _transfer.ImportAsync();

    [RelayCommand]
    private async Task DeleteAsync(ProfileItem item)
    {
        if (await _ui.ConfirmAsync(Loc.Get("Profiles_DeleteTitle"), Loc.Format("Profiles_DeleteText", item.Name), Loc.Get("Common_Delete")))
        {
            await _profiles.DeleteAsync(item.Profile.Id);
        }
    }

    private async Task EditAsync(NetworkProfile profile, bool isNew)
    {
        var editor = ProfileEditorViewModel.ForProfile(profile, isNew, _monitor.Adapters, _categories.Categories, _scanProfiles.Profiles);
        if (_ui.ShowEditor(editor))
        {
            await _profiles.SaveAsync(editor.ToProfile());
        }
    }
}

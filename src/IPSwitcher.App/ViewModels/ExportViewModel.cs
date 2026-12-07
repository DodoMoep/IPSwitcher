using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Profiles;

namespace IPSwitcher.App.ViewModels;

public sealed partial class ExportItem(ProfileItem profile, Action changed) : ObservableObject
{
    public ProfileItem Profile => profile;

    [ObservableProperty]
    public partial bool IsSelected { get; set; } = true;

    partial void OnIsSelectedChanged(bool value) => changed();
}

public sealed partial class ExportViewModel : ObservableObject
{
    public ExportViewModel(IReadOnlyList<NetworkProfile> profiles, CategoryService categories) =>
        Items = [.. profiles
            .Select(p => new ProfileItem(p, categories.GetName(p.CategoryId)))
            .OrderBy(p => p.Category, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(p => new ExportItem(p, () => OnPropertyChanged(nameof(CanExport))))];

    public IReadOnlyList<ExportItem> Items { get; }

    public IReadOnlyList<NetworkProfile> Selected => [.. Items.Where(i => i.IsSelected).Select(i => i.Profile.Profile)];

    public bool CanExport => Items.Any(i => i.IsSelected);

    [RelayCommand]
    private void SelectAll() => SetAll(true);

    [RelayCommand]
    private void SelectNone() => SetAll(false);

    private void SetAll(bool selected)
    {
        foreach (var item in Items)
        {
            item.IsSelected = selected;
        }
    }
}

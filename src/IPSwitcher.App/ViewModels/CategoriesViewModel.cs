using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Localization;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Profiles;

namespace IPSwitcher.App.ViewModels;

public sealed class CategoryItem(ProfileCategory category, int count)
{
    public ProfileCategory Category => category;

    public string Name => category.Name;

    public string CountText { get; } = Loc.Format("Categories_Count", count);

    /// <summary>Read out by screen readers for list entries.</summary>
    public override string ToString() => Name;
}

public sealed partial class CategoriesViewModel : ObservableObject
{
    private readonly CategoryService _categories;
    private readonly ProfileService _profiles;
    private readonly TransferActions _transfer;
    private readonly IUserInterface _ui;

    public CategoriesViewModel(CategoryService categories, ProfileService profiles, TransferActions transfer, IUserInterface ui)
    {
        _categories = categories;
        _profiles = profiles;
        _transfer = transfer;
        _ui = ui;
        categories.Changed += (_, _) => ui.Post(Update);
        profiles.Changed += (_, _) => ui.Post(Update);
        Update();
    }

    [ObservableProperty]
    public partial IReadOnlyList<CategoryItem> Categories { get; private set; } = [];

    private void Update() => Categories = [.. _categories.Categories
        .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
        .Select(c => new CategoryItem(c, _profiles.Profiles.Count(p => p.CategoryId == c.Id)))];

    [RelayCommand]
    private async Task CreateAsync()
    {
        if (PromptForName("Categories_New", string.Empty, null) is { } name)
        {
            await _categories.AddAsync(name);
        }
    }

    [RelayCommand]
    private async Task RenameAsync(CategoryItem item)
    {
        if (PromptForName("Categories_Rename", item.Name, item.Category.Id) is { } name)
        {
            await _categories.RenameAsync(item.Category.Id, name);
        }
    }

    [RelayCommand]
    private async Task DeleteAsync(CategoryItem item)
    {
        if (await _ui.ConfirmAsync(Loc.Get("Categories_DeleteTitle"), Loc.Format("Categories_DeleteText", item.Name), Loc.Get("Common_Delete")))
        {
            await _categories.DeleteAsync(item.Category.Id);
        }
    }

    [RelayCommand]
    private Task ExportAsync(CategoryItem item) => _transfer.ExportAsync(item.Category);

    private string? PromptForName(string titleKey, string current, Guid? id) => _ui.PromptForText(
        Loc.Get(titleKey),
        Loc.Get("Editor_Name"),
        current,
        text => _categories.ValidateName(text, id) is { } code ? Loc.Of(code) : null);
}

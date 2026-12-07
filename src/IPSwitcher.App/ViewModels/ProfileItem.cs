using System.Windows.Media;
using IPSwitcher.App.Localization;
using IPSwitcher.Core.Models;
using Wpf.Ui.Controls;

namespace IPSwitcher.App.ViewModels;

public sealed class ProfileItem(NetworkProfile profile, string? category = null)
{
    public NetworkProfile Profile { get; } = profile;

    public string Name => Profile.Name;

    public string Description => Profile.Description;

    public string Category { get; } = category ?? string.Empty;

    public string Summary { get; } = Describe.Settings(profile);

    public Brush Color { get; } = ProfileLook.GetBrush(profile.Color);

    public SymbolRegular Icon { get; } = ProfileLook.GetSymbol(profile.Icon);

    public bool IsFavorite => Profile.IsFavorite;

    public string FavoriteText => Loc.Get(Profile.IsFavorite ? "Profiles_RemoveFavorite" : "Profiles_AddFavorite");

    /// <summary>Read out by screen readers for list entries.</summary>
    public override string ToString() => Name;

    public bool Matches(string search) =>
        search.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word =>
            Name.Contains(word, StringComparison.CurrentCultureIgnoreCase)
            || Description.Contains(word, StringComparison.CurrentCultureIgnoreCase)
            || Category.Contains(word, StringComparison.CurrentCultureIgnoreCase)
            || Summary.Contains(word, StringComparison.CurrentCultureIgnoreCase));
}

using System.Windows.Media;
using IPSwitcher.App.Localization;
using IPSwitcher.Core.Models;
using Wpf.Ui.Controls;

namespace IPSwitcher.App.ViewModels;

public sealed record ColorOption(ProfileColor Value, string Text, Brush Brush)
{
    /// <summary>Read out by screen readers.</summary>
    public override string ToString() => Text;
}

public sealed record IconOption(ProfileIcon Value, string Text, SymbolRegular Symbol)
{
    /// <inheritdoc cref="ColorOption.ToString"/>
    public override string ToString() => Text;
}

/// <summary>Colors and symbols that users can assign to profiles.</summary>
public static class ProfileLook
{
    public static IReadOnlyList<ColorOption> Colors { get; } =
        [.. Enum.GetValues<ProfileColor>().Select(c => new ColorOption(c, Loc.Of(c), GetBrush(c)))];

    public static IReadOnlyList<IconOption> Icons { get; } =
        [.. Enum.GetValues<ProfileIcon>().Select(i => new IconOption(i, Loc.Of(i), GetSymbol(i)))];

    /// <summary>Medium tones that are visible on light and dark backgrounds.</summary>
    public static Brush GetBrush(ProfileColor color)
    {
        var brush = new SolidColorBrush(color switch
        {
            ProfileColor.Blue => Color.FromRgb(0x2B, 0x88, 0xD8),
            ProfileColor.Teal => Color.FromRgb(0x03, 0x9B, 0xA0),
            ProfileColor.Green => Color.FromRgb(0x3F, 0x9C, 0x35),
            ProfileColor.Yellow => Color.FromRgb(0xD9, 0xA4, 0x00),
            ProfileColor.Orange => Color.FromRgb(0xE0, 0x6C, 0x10),
            ProfileColor.Red => Color.FromRgb(0xD1, 0x34, 0x38),
            ProfileColor.Purple => Color.FromRgb(0x88, 0x64, 0xD8),
            _ => System.Windows.Media.Colors.Transparent,
        });
        brush.Freeze();
        return brush;
    }

    public static SymbolRegular GetSymbol(ProfileIcon icon) => icon switch
    {
        ProfileIcon.Home => SymbolRegular.Home24,
        ProfileIcon.Office => SymbolRegular.Building24,
        ProfileIcon.Server => SymbolRegular.Server24,
        ProfileIcon.Router => SymbolRegular.Router24,
        ProfileIcon.Tools => SymbolRegular.Wrench24,
        ProfileIcon.Lab => SymbolRegular.Beaker24,
        _ => SymbolRegular.DocumentBulletList24,
    };
}

using System.Windows.Markup;

namespace IPSwitcher.App.Localization;

/// <summary>Usage in XAML: Text="{l:Loc Common_Save}".</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class LocExtension(string key) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.Get(key);
}

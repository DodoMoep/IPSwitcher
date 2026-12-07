using IPSwitcher.App.Localization;

namespace IPSwitcher.App.ViewModels;

/// <summary>Entry of a combo box.</summary>
public sealed record Option<T>(T Value, string Text)
{
    /// <summary>Read out by screen readers.</summary>
    public override string ToString() => Text;
}

public static class Options
{
    public static IReadOnlyList<Option<T>> Of<T>()
        where T : struct, Enum => [.. Enum.GetValues<T>().Select(v => new Option<T>(v, Loc.Of(v)))];
}

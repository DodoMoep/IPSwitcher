using CommunityToolkit.Mvvm.ComponentModel;

namespace IPSwitcher.App.ViewModels;

public sealed partial class TextPromptViewModel(string title, string label, string initialValue, Func<string, string?> validate) : ObservableObject
{
    public string Title => title;

    public string Label => label;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Error), nameof(IsValid))]
    public partial string Text { get; set; } = initialValue;

    public string Error => validate(Text) ?? string.Empty;

    public bool IsValid => Error.Length == 0;
}

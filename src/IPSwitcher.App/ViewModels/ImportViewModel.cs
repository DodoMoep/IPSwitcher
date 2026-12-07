using CommunityToolkit.Mvvm.ComponentModel;
using IPSwitcher.App.Localization;
using IPSwitcher.Core.Profiles;

namespace IPSwitcher.App.ViewModels;

public sealed partial class ImportViewModel(ImportPreview preview) : ObservableObject
{
    public string CountText { get; } = Loc.Format("Transfer_Found", preview.Profiles.Count);

    public string InvalidText { get; } = preview.Invalid == 0 ? string.Empty : Loc.Format("Transfer_Invalid", preview.Invalid);

    public string ConflictText { get; } = Loc.Format("Transfer_Conflicts", preview.Conflicts);

    public bool HasConflicts { get; } = preview.Conflicts > 0;

    public bool CanImport { get; } = preview.Profiles.Count > 0;

    public IReadOnlyList<ProfileItem> Profiles { get; } = [.. preview.Profiles.Select(p => new ProfileItem(p))];

    public IReadOnlyList<Option<ImportConflictMode>> Modes { get; } = Options.Of<ImportConflictMode>();

    [ObservableProperty]
    public partial ImportConflictMode Mode { get; set; }
}

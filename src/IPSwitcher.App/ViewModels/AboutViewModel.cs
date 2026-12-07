using IPSwitcher.App.Localization;
using IPSwitcher.Core.Updates;

namespace IPSwitcher.App.ViewModels;

public sealed class AboutViewModel(UpdateViewModel update, IUpdateService updates)
{
    public UpdateViewModel Update => update;

    public string Version { get; } = Loc.Format("About_Version", updates.CurrentVersion);

    public IReadOnlyList<string> Components { get; } =
    [
        ".NET (MIT)",
        "CommunityToolkit.Mvvm (MIT)",
        "Microsoft.Management.Infrastructure (MIT)",
        "Serilog (Apache 2.0)",
        "WPF UI (MIT)",
    ];
}

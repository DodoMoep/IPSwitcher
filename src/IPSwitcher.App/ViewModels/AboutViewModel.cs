using System.Reflection;
using IPSwitcher.App.Localization;

namespace IPSwitcher.App.ViewModels;

public sealed class AboutViewModel
{
    /// <summary>The informational version may carry a commit hash after a plus sign.</summary>
    public string Version { get; } = Loc.Format(
        "About_Version",
        typeof(AboutViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]);

    public IReadOnlyList<string> Components { get; } =
    [
        ".NET (MIT)",
        "CommunityToolkit.Mvvm (MIT)",
        "Microsoft.Management.Infrastructure (MIT)",
        "Serilog (Apache 2.0)",
        "WPF UI (MIT)",
    ];
}

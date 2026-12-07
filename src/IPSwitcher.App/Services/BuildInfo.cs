using System.Reflection;
using System.Runtime.InteropServices;
using IPSwitcher.Core.Updates;

namespace IPSwitcher.App.Services;

/// <summary>Facts that the build writes into the program.</summary>
public static class BuildInfo
{
    private static readonly Assembly _assembly = typeof(BuildInfo).Assembly;

    public static SemanticVersion Version { get; } =
        SemanticVersion.TryParse(_assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion, out var version)
            ? version
            : new SemanticVersion(0, 0, 0);

    /// <summary>GitHub repository of the releases as "owner/name", or empty.</summary>
    public static string Repository { get; } =
        _assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "UpdateRepository")?.Value ?? string.Empty;

    /// <summary>As used in the names of the release files.</summary>
    public static string Architecture { get; } = RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "arm64" : "x64";
}

namespace IPSwitcher.Infrastructure.Storage;

public sealed class AppPaths(string root)
{
    /// <summary>Its presence next to the program is what matters, not its content.</summary>
    private const string PortableMarker = "portable.txt";

    public string Root { get; } = Path.GetFullPath(root);

    public string Profiles => Path.Combine(Root, "profiles.json");

    public string Settings => Path.Combine(Root, "settings.json");

    public string Categories => Path.Combine(Root, "categories.json");

    public string PendingChange => Path.Combine(Root, "pending.json");

    public string ManagedRoutes => Path.Combine(Root, "managed-routes.json");

    public string ScannerSettings => Path.Combine(Root, "scanner", "settings.json");

    public string PortProfiles => Path.Combine(Root, "scanner", "port-profiles.json");

    public string ScanProfiles => Path.Combine(Root, "scanner", "scan-profiles.json");

    public string DeviceNotes => Path.Combine(Root, "scanner", "device-notes.json");

    public string ScanHistory => Path.Combine(Root, "scanner", "history");

    public string Vendors => Path.Combine(Root, "scanner", "vendor-database", "vendors.json");

    public string History => Path.Combine(Root, "history");

    public string Backups => Path.Combine(Root, "backups");

    public string Logs => Path.Combine(Root, "logs");

    public string Updates => Path.Combine(Root, "updates");

    /// <summary>In portable mode everything stays in the folder of the program.</summary>
    public static bool IsPortable(string programDirectory) => File.Exists(Path.Combine(programDirectory, PortableMarker));

    public static AppPaths ForProgram(string programDirectory) =>
        IsPortable(programDirectory) ? new AppPaths(Path.Combine(programDirectory, "data")) : ForCurrentUser();

    public static AppPaths ForCurrentUser() =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IPSwitcher"));
}

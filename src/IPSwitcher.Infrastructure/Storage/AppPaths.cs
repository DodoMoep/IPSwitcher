namespace IPSwitcher.Infrastructure.Storage;

public sealed class AppPaths(string root)
{
    public string Root { get; } = Path.GetFullPath(root);

    public string Profiles => Path.Combine(Root, "profiles.json");

    public string Settings => Path.Combine(Root, "settings.json");

    public string Backups => Path.Combine(Root, "backups");

    public string Logs => Path.Combine(Root, "logs");

    public static AppPaths ForCurrentUser() =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IPSwitcher"));
}

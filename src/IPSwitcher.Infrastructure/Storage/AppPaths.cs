namespace IPSwitcher.Infrastructure.Storage;

public sealed class AppPaths(string root)
{
    public string Root { get; } = Path.GetFullPath(root);

    public string Profiles => Path.Combine(Root, "profiles.json");

    public string Settings => Path.Combine(Root, "settings.json");

    public string Categories => Path.Combine(Root, "categories.json");

    public string PendingChange => Path.Combine(Root, "pending.json");

    public string ManagedRoutes => Path.Combine(Root, "managed-routes.json");

    public string History => Path.Combine(Root, "history");

    public string Backups => Path.Combine(Root, "backups");

    public string Logs => Path.Combine(Root, "logs");

    public static AppPaths ForCurrentUser() =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IPSwitcher"));
}

using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Localization;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Models;

namespace IPSwitcher.App.ViewModels;

public sealed class BackupItem(ConfigurationBackup backup)
{
    public ConfigurationBackup Backup { get; } = backup;

    public string Title => $"{Backup.Snapshot.Interface.Name} · {Backup.CreatedAt.LocalDateTime.ToString("g", CultureInfo.CurrentCulture)}";

    public string Reason => Loc.Of(Backup.Reason, Backup.ProfileName);

    public string Summary { get; } = Describe.Snapshot(backup.Snapshot);

    /// <summary>Read out by screen readers for list entries.</summary>
    public override string ToString() => Title;
}

public sealed partial class BackupsViewModel(IBackupStore store, INetworkMonitor monitor, IUserInterface ui) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial IReadOnlyList<BackupItem> Backups { get; private set; } = [];

    public bool IsEmpty => Backups.Count == 0;

    [RelayCommand]
    private async Task LoadAsync() => Backups = [.. (await store.LoadAllAsync()).Select(b => new BackupItem(b))];

    [RelayCommand]
    private async Task RestoreAsync(BackupItem item)
    {
        var snapshot = item.Backup.Snapshot;
        if (snapshot.Interface.FindIn(monitor.Adapters) is not { } adapter)
        {
            await ui.ShowErrorAsync(Loc.Get("Apply_TitleRestore"), Loc.Format("Backups_InterfaceMissing", snapshot.Interface.Name));
            return;
        }

        ui.ShowApply(new ChangeRequest(InterfaceTarget.FromSnapshot(snapshot), ChangeReason.Restore), adapter.Id);
        await LoadAsync();
    }
}

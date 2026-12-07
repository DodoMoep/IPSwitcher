using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Localization;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Models;

namespace IPSwitcher.App.ViewModels;

public sealed class HistoryItem(HistoryEntry entry)
{
    public HistoryEntry Entry => entry;

    public string Title => $"{entry.Interface.Name} · {entry.CreatedAt.LocalDateTime.ToString("g", CultureInfo.CurrentCulture)}";

    public string Reason => Loc.Of(entry.Reason, entry.ProfileName);

    public string StatusText => Loc.Get($"History_{entry.Status}");

    public bool IsProblem => entry.Status is not OperationStatus.Succeeded;

    public string Before { get; } = entry.Before is null ? string.Empty : Describe.Snapshot(entry.Before);

    public string After { get; } = entry.After is null ? string.Empty : Describe.Snapshot(entry.After);

    /// <summary>After a failed or undone change, the state afterwards is the one before.</summary>
    public bool CanApplyAgain => entry is { Status: OperationStatus.Succeeded, After: not null };

    public string Detail { get; } = string.Join(Environment.NewLine, Describe.Details(entry));

    /// <summary>Read out by screen readers for list entries.</summary>
    public override string ToString() => $"{Title}, {Reason}";
}

/// <summary>Restores earlier configurations; used by the history and the menu in the notification area.</summary>
public sealed class RestoreActions(
    IRecordStore<HistoryEntry> history, IRecordStore<ConfigurationBackup> backups, INetworkMonitor monitor, IUserInterface ui)
{
    /// <summary>
    /// A backup without a history entry belongs to a change that never reported back, for example because of a crash.
    /// </summary>
    public async Task<IReadOnlyList<HistoryEntry>> LoadAsync()
    {
        var entries = await history.LoadAllAsync();
        var known = entries.Select(e => e.Id).ToHashSet();
        var orphans = (await backups.LoadAllAsync()).Where(b => !known.Contains(b.Id)).Select(b => new HistoryEntry
        {
            Id = b.Id,
            CreatedAt = b.CreatedAt,
            Reason = b.Reason,
            ProfileName = b.ProfileName,
            Interface = b.Snapshot.Interface,
            Before = b.Snapshot,
            Status = OperationStatus.Unknown,
        });
        return [.. entries.Concat(orphans).OrderByDescending(e => e.CreatedAt)];
    }

    public async Task RestoreAsync(InterfaceSnapshot snapshot)
    {
        if (snapshot.Interface.FindIn(monitor.Adapters) is not { } adapter)
        {
            await ui.ShowErrorAsync(Loc.Get("Apply_TitleRestore"), Loc.Format("History_InterfaceMissing", snapshot.Interface.Name));
            return;
        }

        ui.ShowApply(new ChangeRequest(InterfaceTarget.FromSnapshot(snapshot), ChangeReason.Restore), adapter.Id);
    }

    /// <summary>Goes back to the state before the most recent change that is still in effect.</summary>
    public async Task RestoreLastAsync()
    {
        var last = (await LoadAsync()).FirstOrDefault(e => e is { Before: not null, Status: OperationStatus.Succeeded or OperationStatus.Unknown });
        if (last?.Before is { } before)
        {
            await RestoreAsync(before);
        }
        else
        {
            await ui.ShowErrorAsync(Loc.Get("Apply_TitleRestore"), Loc.Get("History_Empty"));
        }
    }
}

public sealed partial class HistoryViewModel(RestoreActions actions) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial IReadOnlyList<HistoryItem> Entries { get; private set; } = [];

    public bool IsEmpty => Entries.Count == 0;

    [RelayCommand]
    private async Task LoadAsync() => Entries = [.. (await actions.LoadAsync()).Select(e => new HistoryItem(e))];

    [RelayCommand]
    private Task RestoreBeforeAsync(HistoryItem item) => RestoreAsync(item.Entry.Before);

    [RelayCommand]
    private Task RestoreAfterAsync(HistoryItem item) => RestoreAsync(item.Entry.After);

    private async Task RestoreAsync(InterfaceSnapshot? snapshot)
    {
        if (snapshot is not null)
        {
            await actions.RestoreAsync(snapshot);
            await LoadAsync();
        }
    }
}

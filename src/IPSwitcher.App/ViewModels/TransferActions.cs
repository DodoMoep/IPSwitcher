using System.IO;
using IPSwitcher.App.Localization;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Profiles;
using IPSwitcher.Infrastructure.Storage;

namespace IPSwitcher.App.ViewModels;

/// <summary>Import, export and complete backup, including the choice of files and the messages around them.</summary>
public sealed class TransferActions(
    TransferService transfer, ProfileService profiles, CategoryService categories, ScannerStorage scanner, SettingsService settings, IPackageFile files, AppPaths paths, IUserInterface ui)
{
    public Task ExportAsync(NetworkProfile profile) => WriteAsync(transfer.Export([profile]), profile.Name);

    public Task ExportAsync(ProfileCategory category) => WriteAsync(transfer.ExportCategory(category), category.Name);

    /// <summary>Lets the user select the profiles to export.</summary>
    public async Task ExportSelectionAsync()
    {
        var selection = new ExportViewModel(profiles.Profiles, categories);
        if (ui.ShowExport(selection))
        {
            await WriteAsync(transfer.Export(selection.Selected), Loc.Get("Transfer_ProfilesFile"));
        }
    }

    public async Task ImportAsync()
    {
        if (await ReadAsync() is not { } package)
        {
            return;
        }

        var dialog = new ImportViewModel(transfer.Preview(package));
        if (ui.ShowImport(dialog))
        {
            var summary = await transfer.ImportAsync(package, dialog.Mode);
            ui.NotifySuccess(Loc.Format("Transfer_Imported", summary.Added, summary.Overwritten, summary.Skipped));
        }
    }

    public Task ExportPortProfilesAsync() => WriteAsync(
        new ExportPackage { Kind = ExportPackage.ExpectedKind, ExportedAt = DateTimeOffset.UtcNow, PortProfiles = scanner.PortProfiles.Own }, Loc.Get("Ports_File"));

    public async Task ImportPortProfilesAsync()
    {
        if (await ReadAsync() is not { } package)
        {
            return;
        }

        if (package.PortProfiles.Count == 0)
        {
            await ui.ShowErrorAsync(Loc.Get("Error_Title"), Loc.Get("Ports_NoneInFile"));
            return;
        }

        var (added, skipped) = await scanner.PortProfiles.ImportAsync(package.PortProfiles);
        ui.NotifySuccess(Loc.Format("Ports_Imported", added, skipped));
    }

    public Task BackUpAllAsync() => WriteAsync(CreateBackup(), Loc.Get("Transfer_BackupFile"));

    public async Task RestoreAllAsync()
    {
        if (await ReadAsync() is not { } package)
        {
            return;
        }

        if (package.Settings is not { } restoredSettings)
        {
            await ui.ShowErrorAsync(Loc.Get("Transfer_RestoreTitle"), Loc.Get("Transfer_NotABackup"));
            return;
        }

        if (!await ui.ConfirmAsync(
            Loc.Get("Transfer_RestoreTitle"),
            Loc.Format("Transfer_RestoreText", package.ExportedAt.LocalDateTime, transfer.Preview(package).Profiles.Count),
            Loc.Get("Transfer_Restore")))
        {
            return;
        }

        // Keeps a way back, because everything is about to be replaced.
        await files.WriteAsync(Path.Combine(paths.Root, $"before-restore-{DateTime.Now:yyyyMMdd-HHmmss}.json"), CreateBackup());
        await transfer.RestoreAllAsync(package);
        await settings.UpdateAsync(_ => restoredSettings);

        // Backups of earlier versions know nothing about the scanner, so its data stays.
        if (package.ScannerSettings is { } scannerSettings)
        {
            await scanner.PortProfiles.RestoreAsync(package.PortProfiles);
            await scanner.ScanProfiles.RestoreAsync(package.ScanProfiles);
            await scanner.Notes.RestoreAsync(package.DeviceNotes);
            await scanner.Settings.ReplaceAsync(scannerSettings);
        }

        ui.NotifySuccess(Loc.Get("Transfer_Restored"));
    }

    /// <summary>Everything except history, logs and data that can be downloaded again.</summary>
    private ExportPackage CreateBackup() => transfer.ExportAll(settings.Current) with
    {
        PortProfiles = scanner.PortProfiles.Own,
        ScanProfiles = scanner.ScanProfiles.Profiles,
        DeviceNotes = scanner.Notes.Notes,
        ScannerSettings = scanner.Settings.Current,
    };

    private async Task WriteAsync(ExportPackage package, string suggestedName)
    {
        var name = string.Join('_', suggestedName.Split(Path.GetInvalidFileNameChars()));
        if (ui.ChooseFileToSave($"{name}.json") is { } path)
        {
            await files.WriteAsync(path, package);
            ui.NotifySuccess(Loc.Format("Transfer_Exported", package.Profiles.Count + package.PortProfiles.Count + package.ScanProfiles.Count));
        }
    }

    private async Task<ExportPackage?> ReadAsync()
    {
        if (ui.ChooseFileToOpen() is not { } path)
        {
            return null;
        }

        try
        {
            return await files.ReadAsync(path);
        }
        catch (Exception exception) when (exception is InvalidDataException or NewerSchemaException or IOException or UnauthorizedAccessException)
        {
            var message = Loc.Get(exception is NewerSchemaException ? "Transfer_Newer" : "Transfer_Unreadable");
            await ui.ShowErrorAsync(Loc.Get("Error_Title"), $"{message}{Environment.NewLine}{Loc.Format("Result_Detail", exception.Message)}");
            return null;
        }
    }
}

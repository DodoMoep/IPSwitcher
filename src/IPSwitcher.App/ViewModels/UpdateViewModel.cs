using System.IO;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Localization;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Updates;
using Microsoft.Extensions.Logging;

namespace IPSwitcher.App.ViewModels;

/// <summary>Finds, downloads and starts updates. Every step that leaves the computer or runs something is confirmed.</summary>
public sealed partial class UpdateViewModel(IUpdateService updates, SettingsService settings, IUserInterface ui, TimeProvider time, ILogger<UpdateViewModel> logger)
    : ObservableObject
{
    private static readonly TimeSpan _automaticInterval = TimeSpan.FromDays(1);

    private ReleaseInfo? _release;
    private VerifiedUpdate? _verified;

    public bool IsConfigured => updates.IsConfigured;

    /// <summary>Opt-in: without it the app never connects by itself.</summary>
    public bool ChecksAutomatically
    {
        get => settings.Current.CheckForUpdates;
        set => SetAutomatic(value);
    }

    /// <summary>False while something is being looked for or downloaded.</summary>
    [ObservableProperty]
    public partial bool IsIdle { get; private set; } = true;

    public bool IncludesPreReleases
    {
        get => settings.Current.IncludePreReleases ?? updates.CurrentVersion.IsPreRelease;
        set => SetPreReleases(value);
    }

    [ObservableProperty]
    public partial string Status { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Notes { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial double Progress { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    public partial bool CanDownload { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand))]
    public partial bool CanInstall { get; private set; }

    public string InstallText => Loc.Get(_verified?.Kind == PackageKind.Portable ? "Update_ShowFile" : "Update_Install");

    /// <summary>Called at startup. Problems are only logged, because the user did not ask for anything.</summary>
    public async Task CheckAutomaticallyAsync()
    {
        var now = time.GetUtcNow();
        if (!IsConfigured || !settings.Current.CheckForUpdates || now - settings.Current.LastUpdateCheck < _automaticInterval)
        {
            return;
        }

        try
        {
            await settings.UpdateAsync(s => s with { LastUpdateCheck = now });
            await FindAsync(CancellationToken.None);
            if (_release is not null)
            {
                ui.NotifySuccess(Loc.Format("Update_Notification", _release.Version));
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            logger.LogInformation(exception, "The automatic update check failed");
        }
    }

    private async void SetAutomatic(bool value)
    {
        if (value != settings.Current.CheckForUpdates)
        {
            await settings.UpdateAsync(s => s with { CheckForUpdates = value });
            OnPropertyChanged(nameof(ChecksAutomatically));
        }
    }

    private async void SetPreReleases(bool value)
    {
        if (value != IncludesPreReleases)
        {
            // What was found so far may not be wanted any more.
            Reset();
            Status = string.Empty;
            await settings.UpdateAsync(s => s with { IncludePreReleases = value });
            OnPropertyChanged(nameof(IncludesPreReleases));
        }
    }

    private void Reset()
    {
        _release = null;
        CanDownload = false;
        Notes = string.Empty;
    }

    private async Task FindAsync(CancellationToken cancellationToken)
    {
        Reset();
        var includesPreReleases = IncludesPreReleases;
        _release = await updates.FindUpdateAsync(includesPreReleases, cancellationToken);
        Status = _release is null ? Loc.Get(includesPreReleases ? "Update_None" : "Update_NoneStable") : Loc.Format("Update_Available", _release.Version);
        Notes = _release?.Notes ?? string.Empty;
        CanDownload = _release is not null && _verified?.Version != _release.Version;
    }

    [RelayCommand]
    private async Task CheckAsync(CancellationToken cancellationToken)
    {
        Status = Loc.Get("Tools_Connecting");
        IsIdle = false;
        try
        {
            await FindAsync(cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning(exception, "The update check failed");
            Status = Loc.Format("Update_CheckFailed", exception.Message);
        }
        finally
        {
            IsIdle = true;
        }
    }

    [RelayCommand(CanExecute = nameof(CanDownload), IncludeCancelCommand = true)]
    private async Task DownloadAsync(CancellationToken cancellationToken)
    {
        var release = _release!;
        Status = Loc.Format("Update_Downloading", release.Version);
        Progress = 0;
        IsIdle = false;
        try
        {
            _verified = await updates.DownloadAsync(release, new Progress<double>(p => Progress = p * 100), cancellationToken);
            CanDownload = false;
            CanInstall = true;
            OnPropertyChanged(nameof(InstallText));
            Status = Loc.Format("Update_Verified", release.Version);
        }
        catch (OperationCanceledException)
        {
            Status = Loc.Get("Tools_Stopped");
        }
        catch (UpdateVerificationException exception)
        {
            logger.LogError(exception, "The update was rejected");
            Status = Loc.Format("Update_Rejected", exception.Message);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "The download failed");
            Status = Loc.Format("Update_DownloadFailed", exception.Message);
        }
        finally
        {
            IsIdle = true;
        }
    }

    [RelayCommand(CanExecute = nameof(CanInstall))]
    private async Task InstallAsync()
    {
        var update = _verified!;
        if (update.Kind == PackageKind.Portable)
        {
            // A running program cannot replace itself; unpacking over the old files keeps the data folder.
            ui.OpenFolder(Path.GetDirectoryName(update.Path)!);
            return;
        }

        if (!await ui.ConfirmAsync(Loc.Get("Update_Install"), Loc.Format("Update_InstallText", update.Version), Loc.Get("Update_Install")))
        {
            return;
        }

        try
        {
            updates.StartInstaller(update);
            ui.Exit();
        }
        catch (Exception exception) when (exception is UpdateVerificationException or IOException or System.ComponentModel.Win32Exception)
        {
            logger.LogError(exception, "The installer was not started");
            _verified = null;
            CanInstall = false;
            CanDownload = _release is not null;
            Status = Loc.Format("Update_Rejected", exception.Message);
        }
    }
}

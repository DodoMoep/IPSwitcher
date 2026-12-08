using System.IO;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Localization;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Scanning;
using Microsoft.Extensions.Logging;

namespace IPSwitcher.App.ViewModels;

/// <summary>State and update of the vendor data.</summary>
public sealed partial class VendorViewModel(
    VendorService vendors, ScannerSettingsService settings, IUserInterface ui, TimeProvider time, ILogger<VendorViewModel> logger) : ObservableObject
{
    private static readonly TimeSpan _updateInterval = TimeSpan.FromDays(30);
    private static readonly TimeSpan _retryInterval = TimeSpan.FromDays(1);

    /// <summary>Raised on the UI thread when names may have changed.</summary>
    public event EventHandler? Changed;

    [ObservableProperty]
    public partial string Status { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand), nameof(ImportCommand))]
    public partial bool IsBusy { get; private set; }

    public bool UpdatesAutomatically
    {
        get => settings.Current.UpdatesVendorsAutomatically;
        set
        {
            if (value != UpdatesAutomatically)
            {
                SetAutomatic(value);
            }
        }
    }

    private bool CanUpdate => !IsBusy;

    public string? Find(string? macAddress) => vendors.Find(macAddress);

    /// <summary>Called whenever the scanner is opened.</summary>
    public async Task LoadAsync()
    {
        try
        {
            await vendors.LoadAsync();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NewerSchemaException)
        {
            logger.LogWarning(exception, "Reading the vendor data failed");
            Status = Loc.Format("Vendor_Failed", exception.Message);
            return;
        }

        ShowState();
        var now = time.GetUtcNow();
        if (UpdatesAutomatically && !IsBusy
            && now - (vendors.Data.UpdatedAt ?? DateTimeOffset.MinValue) > _updateInterval
            && now - settings.Current.LastVendorCheck > _retryInterval)
        {
            await DownloadAsync(CancellationToken.None);
        }
    }

    private async void SetAutomatic(bool value)
    {
        await settings.UpdateAsync(s => s with { UpdatesVendorsAutomatically = value });
        OnPropertyChanged(nameof(UpdatesAutomatically));
    }

    private void ShowState()
    {
        var data = vendors.Data;
        Status = data.UpdatedAt is { } updated
            ? Loc.Format("Vendor_State", data.Names.Count, data.PublishedAt?.ToLocalTime().ToString("d", System.Globalization.CultureInfo.CurrentCulture) ?? "?", updated.ToLocalTime())
            : Loc.Get("Vendor_None");
    }

    [RelayCommand(CanExecute = nameof(CanUpdate))]
    private Task DownloadAsync(CancellationToken cancellationToken) => ChangeAsync(
        async () =>
        {
            await settings.UpdateAsync(s => s with { LastVendorCheck = time.GetUtcNow() });
            await vendors.UpdateAsync(cancellationToken);
        },
        "Vendor_DownloadFailed");

    [RelayCommand(CanExecute = nameof(CanUpdate))]
    private async Task ImportAsync(CancellationToken cancellationToken)
    {
        if (ui.ChooseVendorFiles() is { Count: > 0 } paths)
        {
            await ChangeAsync(() => vendors.ImportAsync(paths, cancellationToken), "Vendor_Failed");
        }
    }

    private async Task ChangeAsync(Func<Task> change, string errorKey)
    {
        IsBusy = true;
        Status = Loc.Get("Vendor_Loading");
        try
        {
            await change();
            ShowState();
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or NewerSchemaException)
        {
            logger.LogWarning(exception, "Updating the vendor data failed");
            Status = Loc.Format(errorKey, exception.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }
}

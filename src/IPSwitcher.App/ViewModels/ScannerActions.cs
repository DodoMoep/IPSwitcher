using IPSwitcher.App.Localization;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Net;
using IPSwitcher.Core.Scanning;

namespace IPSwitcher.App.ViewModels;

/// <summary>Opens the scanner from other pages with everything filled in. None of this starts a scan.</summary>
public sealed class ScannerActions(ScannerViewModel scanner, ScanProfileService scanProfiles, IUserInterface ui)
{
    public Task OpenAsync(NetworkAdapterInfo adapter) => OpenAsync(scanner.GetConfiguration() with { Interface = adapter.Identity, SourceAddress = null, Ranges = string.Empty });

    /// <param name="adapter">Interface the profile was applied to; null uses the preferred one.</param>
    public async Task OpenAsync(NetworkProfile profile, NetworkAdapterInfo? adapter = null)
    {
        var identity = adapter?.Identity ?? profile.PreferredInterface;
        if (scanProfiles.Find(profile.ScanProfileId) is { } linked)
        {
            await OpenAsync(linked.Configuration with { Interface = identity ?? linked.Configuration.Interface }, linked.Id);
            return;
        }

        var address = profile.Ipv4.Mode == Ipv4Mode.Static ? profile.Ipv4.Addresses.FirstOrDefault() : null;
        await OpenAsync(scanner.GetConfiguration() with
        {
            Interface = identity,
            SourceAddress = address?.Address,
            Ranges = address is not null && Ipv4.TryParse(address.Address, out var value)
                ? $"{Ipv4.Format(Ipv4.NetworkAddress(value, address.PrefixLength))}/{address.PrefixLength}"
                : string.Empty,
        });
    }

    /// <summary>Called after a profile was applied. Does nothing for profiles without a linked scan.</summary>
    public async Task OfferAsync(NetworkProfile profile, NetworkAdapterInfo adapter)
    {
        if (scanProfiles.Find(profile.ScanProfileId) is { } linked
            && await ui.ConfirmAsync(Loc.Get("Nav_Scanner"), Loc.Format("Scan_OfferText", linked.Name, profile.Name), Loc.Get("Scan_Open")))
        {
            await OpenAsync(profile, adapter);
        }
    }

    private async Task OpenAsync(ScanConfiguration configuration, Guid? scanProfileId = null)
    {
        if (scanner.IsScanning)
        {
            await ui.ShowErrorAsync(Loc.Get("Nav_Scanner"), Loc.Get("Scan_StillRunning"));
        }
        else
        {
            if (scanProfileId is { } id)
            {
                scanner.Profiles.Select(id);
            }

            scanner.Apply(configuration);
        }

        ui.ShowScanner();
    }
}

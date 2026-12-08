using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Localization;
using IPSwitcher.App.Services;
using IPSwitcher.App.ViewModels.Tools;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Net;
using IPSwitcher.Core.Profiles;
using IPSwitcher.Core.Scanning;

namespace IPSwitcher.App.ViewModels;

public enum DeviceField
{
    Address,
    Mac,
    HostName,
    FullName,
    OpenPorts,
    All,
}

/// <summary>What can be done with a device in the results of a scan.</summary>
public sealed partial class DeviceActions(
    ToolsViewModel tools, IDeviceLauncher launcher, ProfileService profiles, ScannerStorage storage, INetworkMonitor monitor, IUserInterface ui) : ObservableObject
{
    private const int DefaultHttpPort = 80;
    private const int DefaultHttpsPort = 443;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShowDetailsCommand), nameof(OpenCommand), nameof(OpenOtherPortCommand), nameof(UseToolCommand), nameof(CopyCommand), nameof(CreateProfileCommand))]
    public partial ScanItem? Selected { get; set; }

    /// <summary>Interface and source address of the scan.</summary>
    public (NetworkAdapterInfo Adapter, AddressEntry Source)? Origin { get; set; }

    /// <summary>Ranges of the scan as entered by the user.</summary>
    public string Ranges { get; set; } = string.Empty;

    /// <summary>Tells whether a device was found at an address.</summary>
    public Func<string, bool> IsFound { get; set; } = _ => false;

    private bool HasSelection => Selected is not null;

    private bool CanCreateProfile => FindNetwork() is not null;

    private static string GetField(ScanItem item, DeviceField field) => field switch
    {
        DeviceField.Address => item.Address,
        DeviceField.Mac => item.Mac,
        DeviceField.HostName => item.HostName,
        DeviceField.FullName => item.FullName,
        DeviceField.OpenPorts => item.OpenPortsText,
        _ => item.ToReport(),
    };

    /// <summary>
    /// The highest address at which nothing was found, because routers and DHCP servers usually begin at the lower end.
    /// </summary>
    private string? SuggestAddress(NetworkAdapterInfo? adapter, string network)
    {
        if (!SubnetInfo.TryCalculate(network, string.Empty, out var subnet, out _)
            || !Ipv4.TryParse(subnet!.FirstHost, out var first) || !Ipv4.TryParse(subnet.LastHost, out var last))
        {
            return null;
        }

        for (long value = last; value >= first; value--)
        {
            var address = Ipv4.Format((uint)value);
            if (!IsFound(address) && adapter?.Ipv4Gateways.Contains(address) != true && adapter?.DnsServers.Contains(address) != true
                && !monitor.Adapters.Any(a => a.Ipv4Addresses.Any(i => i.Address == address)))
            {
                return address;
            }
        }

        return null;
    }

    /// <summary>
    /// The network of the selected device: that of the interface, or else a scanned range in CIDR notation, whose gateway
    /// and DNS servers are not known.
    /// </summary>
    private (uint Address, int PrefixLength, NetworkAdapterInfo? Adapter)? FindNetwork()
    {
        if (Selected is not { } item)
        {
            return null;
        }

        if (Origin is { } origin && Ipv4.TryParse(origin.Source.Address, out var own) && Ipv4.Contains(own, origin.Source.PrefixLength, item.SortKey))
        {
            return (Ipv4.NetworkAddress(own, origin.Source.PrefixLength), origin.Source.PrefixLength, origin.Adapter);
        }

        foreach (var part in Ranges.Split(',', ';').Where(r => r.Contains('/')))
        {
            if (SubnetInfo.TryCalculate(part.Trim(), string.Empty, out var subnet, out _)
                && Ipv4.TryParse(subnet!.Network, out var network) && Ipv4.Contains(network, subnet.PrefixLength, item.SortKey))
            {
                return (network, subnet.PrefixLength, null);
            }
        }

        return null;
    }

    private bool CanCopy(DeviceField field) => Selected is { } item && GetField(item, field).Length > 0;

    private async Task LaunchAsync(RemoteService service, int? port = null, string user = "")
    {
        var address = IPAddress.Parse(Selected!.Address);
        try
        {
            await Task.Run(() => launcher.Open(service, address, port, user));
        }
        catch (Win32Exception exception)
        {
            // The framework puts technical details in front of the message of Windows.
            await ui.ShowErrorAsync(Loc.Get("Error_Title"), Loc.Format("Device_OpenFailed", address, new Win32Exception(exception.NativeErrorCode).Message));
        }
        catch (FileNotFoundException)
        {
            await ui.ShowErrorAsync(Loc.Get("Error_Title"), Loc.Get("Device_NoSsh"));
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task ShowDetailsAsync()
    {
        var device = new DeviceViewModel(Selected!);
        if (ui.ShowDevice(device))
        {
            await storage.Notes.SetAsync(device.Key, device.Name, device.Description);
        }
    }

    /// <summary>Windows can try for most of a minute to reach a device. Others can be opened in the meantime.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection), AllowConcurrentExecutions = true)]
    private async Task OpenAsync(RemoteService service)
    {
        var user = string.Empty;
        if (service == RemoteService.Ssh)
        {
            var entered = ui.PromptForText(
                Loc.Format("Device_SshTitle", Selected!.Address),
                Loc.Get("Device_SshUser"),
                string.Empty,
                text => DeviceLauncher.IsValidUser(text.Trim()) ? null : Loc.Get("Device_SshUserInvalid"));
            if (entered is null)
            {
                return;
            }

            user = entered.Trim();
        }

        await LaunchAsync(service, user: user);
    }

    [RelayCommand(CanExecute = nameof(HasSelection), AllowConcurrentExecutions = true)]
    private async Task OpenOtherPortAsync(RemoteService service)
    {
        var suggestion = Selected!.Result.Ports?.Open.FirstOrDefault(p =>
            p is not (DefaultHttpPort or DefaultHttpsPort) && KnownPorts.GetService(p) == (service == RemoteService.Https ? "HTTPS" : "HTTP")) ?? 0;
        var text = ui.PromptForText(
            Loc.Get(service == RemoteService.Https ? "Device_HttpsPort" : "Device_HttpPort"),
            Loc.Get("Tools_PortNumber"),
            (suggestion != 0 ? suggestion : service == RemoteService.Https ? 8443 : 8080).ToString(CultureInfo.InvariantCulture),
            t => PortList.TryParsePort(t, out _) ? null : Loc.Get("Tools_InvalidPort"));
        if (PortList.TryParsePort(text, out var port))
        {
            await LaunchAsync(service, port);
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void UseTool(DeviceTool tool)
    {
        tools.Open(tool, Selected!.Address, Origin?.Adapter, Origin?.Source, Selected.Result.Ports?.Open is [var port, ..] ? port : null);
        ui.ShowTools();
    }

    [RelayCommand(CanExecute = nameof(CanCopy))]
    private void Copy(DeviceField field) => ui.CopyText(GetField(Selected!, field));

    /// <summary>Uses the network of the device, but never its address.</summary>
    [RelayCommand(CanExecute = nameof(CanCreateProfile))]
    private async Task CreateProfileAsync()
    {
        var (networkAddress, prefixLength, adapter) = FindNetwork()!.Value;
        var network = $"{Ipv4.Format(networkAddress)}/{prefixLength}";
        var address = SuggestAddress(adapter, network);
        var message = address is null ? Loc.Get("Device_NoAddress") : Loc.Format("Device_SuggestedAddress", address);
        if (!await ui.ConfirmAsync(Loc.Format("Device_ProfileTitle", network), message, Loc.Get("Device_OpenEditor")))
        {
            return;
        }

        var servers = adapter?.DnsServers.Where(s => Ipv4.TryParse(s, out _)).ToList() ?? [];
        var editor = ProfileEditorViewModel.ForProfile(
            new NetworkProfile
            {
                Name = network,
                PreferredInterface = adapter?.Identity,
                Ipv4 = new Ipv4Settings
                {
                    Mode = Ipv4Mode.Static,
                    Addresses = [new AddressEntry(address ?? string.Empty, prefixLength)],
                    Gateway = adapter?.Ipv4Gateways.FirstOrDefault(g => Ipv4.TryParse(g, out var value) && Ipv4.Contains(networkAddress, prefixLength, value)),
                },
                Dns = new DnsSettings { Mode = servers.Count > 0 ? DnsMode.Manual : DnsMode.Unchanged, Servers = servers },
            },
            isNew: true,
            monitor.Adapters,
            storage.Categories.Categories,
            storage.ScanProfiles.Profiles);
        if (ui.ShowEditor(editor))
        {
            await profiles.SaveAsync(editor.ToProfile());
        }
    }
}

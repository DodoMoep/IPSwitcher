using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Localization;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Diagnostics;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Net;

namespace IPSwitcher.App.ViewModels.Tools;

/// <summary>The tabs of the page, in their order.</summary>
public enum ToolTab
{
    Ping,
    Dns,
    Port,
    Traceroute,
    Subnet,
    Routes,
    Neighbors,
}

/// <summary>Tools that can be opened for a device.</summary>
public enum DeviceTool
{
    Ping,
    ContinuousPing,
    Traceroute,
    Dns,
    Port,
    Subnet,
}

public sealed partial class ToolsViewModel(
    PingViewModel ping,
    TracerouteViewModel traceroute,
    PortTestViewModel port,
    DnsLookupViewModel dns,
    SubnetViewModel subnet,
    RoutesViewModel routes,
    NeighborsViewModel neighbors,
    INetworkMonitor monitor,
    IUserInterface ui) : ObservableObject
{
    [ObservableProperty]
    public partial int SelectedTab { get; set; }

    public PingViewModel Ping => ping;

    public TracerouteViewModel Traceroute => traceroute;

    public PortTestViewModel Port => port;

    public DnsLookupViewModel Dns => dns;

    public SubnetViewModel Subnet => subnet;

    public RoutesViewModel Routes => routes;

    public NeighborsViewModel Neighbors => neighbors;

    /// <summary>Fills in a tool for a device and starts it, unless there is something left to choose.</summary>
    /// <param name="source">Local address to send from.</param>
    /// <param name="port">Port to suggest for the port test.</param>
    public void Open(DeviceTool tool, string address, NetworkAdapterInfo? adapter, AddressEntry? source, int? port)
    {
        SelectedTab = (int)(tool switch
        {
            DeviceTool.Traceroute => ToolTab.Traceroute,
            DeviceTool.Dns => ToolTab.Dns,
            DeviceTool.Port => ToolTab.Port,
            DeviceTool.Subnet => ToolTab.Subnet,
            _ => ToolTab.Ping,
        });
        switch (tool)
        {
            case DeviceTool.Traceroute:
                _ = RestartAsync(traceroute.StartCommand, () => traceroute.Host = address);
                break;
            case DeviceTool.Dns:
                _ = RestartAsync(dns.StartCommand, () =>
                {
                    dns.Name = address;
                    dns.Server = adapter?.DnsServers.FirstOrDefault() ?? dns.Server;
                });
                break;
            case DeviceTool.Port:
                Port.Host = address;
                Port.Port = port?.ToString(CultureInfo.InvariantCulture) ?? Port.Port;
                break;
            case DeviceTool.Subnet:
                subnet.Address = address;
                subnet.Prefix = source is not null && Ipv4.TryParse(source.Address, out var own) && Ipv4.TryParse(address, out var target)
                    && Ipv4.Contains(own, source.PrefixLength, target) ? source.PrefixLength.ToString(CultureInfo.InvariantCulture) : subnet.Prefix;
                break;
            default:
                _ = RestartAsync(ping.StartCommand, () =>
                {
                    ping.Host = address;
                    ping.Preference = AddressPreference.Automatic;
                    ping.IsContinuous = tool == DeviceTool.ContinuousPing;
                    ping.Source = ping.Sources.FirstOrDefault(s => s.Value == source?.Address) ?? ping.Sources[0];
                });
                break;
        }
    }

    /// <summary>The tool may still be busy with another device.</summary>
    private static async Task RestartAsync(IAsyncRelayCommand command, Action prepare)
    {
        if (command is { IsRunning: true, ExecutionTask: { } running })
        {
            command.Cancel();
            await running;
        }

        prepare();

        // The command reports its own errors; a continuous ping would never be finished.
        if (command.CanExecute(null))
        {
            command.Execute(null);
        }
    }

    /// <summary>All connected interfaces, for example for a support ticket.</summary>
    [RelayCommand]
    private void CopyConfiguration()
    {
        ui.CopyText(string.Join(
            Environment.NewLine + Environment.NewLine,
            monitor.Adapters.Where(a => a.IsConnected).Select(a => new AdapterItem(a).ToReport())));
        ui.NotifySuccess(Loc.Get("Tools_Copied"));
    }
}

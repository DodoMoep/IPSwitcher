using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Localization;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Abstractions;

namespace IPSwitcher.App.ViewModels.Tools;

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
    public PingViewModel Ping => ping;

    public TracerouteViewModel Traceroute => traceroute;

    public PortTestViewModel Port => port;

    public DnsLookupViewModel Dns => dns;

    public SubnetViewModel Subnet => subnet;

    public RoutesViewModel Routes => routes;

    public NeighborsViewModel Neighbors => neighbors;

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

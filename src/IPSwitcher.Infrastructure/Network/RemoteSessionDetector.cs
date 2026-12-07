using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Models;
using Microsoft.Win32;

namespace IPSwitcher.Infrastructure.Network;

/// <summary>Looks for established connections to the local Remote Desktop port.</summary>
public sealed partial class RemoteSessionDetector : IRemoteSessionDetector
{
    private const int SystemMetricRemoteSession = 0x1000;

    public bool MayCarryRemoteSession(NetworkAdapterInfo adapter)
    {
        if (!adapter.IsConnected)
        {
            return false;
        }

        var port = GetRemoteDesktopPort();
        var endpoints = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections()
            .Where(c => c.State == TcpState.Established && c.LocalEndPoint.Port == port)
            .Select(c => c.LocalEndPoint.Address.ToString())
            .ToHashSet();
        if (endpoints.Count == 0)
        {
            // In a remote session without a visible connection (for example through a gateway), be cautious.
            return GetSystemMetrics(SystemMetricRemoteSession) != 0;
        }

        return adapter.Ipv4Addresses.Any(a => endpoints.Contains(a.Address))
            || adapter.Configuration?.Ipv6?.Addresses.Any(a => endpoints.Contains(a.Address)) == true;
    }

    private static int GetRemoteDesktopPort()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations\RDP-Tcp");
        return key?.GetValue("PortNumber") is int port ? port : 3389;
    }

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetSystemMetrics(int index);
}

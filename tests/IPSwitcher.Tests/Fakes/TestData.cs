using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Models;

namespace IPSwitcher.Tests.Fakes;

internal static class TestData
{
    public static readonly Guid AdapterId = new("11111111-1111-1111-1111-111111111111");

    public static InterfaceSnapshot DhcpSnapshot(string name = "Ethernet") => new()
    {
        Interface = new InterfaceIdentity(AdapterId, "00-11-22-33-44-55", name, "Test adapter"),
        CapturedAt = DateTimeOffset.UnixEpoch,
        Ipv4 = new Ipv4State { DhcpEnabled = true, InterfaceMetric = 25 },
        Dns = new DnsState(),
    };

    public static InterfaceSnapshot StaticSnapshot() => DhcpSnapshot() with
    {
        Ipv4 = new Ipv4State
        {
            DhcpEnabled = false,
            StaticAddresses = [new("192.168.10.50", 24), new("172.16.0.5", 16)],
            Gateways = [new("192.168.10.1", 256)],
            AutomaticMetric = false,
            InterfaceMetric = 15,
        },
        Dns = new DnsState { StaticIpv4Servers = ["192.168.10.1", "1.1.1.1"], Suffix = "office.local", RegisterAddresses = false },
        StaticRoutes = [new("10.20.0.0/16", "192.168.10.254", 5)],
    };

    public static NetworkAdapterInfo Adapter(InterfaceSnapshot? configuration = null) => new()
    {
        Identity = (configuration ?? DhcpSnapshot()).Interface,
        InterfaceIndex = 7,
        Kind = AdapterKind.Ethernet,
        Status = AdapterStatus.Connected,
        Configuration = configuration ?? DhcpSnapshot(),
    };

    public static NetworkAdapterInfo OtherAdapter(string address, int prefix, params string[] gateways) => Adapter() with
    {
        Identity = new InterfaceIdentity(Guid.NewGuid(), "AA-AA-AA-AA-AA-AA", "WLAN", "Other adapter"),
        Ipv4Addresses = [new(address, prefix, AddressOrigin.Dhcp, AddressState.Active)],
        Ipv4Gateways = gateways,
    };

    public static InterfaceTarget StaticTarget() => new()
    {
        Ipv4Mode = Ipv4Mode.Static,
        Addresses = [new("192.168.1.10", 24)],
        Gateways = [new("192.168.1.1")],
        DnsIpv4Servers = ["192.168.1.1"],
    };

    public static NetworkProfile Profile(string name = "Customer A") => new()
    {
        Name = name,
        Ipv4 = new Ipv4Settings { Mode = Ipv4Mode.Static, Addresses = [new("192.168.1.10", 24)], Gateway = "192.168.1.1" },
        Dns = new DnsSettings { Mode = DnsMode.Manual, Servers = ["192.168.1.1"] },
    };
}

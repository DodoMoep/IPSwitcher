using System.Net;
using IPSwitcher.Core.Diagnostics;
using IPSwitcher.Core.Scanning;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

public class MulticastDnsTests
{
    private const string Printer = "192.168.1.10";
    private const string Enumeration = "_services._dns-sd._udp.local";

    private readonly FakeLan _lan = new();

    [Fact]
    public async Task Finds_names_and_services()
    {
        _lan.Announce(Printer, Enumeration, Ptr(Enumeration, "_ipp._tcp.local"));
        _lan.Announce(Printer, "_ipp._tcp.local", Ptr("_ipp._tcp.local", "Printer 2.OG._ipp._tcp.local"), Srv("Printer 2.OG._ipp._tcp.local", 631, "PRN.local"), A("prn.local", Printer));
        _lan.Announce("192.168.1.11", "11.1.168.192.in-addr.arpa", Ptr("11.1.168.192.in-addr.arpa", "laptop.local"));
        var devices = await BrowseAsync(Printer, "192.168.1.11");
        Assert.Equal("prn.local", devices[Printer].HostName, ignoreCase: true);
        Assert.Equal(new AnnouncedService("_ipp._tcp", "Printer 2.OG", 631), Assert.Single(devices[Printer].Services));
        Assert.Equal("laptop.local", devices["192.168.1.11"].HostName);
        Assert.Equal(2, devices.Count);
    }

    [Fact]
    public async Task Without_an_address_the_sender_owns_the_service()
    {
        _lan.Announce(Printer, Enumeration, Ptr(Enumeration, "_http._tcp.local"));
        _lan.Announce(Printer, "_http._tcp.local", Ptr("_http._tcp.local", "Web._http._tcp.local"));
        var device = Assert.Single(await BrowseAsync());
        Assert.Equal(Printer, device.Key);
        Assert.Equal(new AnnouncedService("_http._tcp", "Web", null), Assert.Single(device.Value.Services));
    }

    /// <summary>A router that repeats the announcements of another network does not offer these services itself.</summary>
    [Fact]
    public async Task Repeated_announcements_are_not_assigned_to_the_router()
    {
        _lan.Announce("192.168.1.1", Enumeration, Ptr(Enumeration, "_ipp._tcp.local"));
        _lan.Announce("192.168.1.1", "_ipp._tcp.local", Ptr("_ipp._tcp.local", "P._ipp._tcp.local"), Srv("P._ipp._tcp.local", 631, "p.local"), A("p.local", "10.0.0.9"));
        Assert.Equal("10.0.0.9", Assert.Single(await BrowseAsync()).Key);
    }

    [Fact]
    public async Task Asks_only_for_proper_service_types_and_limits_their_number()
    {
        _lan.Announce(Printer, Enumeration, [
            Ptr(Enumeration, "www.example.com"),
            Ptr(Enumeration, "_x._tcp.example.com"),
            Ptr(Enumeration, "_bad name._tcp.local"),
            .. Enumerable.Range(0, 500).Select(i => Ptr(Enumeration, $"_s{i}._tcp.local"))]);
        await BrowseAsync();
        var asked = _lan.MulticastNames.Where(n => n != Enumeration).ToList();
        Assert.Equal(64, asked.Count);
        Assert.All(asked, n => Assert.StartsWith("_s", n, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Broken_records_are_ignored()
    {
        _lan.Announce(Printer, Enumeration, Ptr(Enumeration, "_ipp._tcp.local"), new(string.Empty, "SRV", default, "x"), Ptr("_ipp._tcp.local", "_ipp._tcp.local"), A("p.local", Printer));
        var device = Assert.Single(await BrowseAsync());
        Assert.Empty(device.Value.Services);
    }

    [Fact]
    public void Reads_additional_records()
    {
        // No question, one PTR answer and one additional A record whose class has the cache flush bit.
        byte[] message =
        [
            0, 0, 0x84, 0, 0, 0, 0, 1, 0, 0, 0, 1,
            4, (byte)'_', (byte)'i', (byte)'p', (byte)'p', 0, 0, 12, 0, 1, 0, 0, 0, 10, 0, 4, 1, (byte)'P', 0xC0, 12,
            1, (byte)'h', 0, 0, 1, 0x80, 1, 0, 0, 0, 10, 0, 4, 192, 168, 1, 10,
        ];
        var records = DnsMessage.DecodeMulticast(message);
        Assert.Equal([("_ipp", "PTR", "P._ipp"), ("h", "A", Printer)], records.Select(r => (r.Name, r.Type, r.Data)));
        for (var length = 0; length < message.Length; length++)
        {
            Assert.Throws<InvalidDataException>(() => DnsMessage.DecodeMulticast(message.AsSpan(0, length)));
        }

        Assert.Throws<InvalidDataException>(() => DnsMessage.DecodeMulticast(DnsMessage.EncodeQuestion(1, "a.local", DnsRecordType.PTR, isMulticast: true)));
    }

    /// <summary>Whatever a device sends, the only possible error is the expected one.</summary>
    [Fact]
    public void Random_packets_do_no_harm()
    {
        var random = new Random(1);
        byte[] valid =
        [
            0, 0, 0x84, 0, 0, 0, 0, 2, 0, 0, 0, 1,
            4, (byte)'_', (byte)'i', (byte)'p', (byte)'p', 0, 0, 12, 0, 1, 0, 0, 0, 10, 0, 4, 1, (byte)'P', 0xC0, 12,
            0xC0, 28, 0, 33, 0, 1, 0, 0, 0, 10, 0, 9, 0, 0, 0, 0, 2, 0x77, 1, (byte)'h', 0,
            1, (byte)'h', 0, 0, 16, 0, 1, 0, 0, 0, 10, 0, 3, 2, (byte)'a', (byte)'b',
        ];
        Assert.Equal(3, DnsMessage.DecodeMulticast(valid).Count);
        var rejected = 0;
        for (var i = 0; i < 50_000; i++)
        {
            var packet = i % 5 == 0 ? new byte[random.Next(200)] : valid.ToArray();
            if (i % 5 == 0)
            {
                random.NextBytes(packet);
            }

            for (var k = random.Next(4); k > 0 && packet.Length > 0; k--)
            {
                packet[random.Next(packet.Length)] = (byte)random.Next(256);
            }

            try
            {
                DnsMessage.DecodeMulticast(packet);
            }
            catch (InvalidDataException)
            {
                rejected++;
            }
        }

        Assert.InRange(rejected, 1000, 49_000);
    }

    /// <summary>"\u202Egnp.exe" would be shown as "exe.png".</summary>
    [Fact]
    public void Names_cannot_change_the_direction_of_writing()
    {
        byte[] name = [.. System.Text.Encoding.UTF8.GetBytes("a\u202Eb\u2066c")];
        byte[] message = [0, 0, 0x84, 0, 0, 0, 0, 1, 0, 0, 0, 0, (byte)name.Length, .. name, 0, 0, 1, 0, 1, 0, 0, 0, 1, 0, 4, 1, 2, 3, 4];
        Assert.Equal("a\uFFFDb\uFFFDc", Assert.Single(DnsMessage.DecodeMulticast(message)).Name);
    }

    private static DnsRecord Ptr(string name, string data) => new(name, "PTR", default, data);

    private static DnsRecord Srv(string name, int port, string target) => new(name, "SRV", default, $"0 0 {port} {target}");

    private static DnsRecord A(string name, string address) => new(name, "A", default, address);

    private Task<IReadOnlyDictionary<string, AnnouncedDevice>> BrowseAsync(params string[] devices) =>
        new MulticastDns(_lan).BrowseAsync(IPAddress.Parse("192.168.1.5"), devices, TestContext.Current.CancellationToken);
}

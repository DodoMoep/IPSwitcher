using System.Text;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Scanning;
using IPSwitcher.Infrastructure.Storage;
using IPSwitcher.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;

namespace IPSwitcher.Tests;

public sealed class ScanHistoryTests : IDisposable
{
    private const string Mac = "00-11-22-33-44-55";

    private static readonly DateTimeOffset _start = new(2026, 12, 8, 8, 0, 0, TimeSpan.Zero);

    private readonly TemporaryDirectory _directory = new();
    private readonly ScanHistoryStore _store;
    private readonly ScannerSettingsService _settings = new(new MemoryDocument<ScannerSettings>(new ScannerSettings { MaxScanAgeDays = 0 }));
    private readonly ScanHistoryService _history;

    public ScanHistoryTests()
    {
        _store = new ScanHistoryStore(_directory.Path, NullLogger<ScanHistoryStore>.Instance);
        _history = new ScanHistoryService(_store, _settings, TimeProvider.System);
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _settings.Dispose();
        _directory.Dispose();
    }

    [Fact]
    public void A_record_keeps_findings_and_remembers_what_was_checked()
    {
        var record = Record(
            _start,
            Found("192.168.1.1"),
            Silent("192.168.1.2"),
            Silent("192.168.1.3") with { FullName = "old.example" },
            Found("192.168.1.9") with { IsComplete = false });
        Assert.Equal(["192.168.1.1", "192.168.1.3", "192.168.1.9"], record.Results.Select(r => r.Address));
        Assert.Equal(("192.168.1.1 - 192.168.1.3", 2), (record.Checked, record.FoundCount));
    }

    [Fact]
    public async Task Everything_survives_saving()
    {
        var result = Found("192.168.1.1") with
        {
            FullName = "nas.example",
            NetBios = new("NAS", null) { IsDomainController = true },
            MdnsName = "nas.local",
            Services = [new("_smb._tcp", "Büro", 445), new("_x._udp", "y", null)],
            Ports = new PortResults { Open = [22, 445], Closed = "1-20", NoAnswer = "80" },
            UsedMethods = [DetectionMethod.Ping, DetectionMethod.Tcp],
            DetectedBy = [DetectionMethod.Tcp],
            Milliseconds = 3,
        };
        var record = Record(_start, result) with { ProfileName = "Office", Configuration = new() { Interface = TestData.Adapter().Identity, SourceAddress = "192.168.1.5", Ranges = "192.168.1.1" } };
        await _store.SaveAsync(record, Cancel);
        var loaded = await _store.LoadAsync(record.Id, Cancel);
        Assert.Equivalent(record, loaded, strict: true);
        var summary = Assert.Single(await _store.LoadSummariesAsync(Cancel));
        Assert.Equal((record.Id, "Office", record.Duration, typeof(ScanSummary)), (summary.Id, summary.ProfileName, summary.Duration, summary.GetType()));
        Assert.Null(await _store.LoadAsync(Guid.NewGuid(), Cancel));
    }

    [Fact]
    public async Task Damaged_and_foreign_files_are_left_alone()
    {
        await _store.SaveAsync(Record(_start), Cancel);
        var damaged = _directory.File("20200101T000000000_x.json");
        var foreign = _directory.File("my_notes.json");
        await File.WriteAllTextAsync(damaged, "{", Cancel);
        await File.WriteAllTextAsync(foreign, "{}", Cancel);
        Assert.Single(await _store.LoadSummariesAsync(Cancel));
        await _store.PruneAsync(1, null);
        Assert.Equal((false, true), (File.Exists(damaged), File.Exists(foreign)));
    }

    [Fact]
    public async Task Edited_files_cannot_smuggle_in_addresses()
    {
        var record = Record(_start, Found("192.168.1.1"), Found("192.168.1.2"));
        await _store.SaveAsync(record, Cancel);
        var file = Directory.GetFiles(_directory.Path).Single();
        await File.WriteAllTextAsync(file, (await File.ReadAllTextAsync(file, Cancel)).Replace("\"192.168.1.2\"", "\"evil & calc\"", StringComparison.Ordinal), Cancel);
        Assert.Equal("192.168.1.1", Assert.Single((await _store.LoadAsync(record.Id, Cancel))!.Results).Address);
    }

    [Fact]
    public async Task Old_and_surplus_scans_are_deleted()
    {
        var now = DateTimeOffset.UtcNow;
        var records = new[] { 400, 30, 20, 10 }.Select(days => Record(now.AddDays(-days))).ToList();
        foreach (var record in records)
        {
            await _store.SaveAsync(record, Cancel);
        }

        await _settings.UpdateAsync(s => s with { MaxScanAgeDays = 365 });
        Assert.Equal([records[3].Id, records[2].Id, records[1].Id], (await _history.LoadAsync()).Select(s => s.Id));
        await _settings.UpdateAsync(s => s with { MaxScans = 2 });
        var newest = Record(now);
        await _history.SaveAsync(newest);
        Assert.Equal([newest.Id, records[3].Id], (await _history.LoadAsync()).Select(s => s.Id));
        await _history.DeleteAsync([newest.Id, Guid.NewGuid()]);
        Assert.Equal(records[3].Id, Assert.Single(await _history.LoadAsync()).Id);
    }

    [Theory]
    [InlineData(true, false, ScanEnd.Completed, true)]
    [InlineData(true, false, ScanEnd.Cancelled, false)]
    [InlineData(true, true, ScanEnd.InterfaceChanged, true)]
    [InlineData(false, true, ScanEnd.Completed, false)]
    public async Task Saves_only_what_the_user_wants(bool saves, bool savesCancelled, ScanEnd end, bool expected)
    {
        await _settings.UpdateAsync(s => s with { SavesScans = saves, SavesCancelledScans = savesCancelled });
        Assert.Equal(expected, await _history.SaveAsync(Record(_start) with { End = end }));
        Assert.Equal(expected ? 1 : 0, Directory.GetFiles(_directory.Path).Length);
    }

    [Fact]
    public async Task Knows_when_devices_were_seen_even_if_their_address_changed()
    {
        await _store.SaveAsync(Record(_start, Found("192.168.1.1") with { MacAddress = Mac }, Silent("192.168.1.7") with { FullName = "x" }), Cancel);
        await _store.SaveAsync(Record(_start.AddDays(1), Found("192.168.1.2", 1) with { MacAddress = Mac }, Found("10.0.0.1", 1)), Cancel);
        await _store.SaveAsync(Record(_start.AddDays(2), Found("192.168.1.3", 2) with { MacAddress = Mac }), Cancel);
        var known = await _history.GetKnownDevicesAsync(_start.AddDays(2));
        Assert.Equal([Mac, "10.0.0.1"], known.Keys.Order());
        Assert.Equal(new KnownDevice(_start, _start.AddDays(1)), known[Mac]);
    }

    /// <summary>A large network with many devices must neither take long nor fill the disk.</summary>
    [Fact]
    public async Task Large_scans_stay_small()
    {
        var results = Enumerable.Range(0, 65_536).Select(i => i % 100 == 0
            ? Found($"10.0.{i >> 8}.{i & 255}") with { Ports = new PortResults { Open = [80], NoAnswer = "1-79, 81-65535" } }
            : Silent($"10.0.{i >> 8}.{i & 255}")).ToList();
        var record = Record(_start, [.. results]);
        await _store.SaveAsync(record, Cancel);
        Assert.Equal("10.0.0.0 - 10.0.255.255", record.Checked);
        Assert.InRange(new FileInfo(Directory.GetFiles(_directory.Path).Single()).Length, 1, 1_000_000);
    }

    internal static ScanRecord Record(DateTimeOffset start, params ScanResult[] results) =>
        ScanRecord.Create(start, TimeSpan.FromSeconds(5), new ScanConfiguration(), 24, null, ScanEnd.Completed, results);

    internal static ScanResult Found(string address, int days = 0) =>
        new() { Address = address, Status = HostStatus.Reachable, CheckedAt = _start.AddDays(days), InterfaceName = "Ethernet" };

    internal static ScanResult Silent(string address) => Found(address) with { Status = HostStatus.NoAnswer };
}

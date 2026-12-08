using System.Net.Http;
using IPSwitcher.App.ViewModels;
using IPSwitcher.Core.Diagnostics;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Scanning;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

public sealed class ScannerViewModelTests : IDisposable
{
    private static readonly NetworkAdapterInfo _adapter = TestData.Adapter() with
    {
        Ipv4Addresses = [new("192.168.1.5", 28, AddressOrigin.Dhcp, AddressState.Active), new("10.0.0.5", 30, AddressOrigin.Manual, AddressState.Active)],
        Ipv4Gateways = ["192.168.1.1"],
        DnsServers = ["192.168.1.1"],
    };

    private readonly ScannerFixture _fixture = new(_adapter);
    private readonly FakeLan _lan;
    private readonly FakeMonitor _monitor;
    private readonly FakeUserInterface _ui;
    private readonly FakeVendorSource _source;

    public ScannerViewModelTests()
    {
        (_lan, _monitor, _ui, _source) = (_fixture.Lan, _fixture.Monitor, _fixture.Ui, _fixture.VendorSource);
        _source.Lists.Add(new(new Dictionary<string, string> { ["001122"] = "Example" }, null));
    }

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public void Proposes_the_subnet_of_the_source_address()
    {
        var scanner = Create();
        Assert.Equal("192.168.1.0/28", scanner.RangeText);
        scanner.Source = scanner.Sources[1];
        Assert.Equal("10.0.0.4/30", scanner.RangeText);
    }

    [Fact]
    public void Keeps_what_the_user_has_typed()
    {
        var scanner = Create();
        scanner.RangeText = "192.168.1.7";
        scanner.Source = scanner.Sources[1];
        _monitor.Change(_adapter, TestData.OtherAdapter("172.16.0.2", 24));
        Assert.Equal(("192.168.1.7", "10.0.0.5/30", _adapter.Id), (scanner.RangeText, scanner.Source?.Text, scanner.Interface?.Value.Id));
    }

    [Fact]
    public void Cannot_start_without_valid_input()
    {
        var scanner = Create();
        Assert.True(scanner.StartCommand.CanExecute(null));
        scanner.RangeText = "192.168.1.300";
        Assert.False(scanner.StartCommand.CanExecute(null));
        Assert.NotEmpty(scanner.RangeError);
        scanner.RangeText = "10.0.0.0/8";
        Assert.False(scanner.StartCommand.CanExecute(null));
        scanner.RangeText = "192.168.1.7";
        scanner.DnsServer = "x";
        Assert.False(scanner.StartCommand.CanExecute(null));
        scanner.DnsServer = string.Empty;
        scanner.UsesPing = scanner.UsesArp = scanner.ResolvesNames = false;
        Assert.False(scanner.StartCommand.CanExecute(null));
        scanner.UsesArp = true;
        Assert.True(scanner.StartCommand.CanExecute(null));
        _monitor.Change(_adapter with { Status = AdapterStatus.Disabled });
        Assert.False(scanner.StartCommand.CanExecute(null));
    }

    [Fact]
    public async Task Shows_results_and_stores_the_options()
    {
        _lan.AddHost("192.168.1.10");
        _lan.Macs["192.168.1.10"] = "00-11-22-33-44-55";
        _lan.Macs["192.168.1.9"] = "DA-A1-19-00-00-01";
        var scanner = Create();
        await scanner.Vendor.DownloadCommand.ExecuteAsync(null);
        scanner.PingAttempts = 1;
        await scanner.StartCommand.ExecuteAsync(null);
        Assert.Empty(_ui.Confirmations);
        Assert.Equal(14, scanner.Items.Count);
        Assert.Equal(2, scanner.Items.Count(scanner.Matches));
        Assert.Equal("Example", scanner.Items.Single(i => i.Address == "192.168.1.10").Vendor);
        Assert.NotEmpty(scanner.Items.Single(i => i.Address == "192.168.1.9").Vendor);
        Assert.Equal((100.0, true, 1), (scanner.Percent, scanner.IsIdle, _fixture.Stored.Saved.Options.PingAttempts));

        scanner.Search = "EXAMPLE";
        Assert.Single(scanner.Items, scanner.Matches);
        scanner.Search = string.Empty;
        scanner.Filter = ScanFilter.All;
        Assert.All(scanner.Items, i => Assert.True(scanner.Matches(i)));
    }

    [Fact]
    public async Task Vendor_data_loaded_later_is_applied_to_existing_results()
    {
        _lan.Macs["192.168.1.10"] = "00-11-22-33-44-55";
        var scanner = Create();
        scanner.RangeText = "192.168.1.10";
        await scanner.StartCommand.ExecuteAsync(null);
        Assert.Empty(scanner.Items.Single().Vendor);
        await scanner.Vendor.ImportCommand.ExecuteAsync(null);
        Assert.Equal("Example", scanner.Items.Single().Vendor);
    }

    [Theory]
    [InlineData("10.9.9.9", false)]
    [InlineData("10.9.9.9", true)]
    [InlineData("10.9.0.0/21", false)]
    public async Task Asks_before_large_scans_and_foreign_networks(string range, bool confirms)
    {
        _ui.Confirms = confirms;
        var scanner = Create();
        scanner.RangeText = range;
        await scanner.StartCommand.ExecuteAsync(null);
        Assert.Single(_ui.Confirmations);
        Assert.Equal(confirms, !_lan.PingTargets.IsEmpty);
    }

    [Fact]
    public async Task Rechecks_only_the_selection_and_keeps_lost_devices_visible()
    {
        _lan.AddHost("192.168.1.9");
        _lan.AddHost("192.168.1.10");
        var scanner = Create();
        await scanner.StartCommand.ExecuteAsync(null);
        _lan.PingTargets.Clear();
        _lan.Pings.Remove("192.168.1.10");
        Assert.False(scanner.RecheckCommand.CanExecute(new List<ScanItem>()));
        await scanner.RecheckCommand.ExecuteAsync(scanner.Items.Where(i => i.Address == "192.168.1.10").ToList());
        Assert.Equal(["192.168.1.10"], _lan.PingTargets.Distinct());
        Assert.Equal(14, scanner.Items.Count);
        var lost = scanner.Items.Single(i => i.Address == "192.168.1.10");
        Assert.Equal(HostStatus.NoAnswer, lost.Result.Status);
        Assert.True(scanner.Matches(lost));
    }

    [Fact]
    public async Task Stopping_keeps_the_results()
    {
        _lan.Macs["192.168.1.1"] = "00-11-22-33-44-55";
        var scanner = Create();
        scanner.Parallelism = 1;
        scanner.UsesPing = false;
        scanner.AddressesPerSecond = 10;
        var scan = scanner.StartCommand.ExecuteAsync(null);
        while (scanner.Items.Count == 0)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.False(scanner.ClearCommand.CanExecute(null));
        scanner.StopCommand.Execute(null);
        await scan;
        Assert.InRange(scanner.Items.Count, 1, 13);
        Assert.True(scanner.IsIdle);
        scanner.ClearCommand.Execute(null);
        Assert.Empty(scanner.Items);
    }

    [Fact]
    public async Task Nothing_is_downloaded_without_consent()
    {
        var vendor = Create().Vendor;
        await vendor.LoadAsync();
        Assert.Equal(0, _source.Downloads);

        vendor.UpdatesAutomatically = true;
        _source.Error = new HttpRequestException("offline");
        await vendor.LoadAsync();
        Assert.Contains("offline", vendor.Status, StringComparison.Ordinal);

        // A failed attempt is not repeated on every visit.
        await vendor.LoadAsync();
        Assert.Equal(1, _source.Downloads);
    }

    [Fact]
    public async Task Filters_can_be_combined()
    {
        _lan.AddHost("192.168.1.9");
        _lan.AddHost("192.168.1.10");
        _lan.Macs["192.168.1.10"] = "00-11-22-33-44-55";
        _lan.Ports[("192.168.1.9", 80)] = PortStatus.Open;
        _lan.Ports[("192.168.1.10", 443)] = PortStatus.Open;
        _lan.NetBios["192.168.1.10"] = new("PC", null);
        var scanner = Create();
        await scanner.Vendor.DownloadCommand.ExecuteAsync(null);
        scanner.UsesNetBios = scanner.Ports.IsEnabled = true;
        await scanner.StartCommand.ExecuteAsync(null);
        Assert.Equal(".9 .10", Visible());
        scanner.Filter = ScanFilter.OpenPorts;
        Assert.Equal(".9 .10", Visible());
        scanner.PortFilter = "22, 443";
        Assert.Equal(".10", Visible());
        scanner.Filter = ScanFilter.WithoutName;
        Assert.Equal(string.Empty, Visible());
        scanner.PortFilter = string.Empty;
        Assert.Equal(".9", Visible());
        scanner.Filter = ScanFilter.WithName;
        Assert.Equal(".10", Visible());
        scanner.Filter = ScanFilter.NoAnswer;
        Assert.Equal(12, scanner.Items.Count(scanner.Matches));
        scanner.Filter = ScanFilter.Reachable;
        scanner.VendorFilter = scanner.Vendors.Single(v => v.Value == "Example");
        Assert.Equal(".10", Visible());
        scanner.PortFilter = "x";
        Assert.NotEmpty(scanner.PortFilterError);
        Assert.Equal(".10", Visible());
        scanner.ClearCommand.Execute(null);
        Assert.Null(Assert.Single(scanner.Vendors).Value);

        string Visible() => string.Join(' ', scanner.Items.Where(scanner.Matches).OrderBy(i => i.SortKey).Select(i => i.Address[9..]));
    }

    [Fact]
    public async Task Ports_can_be_checked_once_for_a_selection()
    {
        _lan.AddHost("192.168.1.9");
        _lan.Ports[("192.168.1.9", 80)] = PortStatus.Open;
        var scanner = Create();
        await scanner.StartCommand.ExecuteAsync(null);
        Assert.Empty(_lan.PortTargets);
        var selection = scanner.Items.Where(i => i.Address == "192.168.1.9").ToList();
        scanner.Devices.Selected = selection[0];
        await scanner.RecheckPortsCommand.ExecuteAsync(selection);
        var item = scanner.Items.Single(i => i.Address == "192.168.1.9");
        Assert.Equal(("80", "HTTP", false), (item.OpenPortsText, item.ServicesText, _fixture.Stored.Saved.Options.ChecksPorts));
        Assert.Equal(selection[0].FirstSeenAt, item.FirstSeenAt);
        Assert.True(item.LastSeenAt > selection[0].LastSeenAt);
        scanner.Ports.Text = "x";
        Assert.False(scanner.RecheckPortsCommand.CanExecute(selection));
        Assert.True(scanner.StartCommand.CanExecute(null));
        scanner.Ports.IsEnabled = true;
        Assert.False(scanner.StartCommand.CanExecute(null));
    }

    [Fact]
    public async Task Asks_before_very_many_connections()
    {
        _ui.Confirms = false;
        var scanner = Create();
        scanner.Ports.IsEnabled = true;
        scanner.Ports.Text = "1-65535";
        await scanner.StartCommand.ExecuteAsync(null);
        Assert.Single(_ui.Confirmations);
        Assert.Empty(_lan.PingTargets);
    }

    [Fact]
    public async Task Columns_are_remembered()
    {
        var scanner = Create();
        scanner.Columns.Single(c => c.Name == nameof(ScanItem.Mac)).IsVisible = false;
        await scanner.SetColumnOrderAsync([.. scanner.Columns.Select(c => c.Name).Reverse()]);
        var restarted = Create();
        Assert.Equal(scanner.Columns.Select(c => (c.Name, c.IsVisible)), restarted.Columns.Select(c => (c.Name, c.IsVisible)));
        Assert.Equal((nameof(ScanItem.SortKey), false), (restarted.Columns[^1].Name, restarted.Columns.Single(c => c.Name == nameof(ScanItem.Mac)).IsVisible));
    }

    [Fact]
    public void Columns_of_other_versions_do_no_harm()
    {
        var columns = ScanColumn.Create([new("Future", true), new(nameof(ScanItem.Mac), true), new(nameof(ScanItem.Mac), false), new(nameof(ScanItem.SortKey), false)]);
        Assert.Equal([nameof(ScanItem.Mac), nameof(ScanItem.SortKey), nameof(ScanItem.StatusText)], columns.Take(3).Select(c => c.Name));
        Assert.True(columns[0].IsVisible && columns[1].IsVisible);
        Assert.All(columns, c => Assert.NotNull(typeof(ScanItem).GetProperty(c.Name)));
    }

    private ScannerViewModel Create() => _fixture.Create();
}

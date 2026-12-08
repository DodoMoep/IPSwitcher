using System.Text.Json;
using IPSwitcher.App.ViewModels;
using IPSwitcher.Core.Diagnostics;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Scanning;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

/// <summary>Scan profiles, history, notes and export together with the scanner, in a simulated network.</summary>
public sealed class ScanWorkflowTests : IDisposable
{
    private const string Mac = "00-11-22-33-44-55";

    private static readonly NetworkAdapterInfo _adapter = TestData.Adapter() with
    {
        Ipv4Addresses = [new("192.168.1.5", 29, AddressOrigin.Dhcp, AddressState.Active), new("10.0.0.5", 30, AddressOrigin.Manual, AddressState.Active)],
        Ipv4Gateways = ["192.168.1.1"],
    };

    private static readonly NetworkAdapterInfo _other = TestData.OtherAdapter("172.16.0.2", 30);

    private readonly ScannerFixture _fixture = new(_adapter, _other);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public async Task A_scan_profile_restores_the_whole_choice()
    {
        var scanner = _fixture.Create();
        scanner.Interface = scanner.Interfaces.Single(i => i.Value.Id == _adapter.Id);
        scanner.Source = scanner.Sources[1];
        scanner.RangeText = "10.0.0.6";
        scanner.UsesArp = false;
        scanner.Ports.IsEnabled = true;
        scanner.Ports.Text = "7, 9";
        scanner.PingTimeout = 777;
        _fixture.Ui.EditScanProfile = e => (e.Name, e.IsFavorite) = ("Lab", true);
        await scanner.Profiles.SaveAsCommand.ExecuteAsync(null);
        Assert.Equal("★ Lab", scanner.Profiles.Selected?.Text);

        scanner.Interface = scanner.Interfaces.Single(i => i.Value.Id == _other.Id);
        Assert.Equal("Lab", scanner.Profiles.Selected?.Value?.Name);
        scanner.UsesArp = true;
        Assert.Null(scanner.Profiles.Selected?.Value);
        scanner.PingTimeout = 1000;
        scanner.RangeText = "172.16.0.1";
        scanner.Ports.Text = "80";

        scanner.Profiles.LoadCommand.Execute(scanner.Profiles.Items.Single());
        Assert.Equal((_adapter.Id, "10.0.0.5/30", "10.0.0.6", false, "7, 9", 777), (scanner.Interface!.Value.Id, scanner.Source?.Text, scanner.RangeText, scanner.UsesArp, scanner.Ports.Text, scanner.PingTimeout));
        Assert.Contains(scanner.PingTimeouts, o => o.Value == 777);
        Assert.Equal("Lab", scanner.Profiles.Selected?.Value?.Name);
        Assert.Empty(_fixture.Lan.PingTargets);
    }

    [Fact]
    public async Task A_profile_for_any_network_uses_the_subnet_of_the_interface()
    {
        var scanner = _fixture.Create();
        _fixture.Ui.EditScanProfile = e => (e.Name, e.Ranges, e.KeepsInterface) = ("Any", string.Empty, false);
        await scanner.Profiles.SaveAsCommand.ExecuteAsync(null);
        Assert.Equal("Any", scanner.Profiles.Selected?.Value?.Name);
        scanner.Interface = scanner.Interfaces.Single(i => i.Value.Id == _other.Id);
        scanner.RangeText = "1.2.3.4";
        scanner.Profiles.LoadCommand.Execute(scanner.Profiles.Items.Single());
        Assert.Equal((_other.Id, "172.16.0.0/30"), (scanner.Interface!.Value.Id, scanner.RangeText));
    }

    [Fact]
    public async Task Existing_profiles_can_be_edited_duplicated_and_deleted()
    {
        var scanner = _fixture.Create();
        _fixture.Ui.EditScanProfile = e => e.Name = "A";
        await scanner.Profiles.SaveAsCommand.ExecuteAsync(null);
        scanner.UsesMdns = true;
        _fixture.Ui.EditScanProfile = e => e.Description = "x";
        await scanner.Profiles.EditCommand.ExecuteAsync(scanner.Profiles.Items[0]);
        Assert.Equal(("x", false), (scanner.Profiles.Items[0].Description, scanner.Profiles.Items[0].Profile.Configuration.Options.UsesMdns));
        _fixture.Ui.EditScanProfile = e => e.TakesCurrent = true;
        await scanner.Profiles.EditCommand.ExecuteAsync(scanner.Profiles.Items[0]);
        Assert.True(scanner.Profiles.Items[0].Profile.Configuration.Options.UsesMdns);

        await scanner.Profiles.DuplicateCommand.ExecuteAsync(scanner.Profiles.Items[0]);
        await scanner.Profiles.ToggleFavoriteCommand.ExecuteAsync(scanner.Profiles.Items[1]);
        Assert.Equal(["A (2)", "A"], scanner.Profiles.Items.Select(i => i.Name));
        await scanner.Profiles.DeleteCommand.ExecuteAsync(scanner.Profiles.Items[0]);
        Assert.Equal("A", Assert.Single(scanner.Profiles.Items).Name);

        scanner.RangeText = "x";
        await scanner.Profiles.SaveAsCommand.ExecuteAsync(null);
        Assert.Single(_fixture.Ui.Errors);
    }

    [Fact]
    public async Task A_missing_interface_is_pointed_out_and_nothing_is_repeated_through_another()
    {
        var scanner = _fixture.Create();
        var missing = new InterfaceIdentity(Guid.NewGuid(), null, "USB", "x");
        await scanner.RepeatAsync(scanner.GetConfiguration() with { Interface = missing, Ranges = "192.168.1.1" });
        Assert.Contains("USB", scanner.Status, StringComparison.Ordinal);
        Assert.Empty(_fixture.Lan.PingTargets);
    }

    [Fact]
    public async Task Scans_are_saved_and_can_be_shown_repeated_and_compared()
    {
        _fixture.Lan.AddHost("192.168.1.1");
        _fixture.Lan.AddHost("192.168.1.2");
        _fixture.Lan.Macs["192.168.1.2"] = Mac;
        var scanner = _fixture.Create();
        _fixture.Ui.EditScanProfile = e => e.Name = "Office";
        await scanner.Profiles.SaveAsCommand.ExecuteAsync(null);
        await scanner.StartCommand.ExecuteAsync(null);
        Assert.All(scanner.Items.Where(i => i.WasFound), i => Assert.True(i.IsNew));
        Assert.NotNull(_fixture.ScanProfiles.Profiles[0].LastUsedAt);

        // The device moves, another one appears and the router is gone.
        _fixture.Lan.Pings.Clear();
        _fixture.Lan.Macs.Clear();
        _fixture.Lan.Macs["192.168.1.3"] = Mac;
        _fixture.Lan.AddHost("192.168.1.4");
        await scanner.StartCommand.ExecuteAsync(null);
        scanner.Filter = ScanFilter.New;
        Assert.Equal("192.168.1.4", Assert.Single(scanner.Items, scanner.Matches).Address);

        var history = scanner.History;
        await history.LoadCommand.ExecuteAsync(null);
        Assert.Equal(2, history.Items.Count);
        Assert.All(history.Items, i => Assert.Equal(("Office", "192.168.1.0/29", 2), (i.ProfileName, i.Ranges, i.FoundCount)));
        Assert.False(history.CompareCommand.CanExecute(history.Items.Take(1).ToList()));
        await history.CompareCommand.ExecuteAsync(history.Items.ToList());
        Assert.Equal(
            [(DeviceChangeKind.New, "192.168.1.4"), (DeviceChangeKind.Missing, "192.168.1.1"), (DeviceChangeKind.Changed, "192.168.1.3")],
            _fixture.Ui.Comparison!.Items.Select(i => (i.Kind, i.Address)));
        Assert.Empty(_fixture.Ui.Comparison.Notes);

        var finished = 0;
        history.Finished += (_, _) => finished++;
        await history.ShowCommand.ExecuteAsync(history.Items.Skip(1).ToList());
        scanner.Filter = ScanFilter.Found;
        Assert.Equal(["192.168.1.1", "192.168.1.2"], scanner.Items.Where(scanner.Matches).Select(i => i.Address).Order());
        Assert.All(scanner.Items, i => Assert.True(i.IsNew));
        Assert.Equal(1, finished);

        _fixture.Lan.PingTargets.Clear();
        await history.RepeatCommand.ExecuteAsync(history.Items.Take(1).ToList());
        Assert.NotEmpty(_fixture.Lan.PingTargets);
        await history.LoadCommand.ExecuteAsync(null);
        Assert.Equal(3, history.Items.Count);
        history.Search = "nothing";
        Assert.Empty(history.Items);
        Assert.NotEmpty(history.EmptyText);
        history.Search = "office";
        await history.DeleteCommand.ExecuteAsync(history.Items.ToList());
        Assert.Empty(history.Items);
    }

    /// <summary>The network of an earlier scan may be somebody else's by now.</summary>
    [Fact]
    public async Task Rechecking_an_earlier_scan_asks_if_the_network_is_not_connected()
    {
        var scanner = _fixture.Create();
        await scanner.ShowAsync(ScanHistoryTests.Record(DateTimeOffset.UtcNow.AddDays(-1), ScanHistoryTests.Found("10.9.9.9")));
        _fixture.Ui.Confirms = false;
        await scanner.RecheckCommand.ExecuteAsync(scanner.Items.ToList());
        Assert.Single(_fixture.Ui.Confirmations);
        Assert.Empty(_fixture.Lan.PingTargets);
    }

    [Fact]
    public async Task Rechecks_are_no_entries_of_their_own()
    {
        _fixture.Lan.AddHost("192.168.1.1");
        var scanner = _fixture.Create();
        await scanner.StartCommand.ExecuteAsync(null);
        await scanner.RecheckCommand.ExecuteAsync(scanner.Items.Take(1).ToList());
        Assert.Single(await _fixture.History.LoadAsync());
    }

    [Fact]
    public async Task Notes_appear_at_once_and_after_a_restart()
    {
        _fixture.Lan.Macs["192.168.1.2"] = Mac;
        var scanner = _fixture.Create();
        await scanner.StartCommand.ExecuteAsync(null);
        scanner.Devices.Selected = scanner.Items.Single(i => i.Address == "192.168.1.2");
        _fixture.Ui.EditDevice = d => (d.Name, d.Description) = ("Printer", "2nd floor");
        await scanner.Devices.ShowDetailsCommand.ExecuteAsync(null);
        Assert.Equal("Printer", scanner.Items.Single(i => i.Address == "192.168.1.2").CustomName);
        scanner.Search = "2nd";
        Assert.Single(scanner.Items, scanner.Matches);

        _fixture.Lan.Macs.Clear();
        _fixture.Lan.Macs["192.168.1.6"] = Mac;
        var restarted = _fixture.Create();
        await restarted.StartCommand.ExecuteAsync(null);
        Assert.Equal("Printer", restarted.Items.Single(i => i.Address == "192.168.1.6").CustomName);
    }

    [Fact]
    public async Task Many_results_are_shown_with_a_single_update()
    {
        var scanner = _fixture.Create();
        var results = Enumerable.Range(0, 500).Select(i => ScanHistoryTests.Found($"10.0.{i >> 8}.{i & 255}") with { MacAddress = $"00-11-22-00-{i >> 8:X2}-{i & 255:X2}" }).ToArray();
        var updates = 0;
        scanner.Items.CollectionChanged += (_, _) => updates++;
        await scanner.ShowAsync(ScanHistoryTests.Record(DateTimeOffset.UtcNow, results));
        Assert.InRange(updates, 1, 2);
        scanner.Devices.Selected = scanner.Items[7];
        _fixture.VendorSource.Lists.Add(new(new Dictionary<string, string> { ["001122"] = "Example" }, null));
        updates = 0;
        await scanner.Vendor.DownloadCommand.ExecuteAsync(null);
        Assert.Equal((1, 500, "Example", "10.0.0.7"), (updates, scanner.Items.Count, scanner.Items.Find("10.0.1.3")?.Vendor, scanner.Devices.Selected?.Address));
        Assert.All(scanner.Items, i => Assert.Same(i, scanner.Items.Find(i.Address)));
    }

    [Fact]
    public async Task Exports_what_was_chosen()
    {
        using var directory = new TemporaryDirectory();
        _fixture.Lan.AddHost("192.168.1.2");
        _fixture.Lan.AddHost("192.168.1.3");
        _fixture.Lan.NetBios["192.168.1.2"] = new("=EVIL()", null);
        _fixture.Lan.Ports[("192.168.1.2", 80)] = PortStatus.Open;
        var scanner = _fixture.Create();
        scanner.UsesNetBios = scanner.Ports.IsEnabled = true;
        Assert.False(scanner.ExportCommand.CanExecute(null));
        await scanner.StartCommand.ExecuteAsync(null);

        _fixture.Ui.File = directory.File("scan");
        _fixture.Ui.EditExport = e => e.Format = ScanExportFormat.Csv;
        await scanner.ExportCommand.ExecuteAsync(null);
        var lines = await File.ReadAllLinesAsync(_fixture.Ui.File, Cancel);
        Assert.Equal(3, lines.Length);
        Assert.Equal(scanner.Columns.Count(c => c.IsVisible), lines[0].Split("\"" + System.Globalization.CultureInfo.CurrentCulture.TextInfo.ListSeparator + "\"").Length);
        Assert.Contains("\"'=EVIL()\"", lines[1], StringComparison.Ordinal);

        _fixture.Ui.EditExport = e => (e.Format, e.Scope) = (ScanExportFormat.Json, ScanExportScope.All);
        await scanner.ExportCommand.ExecuteAsync(null);
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(_fixture.Ui.File, Cancel));
        Assert.Equal(6, json.RootElement.GetProperty("devices").GetArrayLength());
        Assert.Equal(29, json.RootElement.GetProperty("devices")[0].GetProperty("prefixLength").GetInt32());

        _fixture.Ui.EditExport = e =>
        {
            Assert.Equal(ScanExportScope.Selected, e.Scope);
            e.Format = ScanExportFormat.Html;
        };
        await scanner.ExportCommand.ExecuteAsync(scanner.Items.Take(2).ToList());
        Assert.Equal(3, (await File.ReadAllTextAsync(_fixture.Ui.File, Cancel)).Split("<tr>").Length - 1);
        Assert.Equal(3, _fixture.Ui.Notifications.Count);

        _fixture.Ui.EditExport = _ => { };
        _fixture.Ui.File = directory.Path;
        await scanner.ExportCommand.ExecuteAsync(null);
        Assert.Single(_fixture.Ui.Errors);
    }

    [Fact]
    public async Task The_scanner_opens_for_an_interface_or_a_network_profile_without_starting()
    {
        var scanner = _fixture.Create();
        var actions = new ScannerActions(scanner, _fixture.ScanProfiles, _fixture.Ui);
        scanner.RangeText = "1.2.3.4";
        await actions.OpenAsync(_other);
        Assert.Equal((_other.Id, "172.16.0.0/30"), (scanner.Interface!.Value.Id, scanner.RangeText));

        var profile = new NetworkProfile
        {
            Name = "Customer",
            PreferredInterface = _adapter.Identity,
            Ipv4 = new() { Mode = Ipv4Mode.Static, Addresses = [new("10.20.30.40", 24)] },
        };
        await actions.OpenAsync(profile);
        Assert.Equal((_adapter.Id, "10.20.30.0/24"), (scanner.Interface!.Value.Id, scanner.RangeText));

        // Without a linked scan there is nothing to offer.
        await actions.OfferAsync(profile, _other);
        Assert.Empty(_fixture.Ui.Confirmations);

        var scan = new ScanProfile { Name = "Cameras", Configuration = new() { Options = new() { ChecksPorts = true, Ports = "554" } } };
        await _fixture.ScanProfiles.SaveAsync(scan);
        await actions.OfferAsync(profile with { ScanProfileId = scan.Id }, _other);
        Assert.Equal((_other.Id, "172.16.0.0/30", "554", "Cameras"), (scanner.Interface!.Value.Id, scanner.RangeText, scanner.Ports.Text, scanner.Profiles.Selected?.Value?.Name));
        Assert.Equal((1, 3), (_fixture.Ui.Confirmations.Count, _fixture.Ui.ScannerVisits));
        Assert.Empty(_fixture.Lan.PingTargets);
        await actions.OfferAsync(profile with { ScanProfileId = Guid.NewGuid() }, _other);
        Assert.Single(_fixture.Ui.Confirmations);
    }

    [Fact]
    public void The_profile_editor_links_a_scan()
    {
        var scan = new ScanProfile { Name = "Cameras" };
        var editor = ProfileEditorViewModel.ForProfile(TestData.Profile() with { ScanProfileId = scan.Id }, isNew: false, [], null, [scan]);
        Assert.Equal((scan.Id, scan.Id), (editor.ScanProfile.Value, editor.ToProfile().ScanProfileId));
        editor.ScanProfile = editor.ScanProfiles[0];
        Assert.Null(editor.ToProfile().ScanProfileId);
    }

    [Fact]
    public async Task A_new_network_profile_can_come_from_a_scanned_remote_range()
    {
        _fixture.Lan.AddHost("10.50.0.2");
        var scanner = _fixture.Create();
        scanner.RangeText = "10.50.0.0/29";
        await scanner.StartCommand.ExecuteAsync(null);
        scanner.Devices.Selected = scanner.Items.Single(i => i.Address == "10.50.0.2");
        NetworkProfile? edited = null;
        _fixture.Ui.EditProfile = e => edited = e.ToProfile();
        await scanner.Devices.CreateProfileCommand.ExecuteAsync(null);
        Assert.Equal(new AddressEntry("10.50.0.6", 29), Assert.Single(edited!.Ipv4.Addresses));
        Assert.Equal((null, null), (edited.Ipv4.Gateway, edited.PreferredInterface));
    }

    [Fact]
    public async Task A_complete_backup_contains_the_scanner()
    {
        using var directory = new TemporaryDirectory();
        var scanner = _fixture.Create();
        _fixture.Ui.EditScanProfile = e => e.Name = "Office";
        await scanner.Profiles.SaveAsCommand.ExecuteAsync(null);
        await _fixture.PortProfiles.SaveAsync(new PortProfile { Name = "Own", Ports = "1" });
        await _fixture.Notes.SetAsync(Mac, "Printer", string.Empty);
        scanner.UsesMdns = true;
        scanner.Columns.Single(c => c.Name == nameof(ScanItem.Vendor)).IsVisible = false;
        var transfer = _fixture.CreateTransfer(directory.Path);
        _fixture.Ui.File = directory.File("backup.json");
        await transfer.BackUpAllAsync();

        await _fixture.ScanProfiles.DeleteAsync(_fixture.ScanProfiles.Profiles[0].Id);
        await _fixture.PortProfiles.DeleteAsync(_fixture.PortProfiles.Own[0].Id);
        await _fixture.Notes.SetAsync(Mac, string.Empty, string.Empty);
        scanner.UsesMdns = false;
        scanner.Columns.Single(c => c.Name == nameof(ScanItem.Vendor)).IsVisible = true;
        await transfer.RestoreAllAsync();
        Assert.Equal(("Office", "Own", "Printer"), (_fixture.ScanProfiles.Profiles.Single().Name, _fixture.PortProfiles.Own.Single().Name, _fixture.Notes.Notes.Single().Name));
        Assert.True(scanner.UsesMdns);
        Assert.False(scanner.Columns.Single(c => c.Name == nameof(ScanItem.Vendor)).IsVisible);
    }

    /// <summary>Such a file was written before there was a scanner.</summary>
    [Fact]
    public async Task An_old_backup_leaves_the_scanner_alone()
    {
        using var directory = new TemporaryDirectory();
        await _fixture.Notes.SetAsync(Mac, "Printer", string.Empty);
        _fixture.Ui.File = directory.File("backup.json");
        await File.WriteAllTextAsync(_fixture.Ui.File, """{"schemaVersion":1,"data":{"kind":"IPSwitcher.Export","exportedAt":"2026-11-01T00:00:00+00:00","profiles":[],"categories":[],"settings":{}}}""", Cancel);
        await _fixture.CreateTransfer(directory.Path).RestoreAllAsync();
        Assert.Single(_fixture.Notes.Notes);
        Assert.Empty(_fixture.Ui.Errors);
    }

    [Fact]
    public async Task Settings_take_effect()
    {
        var scanner = _fixture.Create();
        Assert.Equal(_adapter.Id, scanner.Interface?.Value.Id);
        var settings = new ScannerSettingsViewModel(_fixture.Settings, scanner, _fixture.Monitor, _fixture.Ui) { DefaultInterface = _other.Id, SavesScans = false, MaxScans = 20, MaxScanAgeDays = 0, ExportFormat = ScanExportFormat.Html };
        Assert.Equal((_other.Id, 20, 0), (settings.DefaultInterface, _fixture.Stored.Saved.MaxScans, _fixture.Stored.Saved.MaxScanAgeDays));
        settings.DefaultInterface = Guid.NewGuid();
        Assert.Equal(_other.Id, settings.DefaultInterface);
        var restarted = _fixture.Create();
        Assert.Equal(_other.Id, restarted.Interface?.Value.Id);
        await restarted.StartCommand.ExecuteAsync(null);
        Assert.Empty(await _fixture.History.LoadAsync());

        // Choices in the scanner are stored at once, but not while they are incomplete.
        restarted.Ports.Text = "80-";
        restarted.UsesNetBios = true;
        Assert.False(_fixture.Stored.Saved.Options.UsesNetBios);
        restarted.Ports.Text = "80-90";
        Assert.Equal((true, "80-90"), (_fixture.Stored.Saved.Options.UsesNetBios, _fixture.Stored.Saved.Options.Ports));
    }
}

using System.ComponentModel;
using System.Net;
using IPSwitcher.App.Services;
using IPSwitcher.App.ViewModels;
using IPSwitcher.App.ViewModels.Tools;
using IPSwitcher.Core.Diagnostics;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Scanning;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

public sealed class DeviceActionsTests : IDisposable
{
    private const string Host = "192.168.1.2";

    private readonly ScannerFixture _fixture = new(TestData.OtherAdapter("192.168.1.5", 29, "192.168.1.1") with { DnsServers = ["192.168.1.3"] });

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public void Nothing_is_possible_without_a_device()
    {
        var devices = _fixture.Create().Devices;
        Assert.False(devices.OpenCommand.CanExecute(RemoteService.Http));
        Assert.False(devices.UseToolCommand.CanExecute(DeviceTool.Ping));
        Assert.False(devices.CopyCommand.CanExecute(DeviceField.Address));
        Assert.False(devices.ShowDetailsCommand.CanExecute(null));
        Assert.False(devices.CreateProfileCommand.CanExecute(null));
    }

    [Fact]
    public async Task Opens_programs_with_the_address_only()
    {
        var devices = await ScanAsync();
        _fixture.Ui.Text = " admin ";
        await devices.OpenCommand.ExecuteAsync(RemoteService.Ssh);
        await devices.OpenCommand.ExecuteAsync(RemoteService.Rdp);
        _fixture.Ui.Text = "9443";
        await devices.OpenOtherPortCommand.ExecuteAsync(RemoteService.Https);
        Assert.Equal([(RemoteService.Ssh, Host, null, "admin"), (RemoteService.Rdp, Host, null, string.Empty), (RemoteService.Https, Host, 9443, string.Empty)], _fixture.Launcher.Opened);
        Assert.Equal("8443", _fixture.Ui.LastInitialText);

        _fixture.Ui.Text = null;
        await devices.OpenCommand.ExecuteAsync(RemoteService.Ssh);
        await devices.OpenOtherPortCommand.ExecuteAsync(RemoteService.Http);
        Assert.Equal((3, "8080"), (_fixture.Launcher.Opened.Count, _fixture.Ui.LastInitialText));
    }

    [Fact]
    public async Task Tells_when_a_program_cannot_be_started()
    {
        var devices = await ScanAsync();
        _fixture.Launcher.Error = new Win32Exception(2);
        await devices.OpenCommand.ExecuteAsync(RemoteService.Rdp);
        Assert.Contains(new Win32Exception(2).Message, Assert.Single(_fixture.Ui.Errors), StringComparison.Ordinal);
        _fixture.Launcher.Error = new FileNotFoundException();
        _fixture.Ui.Text = string.Empty;
        await devices.OpenCommand.ExecuteAsync(RemoteService.Ssh);
        Assert.Equal(2, _fixture.Ui.Errors.Count);
    }

    [Theory]
    [InlineData(RemoteService.Http, null, "http://192.168.1.2/", "")]
    [InlineData(RemoteService.Https, 8443, "https://192.168.1.2:8443/", "")]
    [InlineData(RemoteService.Rdp, null, "mstsc.exe", "/v:192.168.1.2")]
    [InlineData(RemoteService.Smb, null, @"\\192.168.1.2", "")]
    public void Starts_fixed_programs_with_fixed_arguments(RemoteService service, int? port, string file, string arguments)
    {
        var info = DeviceLauncher.CreateStartInfo(service, IPAddress.Parse(Host), port, string.Empty);
        Assert.Equal((file, arguments), (info.UseShellExecute ? info.FileName : Path.GetFileName(info.FileName), info.Arguments));
        Assert.True(info.UseShellExecute || Path.IsPathFullyQualified(info.FileName));
    }

    [Theory]
    [InlineData("admin", true)]
    [InlineData("", true)]
    [InlineData(@"CORP\j.doe-1", true)]
    [InlineData("j_doe@corp.example", true)]
    [InlineData("-oProxyCommand=calc", false)]
    [InlineData("a b", false)]
    [InlineData("a&calc", false)]
    [InlineData("a|calc", false)]
    [InlineData("%PATH%", false)]
    [InlineData("a\"", false)]
    [InlineData("a^", false)]
    [InlineData("a\n", false)]
    public void User_names_cannot_smuggle_in_commands(string user, bool isValid)
    {
        Assert.Equal(isValid, DeviceLauncher.IsValidUser(user));
        if (!isValid)
        {
            Assert.Throws<ArgumentException>(() => DeviceLauncher.CreateStartInfo(RemoteService.Ssh, IPAddress.Parse(Host), null, user));
        }
    }

    [Fact]
    public void Ssh_passes_on_the_user()
    {
        Assert.SkipUnless(File.Exists(Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe")), "Needs the OpenSSH client.");
        Assert.EndsWith("ssh.exe -l admin 192.168.1.2", DeviceLauncher.CreateStartInfo(RemoteService.Ssh, IPAddress.Parse(Host), null, "admin").Arguments, StringComparison.Ordinal);
        Assert.EndsWith("ssh.exe 192.168.1.2", DeviceLauncher.CreateStartInfo(RemoteService.Ssh, IPAddress.Parse(Host), null, string.Empty).Arguments, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hands_the_device_over_to_the_tools()
    {
        var devices = await ScanAsync();
        var tools = _fixture.Tools;
        devices.UseToolCommand.Execute(DeviceTool.Port);
        Assert.Equal((ToolTab.Port, Host, "22"), ((ToolTab)tools.SelectedTab, tools.Port.Host, tools.Port.Port));
        devices.UseToolCommand.Execute(DeviceTool.Subnet);
        Assert.Equal((ToolTab.Subnet, Host, "29"), ((ToolTab)tools.SelectedTab, tools.Subnet.Address, tools.Subnet.Prefix));
        devices.UseToolCommand.Execute(DeviceTool.Dns);
        Assert.Equal((ToolTab.Dns, Host, "192.168.1.3"), ((ToolTab)tools.SelectedTab, tools.Dns.Name, tools.Dns.Server));
        Assert.Equal(3, _fixture.Ui.ToolVisits);
    }

    [Fact]
    public async Task A_running_ping_is_replaced()
    {
        var devices = await ScanAsync();
        var ping = _fixture.Tools.Ping;
        devices.UseToolCommand.Execute(DeviceTool.ContinuousPing);
        Assert.Equal((Host, "192.168.1.5", true, true), (ping.Host, ping.Source?.Value, ping.IsContinuous, ping.StartCommand.IsRunning));
        var first = ping.StartCommand.ExecutionTask!;
        devices.UseToolCommand.Execute(DeviceTool.Ping);
        await first;
        while (ping.IsContinuous || !ping.StartCommand.IsRunning)
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        ping.StartCommand.Cancel();
        await ping.StartCommand.ExecutionTask!;
    }

    [Fact]
    public async Task Copies_single_fields_and_everything()
    {
        var devices = await ScanAsync();
        Assert.False(devices.CopyCommand.CanExecute(DeviceField.FullName));
        devices.CopyCommand.Execute(DeviceField.OpenPorts);
        Assert.Equal("22, 8443", _fixture.Ui.Copied);
        devices.CopyCommand.Execute(DeviceField.All);
        Assert.Contains("NAS", _fixture.Ui.Copied, StringComparison.Ordinal);
        Assert.Contains("22 (SSH), 8443 (HTTPS)", _fixture.Ui.Copied, StringComparison.Ordinal);
        Assert.All(devices.Selected!.Details, d => Assert.NotEmpty(d.Value));
    }

    /// <summary>The address of somebody else's device must never end up in a profile.</summary>
    [Fact]
    public async Task A_new_profile_gets_the_network_but_not_the_address_of_the_device()
    {
        _fixture.Lan.AddHost("192.168.1.6");
        var devices = await ScanAsync();
        NetworkProfile? edited = null;
        _fixture.Ui.EditProfile = e => edited = e.ToProfile();
        await devices.CreateProfileCommand.ExecuteAsync(null);

        // Of the hosts .1 to .6, one is the gateway, two answer, one is the DNS server and one is this computer.
        Assert.Equal(new AddressEntry("192.168.1.4", 29), Assert.Single(edited!.Ipv4.Addresses));
        Assert.Equal(("192.168.1.1", "192.168.1.3"), (edited.Ipv4.Gateway, Assert.Single(edited.Dns.Servers)));
        Assert.Contains("192.168.1.4", _fixture.Ui.Confirmations.Last(), StringComparison.Ordinal);
        Assert.Single(_fixture.Profiles.Profiles);

        _fixture.Ui.Confirms = false;
        await devices.CreateProfileCommand.ExecuteAsync(null);
        Assert.Single(_fixture.Profiles.Profiles);
    }

    private async Task<DeviceActions> ScanAsync()
    {
        _fixture.Lan.AddHost(Host);
        _fixture.Lan.Ports[(Host, 22)] = PortStatus.Open;
        _fixture.Lan.Ports[(Host, 8443)] = PortStatus.Open;
        _fixture.Lan.NetBios[Host] = new("NAS", "OFFICE");
        var scanner = _fixture.Create();
        scanner.UsesNetBios = true;
        scanner.Ports.IsEnabled = true;
        scanner.Ports.Text = "22, 80, 8443";
        await scanner.StartCommand.ExecuteAsync(null);
        scanner.Devices.Selected = scanner.Items.Single(i => i.Address == Host);
        return scanner.Devices;
    }
}

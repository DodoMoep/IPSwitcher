using System.IO.Pipes;
using System.Text;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Ipc;
using IPSwitcher.Core.Models;
using IPSwitcher.ElevatedHelper;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

/// <summary>Runs the helper's session logic over a real pipe, but against a simulated network.</summary>
public sealed class HelperTests : IAsyncLifetime
{
    private readonly FakeNetwork _network = new();
    private readonly NamedPipeServerStream _server;
    private readonly NamedPipeClientStream _client;

    public HelperTests()
    {
        var name = $"IPSwitcher.Tests-{Guid.NewGuid():N}";
        _server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        _client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await Task.WhenAll(_server.WaitForConnectionAsync(Cancel), _client.ConnectAsync(Cancel));

    public async ValueTask DisposeAsync()
    {
        await _client.DisposeAsync();
        await _server.DisposeAsync();
    }

    [Fact]
    public async Task Applies_after_the_backup_is_acknowledged()
    {
        var (channel, session) = Start();
        await channel.SendAsync<AppMessage>(Apply(TestData.StaticTarget()), Cancel);

        var backup = Assert.IsType<BackupCreated>(await channel.ReceiveAsync<HelperMessage>(Cancel));
        Assert.Equivalent(TestData.DhcpSnapshot(), backup.Snapshot, strict: true);
        Assert.Empty(_network.Executed);

        await channel.SendAsync<AppMessage>(new BackupAcknowledgement { Saved = true }, Cancel);
        Assert.True((await ReceiveResultAsync(channel)).IsSuccess);
        await session;
        Assert.NotEmpty(_network.Executed);
    }

    [Fact]
    public async Task Changes_nothing_if_the_backup_was_not_saved()
    {
        var (channel, _) = Start();
        await channel.SendAsync<AppMessage>(Apply(TestData.StaticTarget()), Cancel);
        Assert.IsType<BackupCreated>(await channel.ReceiveAsync<HelperMessage>(Cancel));
        await channel.SendAsync<AppMessage>(new BackupAcknowledgement { Saved = false }, Cancel);

        Assert.Equal(OperationErrorCode.BackupFailed, (await ReceiveResultAsync(channel)).Error);
        Assert.Empty(_network.Executed);
    }

    [Fact]
    public async Task Changes_nothing_if_the_app_disappears_before_the_acknowledgement()
    {
        var (channel, session) = Start();
        await channel.SendAsync<AppMessage>(Apply(TestData.StaticTarget()), Cancel);
        Assert.IsType<BackupCreated>(await channel.ReceiveAsync<HelperMessage>(Cancel));
        await _server.DisposeAsync();

        await Assert.ThrowsAnyAsync<IOException>(() => session);
        Assert.Empty(_network.Executed);
    }

    [Fact]
    public async Task Completes_the_change_even_if_the_app_disappears_afterwards()
    {
        var (channel, session) = Start();
        await channel.SendAsync<AppMessage>(Apply(TestData.StaticTarget()), Cancel);
        Assert.IsType<BackupCreated>(await channel.ReceiveAsync<HelperMessage>(Cancel));
        await channel.SendAsync<AppMessage>(new BackupAcknowledgement { Saved = true }, Cancel);
        _server.WaitForPipeDrain();
        await _server.DisposeAsync();

        // Reporting may fail, but the configuration must be complete.
        await Record.ExceptionAsync(() => session);
        Assert.Empty(ConfigurationPlanner.Plan(_network.Adapter.Configuration!, TestData.StaticTarget()));
    }

    [Theory]
    [InlineData("""{"type":"runCommand","command":"calc.exe"}""")]
    [InlineData("""{"type":"renewDhcpLease","interfaceGuid":"11111111-1111-1111-1111-111111111111","command":"calc.exe"}""")]
    [InlineData("""{"type":"setAdapterState","interfaceGuid":"11111111-1111-1111-1111-111111111111"}""")]
    [InlineData("""{"type":"applyConfiguration","interfaceGuid":"11111111-1111-1111-1111-111111111111","target":{"addresses":null}}""")]
    [InlineData("""{"type":"renewDhcpLease","interfaceGuid":"Ethernet"}""")]
    [InlineData("""{"interfaceGuid":"11111111-1111-1111-1111-111111111111"}""")]
    [InlineData("""{"type":"backupAcknowledgement","saved":true}""")]
    [InlineData("not json")]
    public async Task Rejects_unknown_and_malformed_messages(string json)
    {
        var (channel, _) = Start();
        var payload = Encoding.UTF8.GetBytes(json);
        await _server.WriteAsync((byte[])[.. BitConverter.GetBytes(payload.Length), .. payload], Cancel);

        var result = await ReceiveResultAsync(channel);
        Assert.Equal((OperationStatus.FailedNothingChanged, OperationErrorCode.InvalidRequest), (result.Status, result.Error));
        Assert.Empty(_network.Executed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public async Task Rejects_invalid_lengths(int length)
    {
        var (channel, _) = Start();
        await _server.WriteAsync(BitConverter.GetBytes(length), Cancel);
        Assert.Equal(OperationErrorCode.InvalidRequest, (await ReceiveResultAsync(channel)).Error);
    }

    public static TheoryData<InterfaceTarget> InvalidTargets() =>
    [
        new InterfaceTarget { Ipv4Mode = Ipv4Mode.Static, Addresses = [new("1.2.3.4; calc", 24)] },
        new InterfaceTarget { Ipv4Mode = Ipv4Mode.Static, Addresses = [new("192.168.1.10", 99)] },
        new InterfaceTarget { Ipv4Mode = Ipv4Mode.Static, Addresses = [new("127.0.0.1", 8)] },
        new InterfaceTarget { Ipv4Mode = Ipv4Mode.Static, Addresses = [.. Enumerable.Range(1, 65).Select(i => new AddressEntry($"10.0.0.{i}", 24))] },
        new InterfaceTarget { Gateways = [new("gateway")] },
        new InterfaceTarget { Gateways = [new("192.168.1.1", 70000)] },
        new InterfaceTarget { InterfaceMetric = new(MetricMode.Manual) },
        new InterfaceTarget { DnsIpv4Servers = ["2001:db8::1"] },
        new InterfaceTarget { DnsIpv6Servers = ["1.1.1.1"] },
        new InterfaceTarget { DnsIpv4Servers = ["1.1.1.1,evil"] },
        new InterfaceTarget { DnsSuffix = "a b" },
        new InterfaceTarget { Ipv6Mode = Ipv6Mode.Static, Ipv6Addresses = [new("192.168.1.10", 24)] },
        new InterfaceTarget { Ipv6Mode = Ipv6Mode.Static, Ipv6Gateways = [new("gateway")] },
        new InterfaceTarget { AddedAddresses = [new("calc.exe", 24)] },
        new InterfaceTarget { RemovedAddresses = [new("2001:db8::zz", 64)] },
        new InterfaceTarget { Ipv4Mode = Ipv4Mode.Dhcp, AddedAddresses = [new("192.168.1.10", 24)] },
        new InterfaceTarget { StaticRoutes = [new("0.0.0.0/0", "192.168.1.1", 1)] },
        new InterfaceTarget { StaticRoutes = [new("10.0.0.1/8", "192.168.1.1", 1)] },
        new InterfaceTarget { Routes = [new("10.0.0.0/8", "calc.exe", 1)] },
        new InterfaceTarget { Routes = [new("10.0.0.0/8", "fe80::1", 1)] },
        new InterfaceTarget { RemovedRoutes = [new("0.0.0.0/0", "192.168.1.1", 1)] },
    ];

    [Theory]
    [MemberData(nameof(InvalidTargets), DisableDiscoveryEnumeration = true)]
    public void Rejects_invalid_targets(InterfaceTarget target) => Assert.NotNull(HelperRequestValidator.GetError(Apply(target)));

    [Fact]
    public void Accepts_every_state_that_a_snapshot_can_contain()
    {
        var odd = TestData.StaticSnapshot() with
        {
            Ipv4 = new Ipv4State
            {
                DhcpEnabled = false,
                Gateways = [new("0.0.0.0", 0), new("10.0.0.1", 9999)],
                AutomaticMetric = false,
                InterfaceMetric = 70000,
            },
        };
        Assert.Null(HelperRequestValidator.GetError(Apply(InterfaceTarget.FromSnapshot(odd))));
        Assert.Null(HelperRequestValidator.GetError(Apply(InterfaceTarget.FromSnapshot(TestData.StaticSnapshot()))));
        Assert.Null(HelperRequestValidator.GetError(Apply(InterfaceTarget.FromSnapshot(TestData.DhcpSnapshot()))));
    }

    [Theory]
    [InlineData("Customer port 1", true)]
    [InlineData("", false)]
    [InlineData(" Ethernet", false)]
    [InlineData("a/b", false)]
    [InlineData("a\"b", false)]
    [InlineData("a\nb", false)]
    public void Checks_adapter_names(string name, bool valid) =>
        Assert.Equal(valid, HelperRequestValidator.GetError(new RenameAdapterRequest { InterfaceGuid = TestData.AdapterId, NewName = name }) is null);

    [Fact]
    public void Requires_an_interface() => Assert.NotNull(HelperRequestValidator.GetError(new RenewDhcpLeaseRequest { InterfaceGuid = Guid.Empty }));

    [Fact]
    public async Task Renames_and_verifies()
    {
        var (channel, _) = Start();
        await channel.SendAsync<AppMessage>(new RenameAdapterRequest { InterfaceGuid = TestData.AdapterId, NewName = "Port 1" }, Cancel);
        Assert.True((await ReceiveResultAsync(channel)).IsSuccess);
        Assert.Equal("Port 1", _network.Adapter.Name);
    }

    [Fact]
    public async Task Reports_failures_of_adapter_operations()
    {
        _network.HasDhcpServer = false;
        var (channel, _) = Start();
        await channel.SendAsync<AppMessage>(new RenewDhcpLeaseRequest { InterfaceGuid = TestData.AdapterId }, Cancel);
        Assert.Equal(OperationErrorCode.ChangeFailed, (await ReceiveResultAsync(channel)).Error);
    }

    private static ApplyConfigurationRequest Apply(InterfaceTarget target) => new() { InterfaceGuid = TestData.AdapterId, Target = target };

    private static async Task<OperationResult> ReceiveResultAsync(MessageChannel channel) =>
        Assert.IsType<OperationCompleted>(await channel.ReceiveAsync<HelperMessage>(Cancel)).Result;

    private (MessageChannel Channel, Task Session) Start()
    {
        var executor = new ConfigurationExecutor(_network, _network, new ExecutorTimings { Settle = TimeSpan.Zero });
        var session = new HelperSession(_network, _network, executor) { VerificationDelay = TimeSpan.Zero };
        return (new MessageChannel(_server), session.RunAsync(_client));
    }
}

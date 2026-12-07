using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Models;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

public class ConflictAnalyzerTests
{
    [Fact]
    public void Finds_nothing_for_separate_networks() =>
        Assert.Empty(Analyze(TestData.StaticTarget() with { Gateways = [] }, TestData.OtherAdapter("10.0.0.5", 24, "10.0.0.1")));

    [Fact]
    public void Warns_about_a_second_default_gateway() =>
        Assert.Equal(
            new ConflictWarning(ConflictCode.MultipleDefaultGateways, "WLAN", "10.0.0.1"),
            Assert.Single(Analyze(TestData.StaticTarget(), TestData.OtherAdapter("10.0.0.5", 24, "10.0.0.1"))));

    [Fact]
    public void Warns_about_an_address_in_use_on_another_interface() =>
        Assert.Equal(
            ConflictCode.AddressUsedByOtherInterface,
            Assert.Single(Analyze(TestData.StaticTarget(), TestData.OtherAdapter("192.168.1.10", 24))).Code);

    [Theory]
    [InlineData("192.168.1.77", 24)]
    [InlineData("192.168.200.1", 16)]
    public void Warns_about_overlapping_subnets(string address, int prefix) =>
        Assert.Equal(ConflictCode.OverlappingSubnet, Assert.Single(Analyze(TestData.StaticTarget(), TestData.OtherAdapter(address, prefix))).Code);

    [Fact]
    public void Ignores_disconnected_interfaces() =>
        Assert.Empty(Analyze(TestData.StaticTarget(), TestData.OtherAdapter("192.168.1.10", 24, "192.168.1.1") with { Status = AdapterStatus.Disconnected }));

    [Fact]
    public void Warns_about_a_remote_session_for_every_kind_of_change() =>
        Assert.Equal(ConflictCode.RemoteSession, Assert.Single(Analyze(InterfaceTarget.Dhcp(), TestData.OtherAdapter("10.0.0.5", 24), remote: true)).Code);

    private static IReadOnlyList<ConflictWarning> Analyze(InterfaceTarget target, NetworkAdapterInfo other, bool remote = false)
    {
        var adapter = TestData.Adapter();
        return new ConflictAnalyzer(new FakeDetector(remote)).Analyze(adapter, target, [adapter, other]);
    }

    private sealed class FakeDetector(bool result) : IRemoteSessionDetector
    {
        public bool MayCarryRemoteSession(NetworkAdapterInfo adapter) => result;
    }
}

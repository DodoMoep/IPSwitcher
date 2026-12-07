using IPSwitcher.Core.Models;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

public class InterfaceIdentityTests
{
    private static readonly InterfaceIdentity _saved = TestData.DhcpSnapshot().Interface;

    [Fact]
    public void Finds_a_renamed_adapter_by_guid()
    {
        var renamed = With(_saved with { Name = "Customer port", PermanentMacAddress = null });
        Assert.Same(renamed, _saved.FindIn([With(_saved with { InterfaceGuid = Guid.NewGuid() }), renamed]));
    }

    [Fact]
    public void Falls_back_to_a_unique_mac_address()
    {
        var moved = With(_saved with { InterfaceGuid = Guid.NewGuid(), Name = "Ethernet 5" });
        Assert.Same(moved, _saved.FindIn([TestData.OtherAdapter("10.0.0.1", 24), moved]));
    }

    [Fact]
    public void Does_not_guess_if_the_mac_address_is_ambiguous()
    {
        var first = With(_saved with { InterfaceGuid = Guid.NewGuid() });
        var second = With(_saved with { InterfaceGuid = Guid.NewGuid() });
        Assert.Null(_saved.FindIn([first, second]));
    }

    [Fact]
    public void Never_matches_by_name_or_index()
    {
        var sameName = With(new InterfaceIdentity(Guid.NewGuid(), null, _saved.Name, _saved.Description));
        Assert.Null(_saved.FindIn([sameName]));
        Assert.Null((_saved with { PermanentMacAddress = null }).FindIn([sameName]));
    }

    private static NetworkAdapterInfo With(InterfaceIdentity identity) => TestData.Adapter() with { Identity = identity };
}

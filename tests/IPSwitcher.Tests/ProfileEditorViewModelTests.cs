using IPSwitcher.App.ViewModels;
using IPSwitcher.Core.Models;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

public class ProfileEditorViewModelTests
{
    [Fact]
    public void Opening_and_accepting_changes_nothing()
    {
        var profile = TestData.Profile() with
        {
            PreferredInterface = TestData.DhcpSnapshot().Interface,
            Ipv4 = new Ipv4Settings
            {
                Mode = Ipv4Mode.Static,
                Addresses = [new("192.168.1.10", 24) { SkipAsSource = true }, new("10.0.0.5", 8)],
                Gateway = "192.168.1.1",
                GatewayMetric = 10,
                InterfaceMetric = new(MetricMode.Manual, 5),
            },
            Dns = new DnsSettings { Mode = DnsMode.Manual, Servers = ["1.1.1.1", "2001:db8::1"], Suffix = "a.local", RegisterAddresses = false },
        };
        var category = new ProfileCategory { Name = "Customers" };
        profile = profile with
        {
            CategoryId = category.Id,
            Color = ProfileColor.Green,
            Icon = ProfileIcon.Router,
            IsFavorite = true,
            Confirmation = ConfirmationMode.Always,
            Routes = [new("10.20.0.0/16", "192.168.1.254", 5), new("2001:db8:1::/48", "fe80::1", 256) { Persistent = false }],
            Ipv6 = new Ipv6Settings { Mode = Ipv6Mode.Static, Addresses = [new("2001:db8::10", 64)], Gateway = "fe80::1" },
        };
        var editor = ProfileEditorViewModel.ForProfile(profile, isNew: false, [], [category]);

        Assert.True(editor.CanAccept);
        Assert.Equivalent(profile, editor.ToProfile(), strict: true);
    }

    [Fact]
    public void A_new_profile_shows_no_errors_until_it_is_edited()
    {
        var editor = NewProfile();
        Assert.False(editor.CanAccept);
        Assert.Equal((string.Empty, string.Empty), (editor.NameError, editor.Addresses[0].Error));

        editor.Name = "Customer";
        Assert.NotEmpty(editor.Addresses[0].Error);

        editor.Addresses[0].Address = "192.168.1.10";
        Assert.Empty(editor.Addresses[0].Error);
        Assert.True(editor.CanAccept);
    }

    [Theory]
    [InlineData("255.255.0.0", 16)]
    [InlineData("/16", 16)]
    [InlineData("16", 16)]
    public void Accepts_masks_and_prefixes(string text, int expected)
    {
        var editor = NewProfile();
        editor.Name = "Customer";
        editor.Addresses[0].Address = "192.168.1.10";
        editor.Addresses[0].Prefix = text;
        Assert.True(editor.CanAccept);
        Assert.Equal(expected, editor.ToProfile().Ipv4.Addresses[0].PrefixLength);
    }

    [Fact]
    public void Splits_a_pasted_cidr_address()
    {
        var row = NewProfile().Addresses[0];
        row.Address = "10.1.2.3/16";
        Assert.Equal(("10.1.2.3", "16"), (row.Address, row.Prefix));
    }

    [Fact]
    public void Marks_the_affected_row()
    {
        var editor = NewProfile();
        editor.Addresses[0].Address = "10.0.0.1";
        editor.AddAddressCommand.Execute(null);
        editor.Addresses[1].Address = "10.0.0.1";
        Assert.Empty(editor.Addresses[0].Error);
        Assert.NotEmpty(editor.Addresses[1].Error);

        editor.RemoveAddressCommand.Execute(editor.Addresses[1]);
        Assert.Empty(editor.Addresses[0].Error);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("-5")]
    [InlineData("99999999999")]
    public void Rejects_an_unparsable_metric(string text)
    {
        var editor = ProfileEditorViewModel.ForProfile(TestData.Profile(), isNew: false, []);
        editor.GatewayMetric = text;
        Assert.NotEmpty(editor.GatewayMetricError);
        Assert.False(editor.CanAccept);
    }

    [Fact]
    public void A_gateway_outside_the_subnet_warns_but_does_not_block()
    {
        var editor = ProfileEditorViewModel.ForProfile(TestData.Profile(), isNew: false, []);
        editor.Gateway = "10.0.0.1";
        Assert.NotEmpty(editor.GatewayError);
        Assert.True(editor.CanAccept);
    }

    [Fact]
    public void Edits_routes()
    {
        var editor = ProfileEditorViewModel.ForProfile(TestData.Profile(), isNew: false, []);
        editor.AddRouteCommand.Execute(null);
        var row = editor.Routes[0];
        row.Destination = "10.20.0.0";
        row.Prefix = "255.255.0.0";
        Assert.NotEmpty(row.Error);
        row.NextHop = "192.168.1.254";
        Assert.Equal((string.Empty, true), (row.Error, editor.CanAccept));
        Assert.Equal(new StaticRoute("10.20.0.0/16", "192.168.1.254", StaticRoute.DefaultMetric), Assert.Single(editor.ToProfile().Routes));

        row.Destination = "10.30.0.0/15";
        Assert.Equal(("10.30.0.0", "15"), (row.Destination, row.Prefix));
        row.Metric = "abc";
        Assert.False(editor.CanAccept);
        editor.RemoveRouteCommand.Execute(row);
        Assert.True(editor.CanAccept);
    }

    [Fact]
    public void Keeps_a_preferred_interface_that_is_not_present()
    {
        var identity = new InterfaceIdentity(Guid.NewGuid(), null, "USB dock", "USB");
        var editor = ProfileEditorViewModel.ForProfile(TestData.Profile() with { PreferredInterface = identity }, isNew: false, [TestData.Adapter()]);
        Assert.Equal(identity, editor.ToProfile().PreferredInterface);
    }

    [Fact]
    public void Editing_an_adapter_needs_no_name()
    {
        var editor = ProfileEditorViewModel.ForAdapter(TestData.Profile(string.Empty));
        Assert.False(editor.IsProfile);
        Assert.True(editor.CanAccept);
    }

    private static ProfileEditorViewModel NewProfile() =>
        ProfileEditorViewModel.ForProfile(ProfileEditorViewModel.CreateTemplate(), isNew: true, []);
}

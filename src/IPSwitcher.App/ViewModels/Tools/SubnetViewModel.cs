using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using IPSwitcher.App.Localization;
using IPSwitcher.Core.Net;
using IPSwitcher.Core.Validation;

namespace IPSwitcher.App.ViewModels.Tools;

public sealed partial class SubnetViewModel : ObservableObject
{
    public SubnetViewModel() => Update();

    [ObservableProperty]
    public partial string Address { get; set; } = "192.168.1.0";

    [ObservableProperty]
    public partial string Prefix { get; set; } = "24";

    [ObservableProperty]
    public partial string Error { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<DetailRow> Rows { get; private set; } = [];

    partial void OnAddressChanged(string value) => Update();

    partial void OnPrefixChanged(string value) => Update();

    private void Update()
    {
        if (!SubnetInfo.TryCalculate(Address, Prefix, out var info, out var error) || info is null)
        {
            Rows = [];

            // The calculator also accepts /0, unlike an interface.
            Error = error is ValidationCode.InvalidPrefixLength ? Loc.Get("Tools_InvalidPrefix") : Loc.Of(error ?? ValidationCode.InvalidAddress);
            return;
        }

        Error = string.Empty;
        Rows =
        [
            new(Loc.Get("Subnet_Network"), info.Network),
            new(Loc.Get("Subnet_Broadcast"), info.Broadcast ?? Loc.Get("Subnet_NoBroadcast")),
            new(Loc.Get("Subnet_Mask"), info.Mask),
            new(Loc.Get("Subnet_Wildcard"), info.WildcardMask),
            new(Loc.Get("Subnet_Prefix"), $"/{info.PrefixLength}"),
            new(Loc.Get("Subnet_FirstHost"), info.FirstHost),
            new(Loc.Get("Subnet_LastHost"), info.LastHost),
            new(Loc.Get("Subnet_Usable"), info.UsableHosts.ToString("N0", CultureInfo.CurrentCulture)),
            new(Loc.Get("Subnet_Total"), info.TotalAddresses.ToString("N0", CultureInfo.CurrentCulture)),
        ];
    }
}

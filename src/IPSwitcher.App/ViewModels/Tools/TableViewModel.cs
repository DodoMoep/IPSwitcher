using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Localization;
using IPSwitcher.Core.Diagnostics;

namespace IPSwitcher.App.ViewModels.Tools;

/// <summary>A system table with search and a filter for IPv6.</summary>
public abstract partial class TableViewModel<T> : ObservableObject
{
    private IReadOnlyList<T> _all = [];

    [ObservableProperty]
    public partial IReadOnlyList<T> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial string Search { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool ShowIpv6 { get; set; }

    protected abstract Task<IReadOnlyList<T>> ReadAsync();

    protected abstract bool IsIpv6(T row);

    protected abstract IEnumerable<string> GetTexts(T row);

    partial void OnSearchChanged(string value) => Update();

    partial void OnShowIpv6Changed(bool value) => Update();

    private void Update() => Rows = [.. _all
        .Where(r => ShowIpv6 || !IsIpv6(r))
        .Where(r => GetTexts(r).Any(t => t.Contains(Search.Trim(), StringComparison.CurrentCultureIgnoreCase)))];

    [RelayCommand]
    private async Task LoadAsync()
    {
        _all = await ReadAsync();
        Update();
    }
}

public sealed record RouteItem(RouteRow Row)
{
    public string PersistentText { get; } = Row.IsPersistent ? Loc.Get("Option_Enabled") : string.Empty;
}

public sealed class RoutesViewModel(INetworkTables tables) : TableViewModel<RouteItem>
{
    /// <summary>In the order in which Windows prefers them for a destination.</summary>
    protected override async Task<IReadOnlyList<RouteItem>> ReadAsync() =>
        [.. (await tables.GetRoutesAsync())
            .OrderBy(r => r.IsIpv6)
            .ThenBy(r => r.Destination, StringComparer.Ordinal)
            .ThenBy(r => r.TotalMetric)
            .Select(r => new RouteItem(r))];

    protected override bool IsIpv6(RouteItem row) => row.Row.IsIpv6;

    protected override IEnumerable<string> GetTexts(RouteItem row) => [row.Row.Destination, row.Row.NextHop, row.Row.InterfaceName];
}

public sealed record NeighborItem(NeighborRow Row)
{
    public string StateText { get; } = Loc.Of(Row.State);
}

public sealed class NeighborsViewModel(INetworkTables tables) : TableViewModel<NeighborItem>
{
    protected override async Task<IReadOnlyList<NeighborItem>> ReadAsync() =>
        [.. (await tables.GetNeighborsAsync())
            .OrderBy(n => n.IsIpv6)
            .ThenBy(n => n.InterfaceName, StringComparer.CurrentCultureIgnoreCase)
            .ThenByDescending(n => n.State == NeighborState.Reachable)
            .Select(n => new NeighborItem(n))];

    protected override bool IsIpv6(NeighborItem row) => row.Row.IsIpv6;

    protected override IEnumerable<string> GetTexts(NeighborItem row) => [row.Row.Address, row.Row.MacAddress, row.Row.InterfaceName, row.StateText];
}

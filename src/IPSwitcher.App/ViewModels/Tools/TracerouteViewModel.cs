using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Localization;
using IPSwitcher.Core.Diagnostics;

namespace IPSwitcher.App.ViewModels.Tools;

public sealed partial class HopItem(TraceHop hop) : ObservableObject
{
    public int Number => hop.Number;

    public string Address { get; } = hop.Address?.ToString() ?? "*";

    public string Times { get; } = string.Join("   ", hop.Times.Select(t => t is { } time ? $"{time} ms" : "*"));

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;
}

public sealed partial class TracerouteViewModel(IProbe probe) : ObservableObject
{
    private const int MaxHops = 30;

    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(2);

    public IReadOnlyList<Option<AddressPreference>> Preferences { get; } = Options.Of<AddressPreference>();

    public ObservableCollection<HopItem> Hops { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial string Host { get; set; } = string.Empty;

    [ObservableProperty]
    public partial AddressPreference Preference { get; set; }

    [ObservableProperty]
    public partial bool ResolveNames { get; set; } = true;

    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    private bool CanStart => !string.IsNullOrWhiteSpace(Host);

    [RelayCommand(CanExecute = nameof(CanStart), IncludeCancelCommand = true)]
    private async Task StartAsync(CancellationToken cancellationToken)
    {
        Hops.Clear();
        Summary = string.Empty;
        try
        {
            if (await probe.ResolveAsync(Host, Preference, cancellationToken) is not { } target)
            {
                Summary = Loc.Format("Tools_NotResolved", Host.Trim());
                return;
            }

            Summary = Loc.Format("Tools_Tracing", target);
            var reached = false;
            var names = new List<Task>();
            await foreach (var hop in new Traceroute(probe).RunAsync(target, MaxHops, _timeout, cancellationToken))
            {
                var item = new HopItem(hop);
                Hops.Add(item);
                reached = hop.IsTarget;
                if (ResolveNames && hop.Address is { } address)
                {
                    // Looking up names is slow and must not hold up the trace.
                    names.Add(SetNameAsync(item, address, cancellationToken));
                }
            }

            Summary = Loc.Format(reached ? "Tools_Reached" : "Tools_NotReached", target, Hops.Count);
            await Task.WhenAll(names);
        }
        catch (OperationCanceledException)
        {
            Summary = Loc.Get("Tools_Stopped");
        }
    }

    private async Task SetNameAsync(HopItem item, System.Net.IPAddress address, CancellationToken cancellationToken) =>
        item.Name = await probe.GetNameAsync(address, cancellationToken) ?? string.Empty;
}

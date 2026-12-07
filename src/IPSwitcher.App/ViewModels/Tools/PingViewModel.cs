using System.Collections.ObjectModel;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Localization;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Diagnostics;

namespace IPSwitcher.App.ViewModels.Tools;

public sealed partial class PingViewModel : ObservableObject
{
    private const int Count = 4;
    private const int MaxLines = 500;
    private const int HopLimit = 128;

    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan _interval = TimeSpan.FromSeconds(1);

    private readonly IProbe _probe;
    private readonly INetworkMonitor _monitor;

    public PingViewModel(IProbe probe, INetworkMonitor monitor, IUserInterface ui)
    {
        _probe = probe;
        _monitor = monitor;
        monitor.Changed += (_, _) => ui.Post(UpdateSources);
        UpdateSources();
    }

    public IReadOnlyList<Option<AddressPreference>> Preferences { get; } = Options.Of<AddressPreference>();

    /// <summary>Newest first, so the latest reply is always visible.</summary>
    public ObservableCollection<string> Lines { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial string Host { get; set; } = string.Empty;

    [ObservableProperty]
    public partial AddressPreference Preference { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<Option<string?>> Sources { get; private set; } = [];

    [ObservableProperty]
    public partial Option<string?>? Source { get; set; }

    [ObservableProperty]
    public partial bool IsContinuous { get; set; }

    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    private bool CanStart => !string.IsNullOrWhiteSpace(Host);

    private void UpdateSources()
    {
        var selected = Source?.Value;
        Sources =
        [
            new(null, Loc.Get("Tools_AutomaticSource")),
            .. _monitor.Adapters.Where(a => a.IsConnected).SelectMany(a => a.Ipv4Addresses.Select(i => new Option<string?>(i.Address, $"{i.Address} ({a.Name})"))),
        ];
        Source = Sources.FirstOrDefault(s => s.Value == selected) ?? Sources[0];
    }

    [RelayCommand(CanExecute = nameof(CanStart), IncludeCancelCommand = true)]
    private async Task StartAsync(CancellationToken cancellationToken)
    {
        Lines.Clear();
        Summary = string.Empty;
        try
        {
            if (await _probe.ResolveAsync(Host, Preference, cancellationToken) is not { } target)
            {
                Summary = Loc.Format("Tools_NotResolved", Host.Trim());
                return;
            }

            var source = Source?.Value is { } text ? IPAddress.Parse(text) : null;
            var statistics = new PingStatistics();
            while (true)
            {
                var outcome = await _probe.PingAsync(target, source, HopLimit, _timeout, cancellationToken);
                statistics = statistics.Add(outcome);
                Lines.Insert(0, $"{statistics.Sent}   {Describe.Ping(outcome, target)}");
                if (Lines.Count > MaxLines)
                {
                    Lines.RemoveAt(MaxLines);
                }

                Summary = Describe.Statistics(statistics);
                if (!IsContinuous && statistics.Sent >= Count)
                {
                    return;
                }

                await Task.Delay(_interval, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped by the user; the results so far remain.
        }
    }
}

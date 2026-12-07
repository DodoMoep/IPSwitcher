using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Localization;
using IPSwitcher.Core.Diagnostics;

namespace IPSwitcher.App.ViewModels.Tools;

public sealed partial class PortTestViewModel(IProbe probe) : ObservableObject
{
    private static readonly int[] _timeouts = [1, 3, 5, 10, 30];

    public IReadOnlyList<Option<AddressPreference>> Preferences { get; } = Options.Of<AddressPreference>();

    public IReadOnlyList<Option<int>> Timeouts { get; } = [.. _timeouts.Select(s => new Option<int>(s, Loc.Format("Settings_Seconds", s)))];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial string Host { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyPropertyChangedFor(nameof(PortError))]
    public partial string Port { get; set; } = "443";

    [ObservableProperty]
    public partial AddressPreference Preference { get; set; }

    [ObservableProperty]
    public partial int Timeout { get; set; } = 3;

    [ObservableProperty]
    public partial string Result { get; private set; } = string.Empty;

    public string PortError => ParsedPort is null ? Loc.Get("Tools_InvalidPort") : string.Empty;

    private int? ParsedPort =>
        int.TryParse(Port.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port is >= 1 and <= 65535 ? port : null;

    private bool CanStart => !string.IsNullOrWhiteSpace(Host) && ParsedPort is not null;

    [RelayCommand(CanExecute = nameof(CanStart), IncludeCancelCommand = true)]
    private async Task StartAsync(CancellationToken cancellationToken)
    {
        var port = ParsedPort!.Value;
        Result = Loc.Get("Tools_Connecting");
        try
        {
            if (await probe.ResolveAsync(Host, Preference, cancellationToken) is not { } target)
            {
                Result = Loc.Format("Tools_NotResolved", Host.Trim());
                return;
            }

            var outcome = await probe.TestPortAsync(target, port, TimeSpan.FromSeconds(Timeout), cancellationToken);
            Result = $"{target}, {port}: {Loc.Of(outcome.Status, outcome.Milliseconds.ToString("0.#", CultureInfo.CurrentCulture))}";
        }
        catch (OperationCanceledException)
        {
            Result = Loc.Get("Tools_Stopped");
        }
    }
}

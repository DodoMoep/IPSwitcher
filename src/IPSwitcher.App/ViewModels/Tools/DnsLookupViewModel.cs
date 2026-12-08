using System.Diagnostics;
using System.IO;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Localization;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Diagnostics;
using IPSwitcher.Core.Net;

namespace IPSwitcher.App.ViewModels.Tools;

public sealed partial class DnsLookupViewModel : ObservableObject
{
    private const int DnsPort = 53;

    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(5);

    private readonly IDnsClient _client;
    private readonly INetworkMonitor _monitor;
    private readonly IUserInterface _ui;

    public DnsLookupViewModel(IDnsClient client, INetworkMonitor monitor, IUserInterface ui)
    {
        _client = client;
        _monitor = monitor;
        _ui = ui;
        monitor.Changed += (_, _) => ui.Post(UpdateServers);
        UpdateServers();
    }

    public IReadOnlyList<DnsRecordType> Types { get; } = Enum.GetValues<DnsRecordType>();

    /// <summary>Name to look up, or an address for a reverse lookup.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyPropertyChangedFor(nameof(IsReverse), nameof(ChoosesType))]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    public partial DnsRecordType Type { get; set; } = DnsRecordType.A;

    /// <summary>Suggestions; any other address can be typed in.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> Servers { get; private set; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyPropertyChangedFor(nameof(ServerError))]
    public partial string Server { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<DnsRecord> Records { get; private set; } = [];

    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    public bool IsReverse => AnyIpAddress.TryNormalize(Name, out _, out _);

    public bool ChoosesType => !IsReverse;

    public string ServerError => Server.Length == 0 || AnyIpAddress.TryNormalize(Server, out _, out _) ? string.Empty : Loc.Get("ValidationCode_InvalidDnsServer");

    private bool CanStart => !string.IsNullOrWhiteSpace(Name) && AnyIpAddress.TryNormalize(Server, out _, out _);

    /// <summary>Servers of the interface that Windows prefers come first.</summary>
    private void UpdateServers()
    {
        Servers = [.. _monitor.Adapters
            .Where(a => a.IsConnected)
            .OrderByDescending(a => a.Ipv4Gateways.Count > 0)
            .ThenBy(a => a.Configuration?.Ipv4.InterfaceMetric ?? int.MaxValue)
            .SelectMany(a => a.DnsServers)
            .Distinct()];
        if (Server.Length == 0 && Servers.Count > 0)
        {
            Server = Servers[0];
        }
    }

    [RelayCommand(CanExecute = nameof(CanStart), IncludeCancelCommand = true)]
    private async Task StartAsync(CancellationToken cancellationToken)
    {
        Records = [];
        Summary = Loc.Get("Tools_Connecting");
        AnyIpAddress.TryNormalize(Server, out var server, out _);
        var isReverse = AnyIpAddress.TryNormalize(Name, out var address, out _);
        var elapsed = Stopwatch.StartNew();
        try
        {
            var response = await _client.QueryAsync(
                new IPEndPoint(IPAddress.Parse(server), DnsPort),
                isReverse ? DnsMessage.GetReverseName(IPAddress.Parse(address)) : Name,
                isReverse ? DnsRecordType.PTR : Type,
                _timeout,
                null,
                cancellationToken);
            Records = response.Answers;
            var text = response is { Code: DnsResponseCode.NoError, Answers.Count: 0 } ? Loc.Get("Tools_NoRecords") : Loc.Of(response.Code);
            Summary = Loc.Format("Tools_DnsSummary", text, server, elapsed.ElapsedMilliseconds);
        }
        catch (OperationCanceledException)
        {
            Summary = Loc.Get("Tools_Stopped");
        }
        catch (FormatException)
        {
            Summary = Loc.Get("Tools_InvalidName");
        }
        catch (TimeoutException)
        {
            Summary = Loc.Format("Tools_DnsTimeout", server);
        }
        catch (IOException exception)
        {
            Summary = Loc.Format("Tools_DnsFailed", server, exception.Message);
        }
    }

    [RelayCommand]
    private async Task FlushCacheAsync()
    {
        await _client.FlushCacheAsync();
        _ui.NotifySuccess(Loc.Get("Tools_CacheFlushed"));
    }
}

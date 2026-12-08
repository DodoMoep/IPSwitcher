using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Diagnostics;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Net;

namespace IPSwitcher.Core.Scanning;

/// <summary>Looks for devices through exactly one interface. Runs only on request of the user.</summary>
public sealed class NetworkScanner(
    IProbe probe, IDnsClient dns, INetworkTables tables, ILocalDiscovery discovery, INetworkMonitor monitor, TimeProvider time)
{
    private const int HopLimit = 128;
    private const int DnsPort = 53;

    /// <summary>Open connections of a whole scan, whatever the other limits allow together.</summary>
    private const int MaxConnections = 256;

    private static readonly DetectionMethod[] _none = [];
    private static readonly TimeSpan _netBiosTimeout = TimeSpan.FromMilliseconds(1500);

    /// <param name="report">
    /// Called on any thread. The last report about an address contains everything; earlier ones are incomplete or lack
    /// details that are found out at the end of the scan.
    /// </param>
    public async Task<ScanEnd> RunAsync(ScanRequest request, Action<ScanResult> report, CancellationToken cancellationToken)
    {
        if (FindAdapter(request) is not { } adapter || !Ipv4.TryParse(request.Source.Address, out var source))
        {
            return ScanEnd.InterfaceChanged;
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        monitor.Changed += OnNetworkChanged;
        try
        {
            // The interface may have changed before the event was subscribed to.
            OnNetworkChanged(null, EventArgs.Empty);
            using var run = new Run(request, adapter, source, report, time, stop.Token);
            var local = new ConcurrentDictionary<string, ScanResult>();
            await Parallel.ForEachAsync(
                ScanRanges.Enumerate(request.Ranges),
                new ParallelOptions { MaxDegreeOfParallelism = request.Options.Parallelism, CancellationToken = stop.Token },
                async (address, _) =>
                {
                    var result = await CheckAsync(run, address).ConfigureAwait(false);
                    report(result);
                    if (result.Status == HostStatus.Reachable && run.IsOnLink(address))
                    {
                        local[result.Address] = result;
                    }
                }).ConfigureAwait(false);
            if (request.Options.UsesArp)
            {
                await AddMacAddressesAsync(run, local).ConfigureAwait(false);
            }

            if (request.Options.UsesMdns)
            {
                await AddAnnouncementsAsync(run, local).ConfigureAwait(false);
            }

            return ScanEnd.Completed;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return cancellationToken.IsCancellationRequested ? ScanEnd.Cancelled : ScanEnd.InterfaceChanged;
        }
        finally
        {
            monitor.Changed -= OnNetworkChanged;
        }

        void OnNetworkChanged(object? sender, EventArgs e)
        {
            if (FindAdapter(request) is not null)
            {
                return;
            }

            try
            {
                stop.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The event was already on its way when the scan ended.
            }
        }
    }

    /// <summary>Servers of other interfaces are never used: the questions would leave through those.</summary>
    public static IPAddress? GetDnsServer(NetworkAdapterInfo adapter, ScanOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.DnsServer))
        {
            return AnyIpAddress.TryNormalize(options.DnsServer, out var custom, out _) ? IPAddress.Parse(custom) : null;
        }

        // Only questions to an IPv4 server can be bound to the source address.
        return adapter.DnsServers
            .Select(s => IPAddress.TryParse(s, out var address) ? address : null)
            .OfType<IPAddress>()
            .OrderBy(a => a.AddressFamily == AddressFamily.InterNetworkV6)
            .FirstOrDefault();
    }

    private NetworkAdapterInfo? FindAdapter(ScanRequest request) => monitor.Adapters.FirstOrDefault(a =>
        a.Id == request.InterfaceGuid && a.IsConnected
        && a.Ipv4Addresses.Any(i => i.Address == request.Source.Address && i.PrefixLength == request.Source.PrefixLength));

    private async Task<ScanResult> CheckAsync(Run run, uint value)
    {
        await run.Pacer.WaitAsync(run.Token).ConfigureAwait(false);
        var options = run.Request.Options;
        var target = IPAddress.Parse(Ipv4.Format(value));

        // Beyond a router the answer would be the MAC address of the router.
        var usesArp = options.UsesArp && run.IsOnLink(value);
        var pingTask = options.UsesPing ? PingAsync(run, target) : Task.FromResult<PingOutcome?>(null);
        var macTask = usesArp ? probe.GetMacAddressAsync(target, run.Source, run.Token) : Task.FromResult<string?>(null);
        await Task.WhenAll(pingTask, macTask).ConfigureAwait(false);
        var ping = await pingTask.ConfigureAwait(false);
        var mac = await macTask.ConfigureAwait(false);
        mac = MacAddress.IsDevice(mac) ? mac : null;

        // Other devices can answer as well, for example routers or everybody behind a broadcast address.
        var answered = ping is { Status: PingStatus.Success } && target.Equals(ping.Address);
        var methods = new List<DetectionMethod>();
        if (answered)
        {
            methods.Add(DetectionMethod.Ping);
        }

        if (mac is not null)
        {
            methods.Add(DetectionMethod.Arp);
        }

        var used = new List<DetectionMethod>();
        if (options.UsesPing)
        {
            used.Add(DetectionMethod.Ping);
        }

        if (usesArp)
        {
            used.Add(DetectionMethod.Arp);
        }

        var asksDevice = run.Ports.Count > 0 || options.UsesNetBios;
        var isSilent = methods.Count == 0;
        var result = new ScanResult
        {
            Address = target.ToString(),
            Status = !isSilent ? HostStatus.Reachable
                : !options.UsesPing && !usesArp ? HostStatus.NotChecked
                : ping is { Status: PingStatus.Failed } ? HostStatus.Failed
                : HostStatus.NoAnswer,
            InterfaceName = run.Adapter.Name,
            UsedMethods = used,
            DetectedBy = methods,
            Milliseconds = answered ? ping!.Milliseconds : null,
            MacAddress = mac,
            CheckedAt = time.GetUtcNow(),
            Ports = run.Ports.Count > 0 ? new PortResults { NotChecked = PortList.Format(run.Ports) } : null,
        };

        // Without any other method, a name is all that can be found out.
        if (!isSilent || (!options.UsesPing && !options.UsesArp && !asksDevice))
        {
            result = await AddNameAsync(run, target, result).ConfigureAwait(false);
        }

        if (!asksDevice || (isSilent && !options.ChecksSilentAddresses && (options.UsesPing || usesArp)))
        {
            return result;
        }

        if (!isSilent)
        {
            // Many ports take a while, so the device is shown before.
            run.Report(result with { IsComplete = false });
        }

        var netBiosTask = options.UsesNetBios ? discovery.GetNetBiosAsync(target, run.Source, _netBiosTimeout, run.Token) : Task.FromResult<NetBiosInfo?>(null);
        var portsTask = run.Ports.Count > 0 ? CheckPortsAsync(run, target, result) : Task.FromResult<PortResults?>(null);
        await Task.WhenAll(netBiosTask, portsTask).ConfigureAwait(false);
        var netBios = await netBiosTask.ConfigureAwait(false);
        var ports = await portsTask.ConfigureAwait(false);

        // New lists, because the previous result may already be on display.
        result = result with
        {
            NetBios = netBios,
            Ports = ports,
            CheckedAt = time.GetUtcNow(),
            UsedMethods = [.. used, .. ports is not null ? [DetectionMethod.Tcp] : _none, .. options.UsesNetBios ? [DetectionMethod.NetBios] : _none],
            DetectedBy = [.. methods, .. ports is { Open.Count: > 0 } ? [DetectionMethod.Tcp] : _none, .. netBios is not null ? [DetectionMethod.NetBios] : _none],
        };

        if (!isSilent)
        {
            return result;
        }

        return result.DetectedBy.Count > 0
            ? await AddNameAsync(run, target, result with { Status = HostStatus.Reachable }).ConfigureAwait(false)
            : result with { Status = result.Status == HostStatus.NotChecked ? HostStatus.NoAnswer : result.Status };
    }

    private async Task<PortResults?> CheckPortsAsync(Run run, IPAddress target, ScanResult result)
    {
        var options = run.Request.Options;
        var timeout = TimeSpan.FromMilliseconds(options.PortTimeoutMilliseconds);
        var statuses = new PortStatus?[run.Ports.Count];
        try
        {
            await Parallel.ForAsync(
                0,
                statuses.Length,
                new ParallelOptions { MaxDegreeOfParallelism = options.PortParallelism, CancellationToken = run.Token },
                async (i, token) =>
                {
                    await run.Connections.WaitAsync(token).ConfigureAwait(false);
                    try
                    {
                        await run.PortPacer.WaitAsync(token).ConfigureAwait(false);
                        statuses[i] = (await probe.TestPortAsync(target, run.Ports[i], run.Source, timeout, token).ConfigureAwait(false)).Status;
                    }
                    finally
                    {
                        run.Connections.Release();
                    }
                }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (statuses.Contains(PortStatus.Open))
        {
            // What was found before the scan was cancelled must not get lost.
            run.Report(result with
            {
                Status = HostStatus.Reachable,
                Ports = Summarize(run.Ports, statuses),
                IsComplete = false,
                UsedMethods = [.. result.UsedMethods, DetectionMethod.Tcp],
                DetectedBy = [.. result.DetectedBy, DetectionMethod.Tcp],
            });
            throw;
        }

        return Summarize(run.Ports, statuses);
    }

    private static PortResults Summarize(IReadOnlyList<int> ports, PortStatus?[] statuses)
    {
        return new()
        {
            Open = Find(PortStatus.Open),
            Closed = PortList.Format(Find(PortStatus.Refused)),
            NoAnswer = PortList.Format(Find(PortStatus.TimedOut, PortStatus.Unreachable)),
            NotChecked = PortList.Format(Find(null, PortStatus.Failed)),
        };

        List<int> Find(params PortStatus?[] wanted) => [.. ports.Where((_, i) => wanted.Contains(statuses[i]))];
    }

    private async Task<PingOutcome?> PingAsync(Run run, IPAddress target)
    {
        var options = run.Request.Options;
        PingOutcome? outcome = null;
        for (var attempt = 0; attempt < options.PingAttempts && outcome is not { Status: PingStatus.Success }; attempt++)
        {
            outcome = await probe.PingAsync(
                target, run.Source, HopLimit, TimeSpan.FromMilliseconds(options.PingTimeoutMilliseconds), run.Token).ConfigureAwait(false);
        }

        return outcome;
    }

    private async Task<ScanResult> AddNameAsync(Run run, IPAddress target, ScanResult result) =>
        run.Request.Options.ResolvesNames && run.DnsServer is { } server
            ? result with { FullName = await GetNameAsync(run, server, target).ConfigureAwait(false) }
            : result;

    private async Task<string?> GetNameAsync(Run run, IPAddress server, IPAddress target)
    {
        var source = server.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(server) ? run.Source : null;
        try
        {
            var response = await dns.QueryAsync(
                new IPEndPoint(server, DnsPort),
                DnsMessage.GetReverseName(target),
                DnsRecordType.PTR,
                TimeSpan.FromMilliseconds(run.Request.Options.DnsTimeoutMilliseconds),
                source,
                run.Token).ConfigureAwait(false);
            var name = response.Answers.FirstOrDefault(a => a.Type == nameof(DnsRecordType.PTR))?.Data.TrimEnd('.');
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        catch (Exception exception) when (exception is TimeoutException or IOException)
        {
            return null;
        }
    }

    /// <summary>Some devices answer a ping, but missed the ARP request. Windows knows their address anyway.</summary>
    private async Task AddMacAddressesAsync(Run run, ConcurrentDictionary<string, ScanResult> local)
    {
        var results = local.Values.Where(r => r.MacAddress is null).ToList();
        if (results.Count == 0)
        {
            return;
        }

        var known = (await tables.GetNeighborsAsync().ConfigureAwait(false))
            .Where(n => n.InterfaceName == run.Adapter.Name && n.State is not (NeighborState.Unreachable or NeighborState.Incomplete) && MacAddress.IsDevice(n.MacAddress))
            .ToLookup(n => n.Address, n => n.MacAddress);
        foreach (var result in results)
        {
            if (known[result.Address].FirstOrDefault() is { } mac)
            {
                local[result.Address] = result with { MacAddress = mac };
                run.Report(local[result.Address]);
            }
        }
    }

    /// <summary>Names and services that devices announce. Only the chosen addresses are reported.</summary>
    private async Task AddAnnouncementsAsync(Run run, ConcurrentDictionary<string, ScanResult> local)
    {
        var devices = await new MulticastDns(discovery).BrowseAsync(run.Source, local.Keys, run.Token).ConfigureAwait(false);
        foreach (var address in devices.Keys.Union(local.Keys))
        {
            if (!Ipv4.TryParse(address, out var value) || !run.IsOnLink(value) || !run.Request.Ranges.Any(r => r.First <= value && value <= r.Last))
            {
                continue;
            }

            var result = local.GetValueOrDefault(address) ?? new ScanResult
            {
                Address = address,
                Status = HostStatus.Reachable,
                InterfaceName = run.Adapter.Name,
                CheckedAt = time.GetUtcNow(),
                Ports = run.Ports.Count > 0 ? new PortResults { NotChecked = PortList.Format(run.Ports) } : null,
            };
            result = result with { UsedMethods = [.. result.UsedMethods, DetectionMethod.Mdns] };
            run.Report(devices.TryGetValue(address, out var device)
                ? result with { MdnsName = device.HostName, Services = device.Services, DetectedBy = [.. result.DetectedBy, DetectionMethod.Mdns] }
                : result);
        }
    }

    private sealed class Run(
        ScanRequest request, NetworkAdapterInfo adapter, uint source, Action<ScanResult> report, TimeProvider time, CancellationToken token) : IDisposable
    {
        public ScanRequest Request => request;

        public NetworkAdapterInfo Adapter => adapter;

        public Pacer Pacer { get; } = new(request.Options.AddressesPerSecond, time);

        public Pacer PortPacer { get; } = new(request.Options.PortsPerSecond, time);

        public SemaphoreSlim Connections { get; } = new(MaxConnections, MaxConnections);

        /// <summary>Empty if no ports are to be checked.</summary>
        public IReadOnlyList<int> Ports { get; } =
            request.Options.ChecksPorts && PortList.TryParse(request.Options.Ports, out var ports, out _) ? ports : [];

        public CancellationToken Token => token;

        public IPAddress Source { get; } = IPAddress.Parse(request.Source.Address);

        public IPAddress? DnsServer { get; } = GetDnsServer(adapter, request.Options);

        public void Report(ScanResult result) => report(result);

        public void Dispose() => Connections.Dispose();

        public bool IsOnLink(uint address) => Ipv4.Contains(source, request.Source.PrefixLength, address);
    }

    /// <summary>Spreads the start of the checks evenly, so that a scan does not flood the network.</summary>
    private sealed class Pacer(int perSecond, TimeProvider time)
    {
        private readonly Lock _lock = new();
        private readonly TimeSpan _interval = TimeSpan.FromSeconds(1.0 / perSecond);
        private DateTimeOffset _next;

        public Task WaitAsync(CancellationToken cancellationToken)
        {
            TimeSpan delay;
            lock (_lock)
            {
                var now = time.GetUtcNow();
                var start = _next > now ? _next : now;
                _next = start + _interval;
                delay = start - now;
            }

            return Task.Delay(delay, time, cancellationToken);
        }
    }
}

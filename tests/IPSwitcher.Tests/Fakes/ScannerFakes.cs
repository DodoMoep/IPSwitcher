using System.Collections.Concurrent;
using System.Net;
using IPSwitcher.App.Services;
using IPSwitcher.App.ViewModels;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Diagnostics;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Scanning;

namespace IPSwitcher.Tests.Fakes;

internal sealed class FakeMonitor(params NetworkAdapterInfo[] adapters) : INetworkMonitor
{
    public event EventHandler? Changed;

    public bool HasSubscribers => Changed is not null;

    public IReadOnlyList<NetworkAdapterInfo> Adapters { get; private set; } = adapters;

    public Task RefreshAsync() => Task.CompletedTask;

    public void Change(params NetworkAdapterInfo[] adapters)
    {
        Adapters = adapters;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>A network that exists only in memory; also answers DNS questions and knows the neighbor table.</summary>
internal sealed class FakeLan : IProbe, IDnsClient, INetworkTables, ILocalDiscovery
{
    private readonly List<(string Sender, string Question, DnsRecord[] Records)> _announcements = [];
    private int _running;
    private int _connections;

    public Dictionary<string, PingOutcome> Pings { get; } = [];

    public Dictionary<string, string> Macs { get; } = [];

    public Dictionary<string, string> Names { get; } = [];

    /// <summary>Ports that are not listed do not answer.</summary>
    public Dictionary<(string Address, int Port), PortStatus> Ports { get; } = [];

    public Dictionary<string, NetBiosInfo> NetBios { get; } = [];

    public ConcurrentQueue<(string Address, int Port)> PortTargets { get; } = [];

    public ConcurrentQueue<string> NetBiosTargets { get; } = [];

    public ConcurrentQueue<string> MulticastNames { get; } = [];

    public string? MulticastSource { get; private set; }

    public int MaxConnections { get; private set; }

    /// <summary>Awaited by every connection.</summary>
    public Func<CancellationToken, Task> PortWait { get; set; } = _ => Task.CompletedTask;

    public List<NeighborRow> Neighbors { get; } = [];

    public ConcurrentQueue<string> PingTargets { get; } = [];

    public ConcurrentQueue<string> ArpTargets { get; } = [];

    public ConcurrentQueue<(string Name, string Server, string? Source)> Questions { get; } = [];

    public ConcurrentBag<string?> Sources { get; } = [];

    public int MaxRunning { get; private set; }

    public Exception? DnsError { get; set; }

    /// <summary>Awaited by every ping.</summary>
    public Func<CancellationToken, Task> Wait { get; set; } = _ => Task.CompletedTask;

    public void AddHost(string address, long milliseconds = 1) => Pings[address] = new(PingStatus.Success, IPAddress.Parse(address), milliseconds);

    /// <summary>The device answers the multicast question with these records.</summary>
    public void Announce(string sender, string question, params DnsRecord[] records) => _announcements.Add((sender, question, records));

    public async Task<PingOutcome> PingAsync(IPAddress target, IPAddress? source, int hopLimit, TimeSpan timeout, CancellationToken cancellationToken)
    {
        PingTargets.Enqueue(target.ToString());
        Sources.Add(source?.ToString());
        lock (Pings)
        {
            MaxRunning = Math.Max(MaxRunning, ++_running);
        }

        try
        {
            await Wait(cancellationToken);
        }
        finally
        {
            lock (Pings)
            {
                _running--;
            }
        }

        return Pings.GetValueOrDefault(target.ToString(), new(PingStatus.TimedOut));
    }

    public Task<string?> GetMacAddressAsync(IPAddress target, IPAddress source, CancellationToken cancellationToken)
    {
        ArpTargets.Enqueue(target.ToString());
        Sources.Add(source.ToString());
        return Task.FromResult(Macs.GetValueOrDefault(target.ToString()));
    }

    public Task<DnsResponse> QueryAsync(
        IPEndPoint server, string name, DnsRecordType type, TimeSpan timeout, IPAddress? source, CancellationToken cancellationToken)
    {
        Questions.Enqueue((name, server.Address.ToString(), source?.ToString()));
        return DnsError is not null
            ? Task.FromException<DnsResponse>(DnsError)
            : Task.FromResult(Names.TryGetValue(name, out var answer)
                ? new DnsResponse(DnsResponseCode.NoError, false, [new(name, "CNAME", default, "alias."), new(name, "PTR", default, answer)])
                : new DnsResponse(DnsResponseCode.NameDoesNotExist, false, []));
    }

    public Task<IReadOnlyList<NeighborRow>> GetNeighborsAsync() => Task.FromResult<IReadOnlyList<NeighborRow>>(Neighbors);

    public Task FlushCacheAsync() => throw new NotSupportedException();

    public Task<IReadOnlyList<RouteRow>> GetRoutesAsync() => throw new NotSupportedException();

    public Task<IPAddress?> ResolveAsync(string host, AddressPreference preference, CancellationToken cancellationToken) => Task.FromResult<IPAddress?>(IPAddress.Parse(host));

    public Task<string?> GetNameAsync(IPAddress address, CancellationToken cancellationToken) => throw new NotSupportedException();

    public async Task<PortOutcome> TestPortAsync(IPAddress target, int port, IPAddress? source, TimeSpan timeout, CancellationToken cancellationToken)
    {
        PortTargets.Enqueue((target.ToString(), port));
        Sources.Add(source?.ToString());
        lock (Ports)
        {
            MaxConnections = Math.Max(MaxConnections, ++_connections);
        }

        try
        {
            await PortWait(cancellationToken);
        }
        finally
        {
            lock (Ports)
            {
                _connections--;
            }
        }

        return new(Ports.GetValueOrDefault((target.ToString(), port), PortStatus.TimedOut), 1);
    }

    public Task<NetBiosInfo?> GetNetBiosAsync(IPAddress target, IPAddress source, TimeSpan timeout, CancellationToken cancellationToken)
    {
        NetBiosTargets.Enqueue(target.ToString());
        Sources.Add(source.ToString());
        return Task.FromResult(NetBios.GetValueOrDefault(target.ToString()));
    }

    public Task<IReadOnlyList<MulticastAnswer>> AskMulticastAsync(
        IPAddress source, IReadOnlyCollection<string> names, TimeSpan wait, CancellationToken cancellationToken)
    {
        MulticastSource = source.ToString();
        foreach (var name in names)
        {
            MulticastNames.Enqueue(name);
        }

        return Task.FromResult<IReadOnlyList<MulticastAnswer>>(
            [.. _announcements.Where(a => names.Contains(a.Question)).Select(a => new MulticastAnswer(IPAddress.Parse(a.Sender), a.Records))]);
    }
}

internal sealed class FakeVendorSource : IVendorSource
{
    public List<VendorList> Lists { get; } = [];

    public Exception? Error { get; set; }

    public int Downloads { get; private set; }

    public Task<IReadOnlyList<VendorList>> DownloadAsync(CancellationToken cancellationToken)
    {
        Downloads++;
        return Error is null ? Task.FromResult<IReadOnlyList<VendorList>>(Lists) : Task.FromException<IReadOnlyList<VendorList>>(Error);
    }

    public Task<IReadOnlyList<VendorList>> ReadFilesAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken) => DownloadAsync(cancellationToken);
}

internal sealed class FakeUserInterface : IUserInterface
{
    public List<string> Confirmations { get; } = [];

    public bool Confirms { get; set; } = true;

    public List<string> Errors { get; } = [];

    public List<string> Notifications { get; } = [];

    /// <summary>Answer to the next question for a text; null cancels.</summary>
    public string? Text { get; set; }

    public string? LastInitialText { get; private set; }

    public string? File { get; set; }

    public string Copied { get; private set; } = string.Empty;

    public int ToolVisits { get; private set; }

    public int ScannerVisits { get; private set; }

    public ScanComparisonViewModel? Comparison { get; private set; }

    /// <inheritdoc cref="EditPortProfile"/>
    public Action<ScanProfileEditorViewModel>? EditScanProfile { get; set; }

    /// <inheritdoc cref="EditPortProfile"/>
    public Action<ScanExportViewModel>? EditExport { get; set; }

    /// <inheritdoc cref="EditPortProfile"/>
    public Action<DeviceViewModel>? EditDevice { get; set; }

    /// <summary>Fills in the editor; null cancels.</summary>
    public Action<PortProfileEditorViewModel>? EditPortProfile { get; set; }

    /// <inheritdoc cref="EditPortProfile"/>
    public Action<ProfileEditorViewModel>? EditProfile { get; set; }

    public void Post(Action action) => action();

    public Task<bool> ConfirmAsync(string title, string message, string confirmText)
    {
        Confirmations.Add(message);
        return Task.FromResult(Confirms);
    }

    public IReadOnlyList<string> ChooseVendorFiles() => ["oui.csv"];

    public Task ShowErrorAsync(string title, string message)
    {
        Errors.Add(message);
        return Task.CompletedTask;
    }

    public void NotifySuccess(string message) => Notifications.Add(message);

    public string? PromptForText(string title, string label, string initialValue, Func<string, string?> validate)
    {
        LastInitialText = initialValue;
        return Text is not null && validate(Text) is { } error ? throw new InvalidOperationException(error) : Text;
    }

    public bool ShowEditor(ProfileEditorViewModel editor)
    {
        EditProfile?.Invoke(editor);
        return EditProfile is not null;
    }

    public bool ShowPortProfileEditor(PortProfileEditorViewModel editor)
    {
        EditPortProfile?.Invoke(editor);
        return EditPortProfile is not null;
    }

    public void ShowTools() => ToolVisits++;

    public void ShowPortProfiles(PortProfilesViewModel profiles) => throw new NotSupportedException();

    public bool ShowDevice(DeviceViewModel device)
    {
        EditDevice?.Invoke(device);
        return EditDevice is not null;
    }

    public bool ShowScanProfileEditor(ScanProfileEditorViewModel editor)
    {
        EditScanProfile?.Invoke(editor);
        return EditScanProfile is not null;
    }

    public bool ShowScanExport(ScanExportViewModel export)
    {
        EditExport?.Invoke(export);
        return EditExport is not null;
    }

    public string? ChooseExportFile(string suggestedName, ScanExportFormat format) => File;

    public void ShowComparison(ScanComparisonViewModel comparison) => Comparison = comparison;

    public void ShowScanner() => ScannerVisits++;

    public void ShowScanProfiles(ScanProfilesViewModel profiles) => throw new NotSupportedException();

    public void ShowScanHistory(ScanHistoryViewModel history) => throw new NotSupportedException();

    public bool ShowExport(ExportViewModel export) => throw new NotSupportedException();

    public bool ShowImport(ImportViewModel import) => throw new NotSupportedException();

    public string? ChooseFileToSave(string suggestedName) => File;

    public string? ChooseFileToOpen() => File;

    public void ShowApply(ChangeRequest? change, Guid? interfaceGuid) => throw new NotSupportedException();

    public Task ReportAsync(OperationResult result, string successMessage)
    {
        Notifications.Add(successMessage);
        return Task.CompletedTask;
    }

    public void OpenFolder(string path) => throw new NotSupportedException();

    public void CopyText(string text) => Copied = text;

    public void Exit() => throw new NotSupportedException();
}

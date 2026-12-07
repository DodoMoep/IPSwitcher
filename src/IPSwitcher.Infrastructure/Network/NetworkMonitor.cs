using System.Net.NetworkInformation;
using System.Text.Json;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Serialization;
using Microsoft.Extensions.Logging;

namespace IPSwitcher.Infrastructure.Network;

/// <summary>
/// Refreshes on address change events. Windows raises none for renamed, disabled or unplugged adapters without an
/// address, so a slow poll complements them.
/// </summary>
public sealed class NetworkMonitor : INetworkMonitor, IDisposable
{
    private static readonly TimeSpan _pollInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan _eventDelay = TimeSpan.FromMilliseconds(400);

    private readonly INetworkReader _reader;
    private readonly ILogger<NetworkMonitor> _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly Timer _timer;
    private string _fingerprint = string.Empty;

    public NetworkMonitor(INetworkReader reader, ILogger<NetworkMonitor> logger)
    {
        _reader = reader;
        _logger = logger;
        _timer = new Timer(OnTimer);
    }

    public event EventHandler? Changed;

    public IReadOnlyList<NetworkAdapterInfo> Adapters { get; private set; } = [];

    public void Start()
    {
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        _timer.Change(_pollInterval, _pollInterval);
    }

    public async Task RefreshAsync()
    {
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            var adapters = await _reader.GetAdaptersAsync().ConfigureAwait(false);
            var fingerprint = GetFingerprint(adapters);
            if (fingerprint == _fingerprint)
            {
                return;
            }

            _fingerprint = fingerprint;
            Adapters = adapters;
        }
        finally
        {
            _lock.Release();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        _timer.Dispose();
    }

    /// <summary>The records contain lists and a timestamp, so their own equality does not help here.</summary>
    private static string GetFingerprint(IReadOnlyList<NetworkAdapterInfo> adapters) =>
        JsonSerializer.Serialize(
            adapters.Select(a => a with { Configuration = a.Configuration is { } c ? c with { CapturedAt = default } : null }),
            JsonDefaults.Strict);

    /// <summary>Events come in bursts; every further one postpones the refresh a little.</summary>
    private void OnNetworkChanged(object? sender, EventArgs e) => _timer.Change(_eventDelay, _pollInterval);

    private async void OnTimer(object? state)
    {
        // A read that takes longer than the interval must not pile up further ones.
        if (_lock.CurrentCount == 0)
        {
            return;
        }

        try
        {
            await RefreshAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Refreshing the network adapters failed");
        }
    }
}

using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Validation;

namespace IPSwitcher.Core.Profiles;

/// <summary>Keeps the profiles in memory and writes every change through to the store.</summary>
public sealed class ProfileService(IDocumentStore<List<NetworkProfile>> store, TimeProvider timeProvider) : IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IReadOnlyList<NetworkProfile> _profiles = [];

    /// <summary>May be raised on any thread.</summary>
    public event EventHandler? Changed;

    public IReadOnlyList<NetworkProfile> Profiles => _profiles;

    /// <returns>Path of the preserved file if the stored profiles were unreadable.</returns>
    public async Task<string?> LoadAsync()
    {
        var result = await store.LoadAsync().ConfigureAwait(false);
        _profiles = result.Value;
        Changed?.Invoke(this, EventArgs.Empty);
        return result.PreservedCorruptFile;
    }

    /// <summary>Adds the profile, or replaces the one with the same ID.</summary>
    /// <exception cref="ArgumentException">The profile is invalid.</exception>
    public async Task<NetworkProfile> SaveAsync(NetworkProfile profile)
    {
        if (ProfileValidator.Validate(profile).HasErrors())
        {
            throw new ArgumentException("The profile is invalid.", nameof(profile));
        }

        var now = timeProvider.GetUtcNow();
        var saved = profile;
        await UpdateAsync(profiles =>
        {
            var index = profiles.FindIndex(p => p.Id == profile.Id);
            if (index < 0)
            {
                saved = profile with { CreatedAt = now, ModifiedAt = now };
                profiles.Add(saved);
            }
            else
            {
                saved = profile with { CreatedAt = profiles[index].CreatedAt, ModifiedAt = now, LastUsedAt = profiles[index].LastUsedAt };
                profiles[index] = saved;
            }
        }).ConfigureAwait(false);
        return saved;
    }

    public Task DeleteAsync(Guid id) => UpdateAsync(profiles => profiles.RemoveAll(p => p.Id == id));

    public Task MarkUsedAsync(Guid id) => UpdateAsync(profiles =>
    {
        var index = profiles.FindIndex(p => p.Id == id);
        if (index >= 0)
        {
            profiles[index] = profiles[index] with { LastUsedAt = timeProvider.GetUtcNow() };
        }
    });

    public Task<NetworkProfile> DuplicateAsync(NetworkProfile profile) =>
        SaveAsync(profile with { Id = Guid.NewGuid(), Name = GetUniqueName(profile.Name), LastUsedAt = null });

    /// <summary>Returns the name itself if it is free, otherwise "Name (2)", "Name (3)" and so on.</summary>
    public string GetUniqueName(string name)
    {
        var candidate = name;
        for (var number = 2; _profiles.Any(p => p.Name.Equals(candidate, StringComparison.CurrentCultureIgnoreCase)); number++)
        {
            var suffix = $" ({number})";
            candidate = name[..Math.Min(name.Length, ProfileValidator.MaxNameLength - suffix.Length)] + suffix;
        }

        return candidate;
    }

    /// <summary>Creates an unsaved profile that reproduces the given configuration.</summary>
    public NetworkProfile CreateFrom(InterfaceSnapshot snapshot)
    {
        var ipv4 = snapshot.Ipv4;
        var servers = snapshot.Dns.StaticIpv4Servers.Concat(snapshot.Dns.StaticIpv6Servers).ToList();
        var gateway = ipv4.DhcpEnabled ? null : ipv4.Gateways.FirstOrDefault(g => g.NextHop != "0.0.0.0");
        return new NetworkProfile
        {
            Name = GetUniqueName(snapshot.Interface.Name),
            PreferredInterface = snapshot.Interface,
            Ipv4 = new Ipv4Settings
            {
                Mode = ipv4.DhcpEnabled ? Ipv4Mode.Dhcp : Ipv4Mode.Static,
                Addresses = ipv4.DhcpEnabled ? [] : ipv4.StaticAddresses,
                Gateway = gateway?.NextHop,
                InterfaceMetric = ipv4.AutomaticMetric ? MetricSetting.Unchanged : new(MetricMode.Manual, ipv4.InterfaceMetric),
            },
            Dns = new DnsSettings
            {
                Mode = servers.Count == 0 ? DnsMode.Automatic : DnsMode.Manual,
                Servers = servers,
                Suffix = snapshot.Dns.Suffix.Length == 0 ? null : snapshot.Dns.Suffix,
            },
        };
    }

    public void Dispose() => _lock.Dispose();

    private async Task UpdateAsync(Action<List<NetworkProfile>> change)
    {
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            // Work on a copy: if saving fails, memory and file stay consistent.
            var updated = _profiles.ToList();
            change(updated);
            await store.SaveAsync(updated).ConfigureAwait(false);
            _profiles = updated;
        }
        finally
        {
            _lock.Release();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}

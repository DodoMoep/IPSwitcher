using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Validation;

namespace IPSwitcher.Core.Profiles;

public sealed class ProfileService(IDocumentStore<List<NetworkProfile>> store, TimeProvider timeProvider)
    : CachedCollection<NetworkProfile>(store)
{
    public IReadOnlyList<NetworkProfile> Profiles => Items;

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

    public Task MarkUsedAsync(Guid id) => ModifyAsync(id, p => p with { LastUsedAt = timeProvider.GetUtcNow() });

    public Task SetFavoriteAsync(Guid id, bool isFavorite) => ModifyAsync(id, p => p with { IsFavorite = isFavorite });

    public Task<NetworkProfile> DuplicateAsync(NetworkProfile profile) =>
        SaveAsync(profile with { Id = Guid.NewGuid(), Name = GetUniqueName(profile.Name), LastUsedAt = null, IsFavorite = false });

    /// <summary>Returns the name itself if it is free, otherwise "Name (2)", "Name (3)" and so on.</summary>
    public string GetUniqueName(string name) => GetUniqueName(name, Items);

    /// <summary>Creates an unsaved profile that reproduces the given configuration.</summary>
    public NetworkProfile CreateFrom(InterfaceSnapshot snapshot)
    {
        var ipv4 = snapshot.Ipv4;
        var ipv6Addresses = snapshot.Ipv6?.StaticAddresses ?? [];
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
            Ipv6 = ipv6Addresses.Count == 0 ? new Ipv6Settings() : new Ipv6Settings
            {
                Mode = Ipv6Mode.Static,
                Addresses = ipv6Addresses,
                Gateway = snapshot.Ipv6?.StaticGateways?.FirstOrDefault(g => g.NextHop != "::")?.NextHop,
            },
            Dns = new DnsSettings
            {
                Mode = servers.Count == 0 ? DnsMode.Automatic : DnsMode.Manual,
                Servers = servers,
                Suffix = snapshot.Dns.Suffix.Length == 0 ? null : snapshot.Dns.Suffix,
            },
            Routes = [.. snapshot.StaticRoutes.Where(r => r.NextHop is not ("0.0.0.0" or "::"))],
        };
    }

    internal static string GetUniqueName(string name, IReadOnlyCollection<NetworkProfile> existing)
    {
        var candidate = name;
        for (var number = 2; existing.Any(p => p.Name.Equals(candidate, StringComparison.CurrentCultureIgnoreCase)); number++)
        {
            var suffix = $" ({number})";
            candidate = name[..Math.Min(name.Length, ProfileValidator.MaxNameLength - suffix.Length)] + suffix;
        }

        return candidate;
    }

    internal Task ClearCategoryAsync(Guid categoryId) => Items.Any(p => p.CategoryId == categoryId)
        ? UpdateAsync(profiles =>
        {
            for (var i = 0; i < profiles.Count; i++)
            {
                if (profiles[i].CategoryId == categoryId)
                {
                    profiles[i] = profiles[i] with { CategoryId = null };
                }
            }
        })
        : Task.CompletedTask;

    /// <summary>For changes that do not count as editing the profile.</summary>
    private Task ModifyAsync(Guid id, Func<NetworkProfile, NetworkProfile> change) => UpdateAsync(profiles =>
    {
        var index = profiles.FindIndex(p => p.Id == id);
        if (index >= 0)
        {
            profiles[index] = change(profiles[index]);
        }
    });
}

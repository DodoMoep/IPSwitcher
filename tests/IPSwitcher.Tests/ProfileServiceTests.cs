using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Profiles;
using IPSwitcher.Core.Validation;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

public sealed class ProfileServiceTests : IDisposable
{
    private readonly MemoryStore _store = new();
    private readonly ManualTime _time = new();
    private readonly ProfileService _service;

    public ProfileServiceTests() => _service = new ProfileService(_store, _time);

    public void Dispose() => _service.Dispose();

    [Fact]
    public async Task Creates_updates_and_deletes()
    {
        var created = await _service.SaveAsync(TestData.Profile());
        Assert.Equal(_time.Now, created.CreatedAt);

        _time.Now = _time.Now.AddHours(1);
        var updated = await _service.SaveAsync(created with { Name = "Renamed", CreatedAt = default });
        Assert.Equal((created.CreatedAt, _time.Now), (updated.CreatedAt, updated.ModifiedAt));
        Assert.Equal("Renamed", Assert.Single(_store.Saved).Name);

        await _service.DeleteAsync(created.Id);
        Assert.Empty(_store.Saved);
        Assert.Empty(_service.Profiles);
    }

    [Fact]
    public async Task Rejects_invalid_profiles()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _service.SaveAsync(TestData.Profile(string.Empty)));
        Assert.Empty(_service.Profiles);
    }

    [Fact]
    public async Task Duplicates_under_a_free_name()
    {
        var original = await _service.SaveAsync(TestData.Profile());
        await _service.MarkUsedAsync(original.Id);
        var first = await _service.DuplicateAsync(_service.Profiles[0]);
        var second = await _service.DuplicateAsync(_service.Profiles[0]);

        Assert.Equal(["Customer A", "Customer A (2)", "Customer A (3)"], _service.Profiles.Select(p => p.Name));
        Assert.Equal(3, new[] { original.Id, first.Id, second.Id }.Distinct().Count());
        Assert.Null(first.LastUsedAt);
    }

    [Fact]
    public async Task Duplicating_a_profile_with_the_longest_name_stays_valid()
    {
        var original = await _service.SaveAsync(TestData.Profile(new string('x', ProfileValidator.MaxNameLength)));
        Assert.Equal(ProfileValidator.MaxNameLength, (await _service.DuplicateAsync(original)).Name.Length);
    }

    [Fact]
    public async Task Memory_stays_unchanged_if_saving_fails()
    {
        await _service.SaveAsync(TestData.Profile());
        _store.Fails = true;
        await Assert.ThrowsAsync<IOException>(() => _service.DeleteAsync(_service.Profiles[0].Id));
        Assert.Single(_service.Profiles);
    }

    [Fact]
    public void Creates_a_profile_from_a_static_configuration()
    {
        var profile = _service.CreateFrom(TestData.StaticSnapshot());

        Assert.False(ProfileValidator.Validate(profile).HasErrors());
        Assert.Equal(Ipv4Mode.Static, profile.Ipv4.Mode);
        Assert.Equal(2, profile.Ipv4.Addresses.Count);
        Assert.Equal("192.168.10.1", profile.Ipv4.Gateway);
        Assert.Equal(new MetricSetting(MetricMode.Manual, 15), profile.Ipv4.InterfaceMetric);
        Assert.Equal(["192.168.10.1", "1.1.1.1"], profile.Dns.Servers);
        Assert.Equal("office.local", profile.Dns.Suffix);
        Assert.Equal(TestData.AdapterId, profile.PreferredInterface?.InterfaceGuid);
    }

    [Fact]
    public void Creates_a_profile_from_dhcp()
    {
        var profile = _service.CreateFrom(TestData.DhcpSnapshot());
        Assert.Equal((Ipv4Mode.Dhcp, DnsMode.Automatic), (profile.Ipv4.Mode, profile.Dns.Mode));
        Assert.False(ProfileValidator.Validate(profile).HasErrors());
    }

    private sealed class MemoryStore : IDocumentStore<List<NetworkProfile>>
    {
        public List<NetworkProfile> Saved { get; private set; } = [];

        public bool Fails { get; set; }

        public Task<LoadResult<List<NetworkProfile>>> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new LoadResult<List<NetworkProfile>>(Saved));

        public Task SaveAsync(List<NetworkProfile> value, CancellationToken cancellationToken = default)
        {
            if (Fails)
            {
                throw new IOException("Disk full");
            }

            Saved = value;
            return Task.CompletedTask;
        }
    }

    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}

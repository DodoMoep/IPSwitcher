using IPSwitcher.Core.Scanning;
using IPSwitcher.Core.Validation;
using IPSwitcher.Infrastructure.Storage;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

public sealed class ScanProfileTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly ScanProfileService _profiles;

    public ScanProfileTests() => _profiles = CreateProfiles();

    public void Dispose()
    {
        _profiles.Dispose();
        _directory.Dispose();
    }

    [Fact]
    public async Task Profiles_survive_a_restart()
    {
        var profile = new ScanProfile
        {
            Name = " Office ",
            Description = "Ground floor",
            IsFavorite = true,
            Configuration = new()
            {
                Interface = TestData.Adapter().Identity,
                SourceAddress = "192.168.1.5",
                Ranges = " 192.168.1.0/24 ",
                Options = new() { ChecksPorts = true, Ports = "80", Parallelism = 9999 },
                PortProfileId = Guid.NewGuid(),
            },
        };
        await _profiles.SaveAsync(profile);
        await _profiles.MarkUsedAsync(profile.Id);
        using var restarted = CreateProfiles();
        await restarted.LoadAsync();
        var loaded = Assert.Single(restarted.Profiles);
        Assert.Equal(("Office", "192.168.1.0/24", ScanOptions.MaxParallelism), (loaded.Name, loaded.Configuration.Ranges, loaded.Configuration.Options.Parallelism));
        Assert.NotNull(loaded.LastUsedAt);

        await restarted.SaveAsync(loaded with { Name = "New", LastUsedAt = null, CreatedAt = default });
        var edited = restarted.Find(profile.Id)!;
        Assert.Equal((loaded.CreatedAt, loaded.LastUsedAt, "New"), (edited.CreatedAt, edited.LastUsedAt, edited.Name));
        await restarted.DeleteAsync(profile.Id);
        Assert.Empty(restarted.Profiles);
        await restarted.MarkUsedAsync(profile.Id);
    }

    [Fact]
    public async Task Invalid_profiles_are_rejected_and_left_out_of_backups()
    {
        ScanProfile[] invalid =
        [
            new() { Name = string.Empty },
            new() { Name = "A", Configuration = new() { Ranges = "x" } },
            new() { Name = "B", Configuration = new() { Options = new() { ChecksPorts = true, Ports = "0" } } },
            new() { Name = "C", Description = new string('x', ProfileValidator.MaxDescriptionLength + 1) },
        ];
        foreach (var profile in invalid)
        {
            await Assert.ThrowsAsync<ArgumentException>(() => _profiles.SaveAsync(profile));
        }

        var valid = new ScanProfile { Name = "Whole subnet" };
        await _profiles.RestoreAsync([.. invalid, valid, valid, valid with { Id = Guid.Empty }]);
        Assert.Equal(valid.Id, Assert.Single(_profiles.Profiles).Id);
        Assert.Equal((ValidationCode.NameInUse, "Whole subnet (2)"), (_profiles.ValidateName("whole SUBNET"), _profiles.GetUniqueName("Whole subnet")));
    }

    [Fact]
    public async Task Notes_follow_the_mac_address()
    {
        const string mac = "00-11-22-33-44-55";
        using var notes = new DeviceNoteService(new JsonDocumentStore<List<DeviceNote>>(_directory.File("notes.json"), () => []), TimeProvider.System);
        var device = ScanHistoryTests.Found("192.168.1.1") with { MacAddress = mac };
        await notes.SetAsync(DeviceKey.Get(device), " Printer ", string.Empty);
        Assert.Equal("Printer", notes.Find(device with { Address = "10.0.0.1" })?.Name);
        Assert.Null(notes.Find(device with { MacAddress = null }));
        await notes.SetAsync("10.0.0.9", "Remote", "x");
        Assert.Equal("Remote", notes.Find(ScanHistoryTests.Found("10.0.0.9"))?.Name);
        await notes.SetAsync(mac, " ", string.Empty);
        Assert.Single(notes.Notes);

        await Assert.ThrowsAsync<ArgumentException>(() => notes.SetAsync("x", "Name", string.Empty));
        await Assert.ThrowsAsync<ArgumentException>(() => notes.SetAsync(mac, new string('x', DeviceNote.MaxNameLength + 1), string.Empty));
        await notes.RestoreAsync([new() { Key = "x", Name = "a" }, new() { Key = mac, Name = "b" }, new() { Key = mac, Name = "c" }]);
        Assert.Equal("b", Assert.Single(notes.Notes).Name);
    }

    private ScanProfileService CreateProfiles() =>
        new(new JsonDocumentStore<List<ScanProfile>>(_directory.File("scan-profiles.json"), () => []), TimeProvider.System);
}

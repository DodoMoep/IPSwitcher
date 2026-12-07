using System.Text.Json.Nodes;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Models;
using IPSwitcher.Infrastructure.Storage;
using IPSwitcher.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;

namespace IPSwitcher.Tests;

public sealed class StorageTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task Profiles_survive_a_round_trip()
    {
        var profile = TestData.Profile("Müller – Büro") with { PreferredInterface = TestData.DhcpSnapshot().Interface };
        await ProfileStore().SaveAsync([profile], Cancel);
        var loaded = Assert.Single((await ProfileStore().LoadAsync(Cancel)).Value);

        Assert.Equivalent(profile, loaded, strict: true);
        var text = await File.ReadAllTextAsync(_directory.File("profiles.json"), Cancel);
        Assert.Contains("\"schemaVersion\": 1", text, StringComparison.Ordinal);
        Assert.Contains("Müller – Büro", text, StringComparison.Ordinal);
        Assert.Contains("\"mode\": \"static\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_missing_file_yields_the_default() => Assert.Empty((await ProfileStore().LoadAsync(Cancel)).Value);

    [Theory]
    [InlineData("")]
    [InlineData("{ \"schemaVersion\": 1, \"data\": [ { \"na")]
    [InlineData("[]")]
    [InlineData("{ \"data\": [] }")]
    [InlineData("{ \"schemaVersion\": \"x\", \"data\": [] }")]
    [InlineData("{ \"schemaVersion\": 1, \"data\": [ { \"ipv4\": { \"mode\": \"bogus\" } } ] }")]
    [InlineData("{ \"schemaVersion\": 1, \"data\": [ { \"ipv4\": null } ] }")]
    public async Task An_unreadable_file_is_preserved(string content)
    {
        var path = _directory.File("profiles.json");
        await File.WriteAllTextAsync(path, content, Cancel);
        var result = await ProfileStore().LoadAsync(Cancel);

        Assert.Empty(result.Value);
        Assert.NotNull(result.PreservedCorruptFile);
        Assert.Equal(content, await File.ReadAllTextAsync(result.PreservedCorruptFile, Cancel));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task A_newer_schema_is_neither_read_nor_touched()
    {
        var path = _directory.File("profiles.json");
        const string content = "{ \"schemaVersion\": 99, \"data\": {} }";
        await File.WriteAllTextAsync(path, content, Cancel);

        await Assert.ThrowsAsync<NewerSchemaException>(() => ProfileStore().LoadAsync(Cancel));
        Assert.Equal(content, await File.ReadAllTextAsync(path, Cancel));
    }

    [Fact]
    public async Task Older_versions_are_migrated_step_by_step()
    {
        var path = _directory.File("settings.json");
        await File.WriteAllTextAsync(path, "{ \"schemaVersion\": 1, \"data\": { \"design\": \"dark\" } }", Cancel);
        var store = new JsonDocumentStore<AppSettings>(path, () => new AppSettings(),
        [
            data => new JsonObject { ["look"] = data["design"]!.DeepClone() },
            data => new JsonObject { ["theme"] = data["look"]!.DeepClone() },
        ]);

        var settings = (await store.LoadAsync(Cancel)).Value;
        Assert.Equal(AppTheme.Dark, settings.Theme);
        await store.SaveAsync(settings, Cancel);
        Assert.Contains("\"schemaVersion\": 3", await File.ReadAllTextAsync(path, Cancel), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_members_are_ignored()
    {
        await File.WriteAllTextAsync(
            _directory.File("profiles.json"), "{ \"schemaVersion\": 1, \"data\": [ { \"name\": \"A\", \"isFavorite\": true } ] }", Cancel);
        Assert.Equal("A", Assert.Single((await ProfileStore().LoadAsync(Cancel)).Value).Name);
    }

    [Fact]
    public async Task A_failed_write_keeps_the_old_content_and_leaves_no_temporary_file()
    {
        var path = _directory.File("profiles.json");
        await ProfileStore().SaveAsync([TestData.Profile("Old")], Cancel);
        await using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await Assert.ThrowsAnyAsync<Exception>(() => ProfileStore().SaveAsync([TestData.Profile("New")], Cancel));
        }

        Assert.Equal("Old", Assert.Single((await ProfileStore().LoadAsync(Cancel)).Value).Name);
        Assert.Single(Directory.GetFiles(_directory.Path));
    }

    [Fact]
    public async Task Backups_are_listed_newest_first_and_limited()
    {
        var store = new BackupStore(_directory.File("backups"), NullLogger<BackupStore>.Instance, maxBackups: 3);
        foreach (var day in new[] { 2, 5, 1, 4, 3 })
        {
            await store.SaveAsync(Backup(day), Cancel);
        }

        await File.WriteAllTextAsync(Path.Combine(_directory.File("backups"), "broken.json"), "{", Cancel);
        var backups = await store.LoadAllAsync(Cancel);

        Assert.Equal([5, 4, 3], backups.Select(b => b.CreatedAt.Day));
        Assert.Equivalent(TestData.StaticSnapshot(), backups[0].Snapshot, strict: true);
        Assert.True(File.Exists(Path.Combine(_directory.File("backups"), "broken.json")));
    }

    private static ConfigurationBackup Backup(int day) => new()
    {
        CreatedAt = new DateTimeOffset(2026, 1, day, 0, 0, 0, TimeSpan.Zero),
        Reason = ChangeReason.ManualChange,
        Snapshot = TestData.StaticSnapshot(),
    };

    private JsonDocumentStore<List<NetworkProfile>> ProfileStore() => new(_directory.File("profiles.json"), () => []);
}

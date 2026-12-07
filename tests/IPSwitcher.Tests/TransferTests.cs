using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Profiles;
using IPSwitcher.Core.Validation;
using IPSwitcher.Infrastructure.Storage;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

public sealed class TransferTests : IDisposable
{
    private readonly ProfileService _profiles = new(new MemoryDocument<List<NetworkProfile>>([]), TimeProvider.System);
    private readonly CategoryService _categories;
    private readonly TransferService _transfer;
    private readonly TemporaryDirectory _directory = new();

    public TransferTests()
    {
        _categories = new CategoryService(new MemoryDocument<List<ProfileCategory>>([]), _profiles);
        _transfer = new TransferService(_profiles, _categories, TimeProvider.System);
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _profiles.Dispose();
        _categories.Dispose();
        _directory.Dispose();
    }

    [Fact]
    public async Task Exports_only_the_categories_in_use_and_no_usage_data()
    {
        var used = await _categories.AddAsync("Customers");
        await _categories.AddAsync("Lab");
        var profile = await _profiles.SaveAsync(TestData.Profile() with { CategoryId = used.Id });
        await _profiles.MarkUsedAsync(profile.Id);

        var package = _transfer.Export(_profiles.Profiles);
        Assert.Equal([used], package.Categories);
        Assert.Null(package.Profiles[0].LastUsedAt);
        Assert.Null(package.Settings);
    }

    [Fact]
    public async Task Survives_a_round_trip_through_a_file()
    {
        var category = await _categories.AddAsync("Customers");
        await _profiles.SaveAsync(TestData.Profile() with { CategoryId = category.Id, Color = ProfileColor.Red, Icon = ProfileIcon.Server, IsFavorite = true });
        var package = _transfer.ExportAll(new AppSettings { Theme = AppTheme.Dark });
        await new PackageFile().WriteAsync(_directory.File("export.json"), package, Cancel);
        Assert.Equivalent(package, await new PackageFile().ReadAsync(_directory.File("export.json"), Cancel), strict: true);
    }

    [Theory]
    [InlineData(ImportConflictMode.Skip, 1, "Original", 0, 0, 1)]
    [InlineData(ImportConflictMode.Overwrite, 1, "Imported", 0, 1, 0)]
    [InlineData(ImportConflictMode.ImportAsNew, 2, "Original", 1, 0, 0)]
    public async Task Treats_existing_profiles_as_chosen(ImportConflictMode mode, int count, string firstName, int added, int overwritten, int skipped)
    {
        var existing = await _profiles.SaveAsync(TestData.Profile("Original"));
        var package = Package(existing with { Name = "Imported" });
        Assert.Equal(1, _transfer.Preview(package).Conflicts);

        Assert.Equal(new ImportSummary(added, overwritten, skipped, 0), await _transfer.ImportAsync(package, mode));
        Assert.Equal((count, firstName), (_profiles.Profiles.Count, _profiles.Profiles[0].Name));
        Assert.Equal(count, _profiles.Profiles.Select(p => p.Id).Distinct().Count());
    }

    [Fact]
    public async Task Gives_new_profiles_a_free_name()
    {
        await _profiles.SaveAsync(TestData.Profile());
        await _transfer.ImportAsync(Package(TestData.Profile()), ImportConflictMode.Skip);
        Assert.Equal(["Customer A", "Customer A (2)"], _profiles.Profiles.Select(p => p.Name));
    }

    [Fact]
    public async Task Leaves_out_invalid_profiles()
    {
        var duplicate = TestData.Profile("First");
        var package = Package(
            duplicate,
            duplicate with { Name = "Same ID" },
            TestData.Profile(string.Empty),
            TestData.Profile("No ID") with { Id = Guid.Empty },
            TestData.Profile("Bad address") with { Ipv4 = new Ipv4Settings { Mode = Ipv4Mode.Static, Addresses = [new("1.2.3.4; calc", 24)] } });
        Assert.Equal(4, _transfer.Preview(package).Invalid);
        Assert.Equal(new ImportSummary(1, 0, 0, 4), await _transfer.ImportAsync(package, ImportConflictMode.Overwrite));
    }

    [Fact]
    public async Task Reuses_a_category_with_the_same_name()
    {
        var existing = await _categories.AddAsync("Customers");
        var foreign = new ProfileCategory { Name = "customers" };
        await _transfer.ImportAsync(
            Package(TestData.Profile("A") with { CategoryId = foreign.Id }, TestData.Profile("B") with { CategoryId = Guid.NewGuid() }) with { Categories = [foreign] },
            ImportConflictMode.Skip);
        Assert.Equal([existing], _categories.Categories);
        Assert.Equal([existing.Id, null], _profiles.Profiles.Select(p => p.CategoryId));
    }

    [Fact]
    public async Task A_complete_backup_replaces_everything()
    {
        var category = await _categories.AddAsync("Customers");
        await _profiles.SaveAsync(TestData.Profile("Kept") with { CategoryId = category.Id });
        var backup = _transfer.ExportAll(new AppSettings());
        await _categories.AddAsync("Later");
        await _profiles.SaveAsync(TestData.Profile("Later"));

        await _transfer.RestoreAllAsync(backup);
        Assert.Equal([category], _categories.Categories);
        Assert.Equal(("Kept", category.Id), (Assert.Single(_profiles.Profiles).Name, _profiles.Profiles[0].CategoryId));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{ \"schemaVersion\": 1, \"data\": [] }")]
    [InlineData("{ \"schemaVersion\": 1, \"data\": { \"profiles\": [] } }")]
    [InlineData("{ \"schemaVersion\": 1, \"data\": { \"kind\": \"Other\", \"profiles\": [] } }")]
    [InlineData("{ \"schemaVersion\": 1, \"data\": { \"kind\": \"IPSwitcher.Export\", \"profiles\": null } }")]
    public async Task Rejects_other_files_and_leaves_them_alone(string content)
    {
        var path = _directory.File("file.json");
        await File.WriteAllTextAsync(path, content, Cancel);
        await Assert.ThrowsAsync<InvalidDataException>(() => new PackageFile().ReadAsync(path, Cancel));
        Assert.Equal(content, await File.ReadAllTextAsync(path, Cancel));
    }

    [Fact]
    public async Task Recognizes_files_from_a_newer_version()
    {
        var path = _directory.File("file.json");
        await File.WriteAllTextAsync(path, "{ \"schemaVersion\": 2, \"data\": {} }", Cancel);
        await Assert.ThrowsAsync<NewerSchemaException>(() => new PackageFile().ReadAsync(path, Cancel));
    }

    [Fact]
    public async Task Deleting_a_category_keeps_its_profiles()
    {
        var category = await _categories.AddAsync("Customers");
        await _profiles.SaveAsync(TestData.Profile() with { CategoryId = category.Id });
        await _categories.DeleteAsync(category.Id);
        Assert.Empty(_categories.Categories);
        Assert.Null(Assert.Single(_profiles.Profiles).CategoryId);
    }

    [Fact]
    public async Task Category_names_are_unique()
    {
        var category = await _categories.AddAsync(" Customers ");
        Assert.Equal("Customers", category.Name);
        Assert.Equal(ValidationCode.NameInUse, _categories.ValidateName("CUSTOMERS"));
        Assert.Null(_categories.ValidateName("CUSTOMERS", category.Id));
        Assert.Equal(ValidationCode.NameRequired, _categories.ValidateName(" "));
        await Assert.ThrowsAsync<ArgumentException>(() => _categories.AddAsync("customers"));
        await _categories.RenameAsync(category.Id, "Clients");
        Assert.Equal("Clients", _categories.GetName(category.Id));
    }

    private static ExportPackage Package(params NetworkProfile[] profiles) => new() { Kind = ExportPackage.ExpectedKind, Profiles = profiles };
}

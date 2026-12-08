using IPSwitcher.Core.Models;
using IPSwitcher.Core.Scanning;
using IPSwitcher.Core.Validation;
using IPSwitcher.Infrastructure.Storage;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

public sealed class PortProfileTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly PortProfileService _profiles;

    public PortProfileTests() => _profiles = Create();

    private string StorePath => _directory.File("port-profiles.json");

    public void Dispose()
    {
        _profiles.Dispose();
        _directory.Dispose();
    }

    [Fact]
    public void Built_in_profiles_are_valid_and_distinct()
    {
        Assert.Equal(Enum.GetValues<BuiltInPortProfile>(), PortProfileService.BuiltIn.Keys.Order());
        Assert.Equal(PortProfileService.BuiltIn.Count, PortProfileService.BuiltIn.Values.Select(p => p.Id).Distinct().Count());
        Assert.All(PortProfileService.BuiltIn.Values, p =>
        {
            Assert.True(PortList.TryParse(p.Ports, out var ports, out _));
            Assert.Equal(p.Ports, PortList.Format(ports));
        });

        // The ID is stored in the settings of the users.
        Assert.Equal(Guid.Parse("1b5c4e10-7a52-4d0e-9c11-000000000001"), PortProfileService.BuiltIn[BuiltInPortProfile.Standard].Id);
    }

    [Fact]
    public async Task Profiles_survive_a_restart()
    {
        var profile = new PortProfile { Name = " Own ", Ports = "443,80", IsFavorite = true };
        await _profiles.SaveAsync(profile);
        using var restarted = Create();
        Assert.Null(await restarted.LoadAsync());
        Assert.Equal(profile with { Name = "Own", Ports = "80, 443" }, Assert.Single(restarted.Own));

        await restarted.SaveAsync(restarted.Own[0] with { Ports = "22" });
        Assert.Equal("22", Assert.Single(restarted.Own).Ports);
        await restarted.DeleteAsync(profile.Id);
        Assert.Empty(restarted.Own);
    }

    [Fact]
    public async Task Invalid_profiles_are_not_saved()
    {
        await _profiles.SaveAsync(new PortProfile { Name = "Own", Ports = "1" });
        Assert.Equal(ValidationCode.NameInUse, _profiles.ValidateName(" own "));
        Assert.Null(_profiles.ValidateName("own", _profiles.Own[0].Id));
        Assert.Equal(ValidationCode.NameRequired, _profiles.ValidateName(" "));
        Assert.Equal(ValidationCode.NameTooLong, _profiles.ValidateName(new string('x', ProfileValidator.MaxNameLength + 1)));
        await Assert.ThrowsAsync<ArgumentException>(() => _profiles.SaveAsync(new PortProfile { Name = "OWN", Ports = "2" }));
        await Assert.ThrowsAsync<ArgumentException>(() => _profiles.SaveAsync(new PortProfile { Name = "Other", Ports = "0" }));
        Assert.Equal("Own (2)", _profiles.GetUniqueName("Own"));
    }

    [Fact]
    public async Task Import_adds_but_never_replaces()
    {
        var existing = new PortProfile { Name = "Own", Ports = "1" };
        await _profiles.SaveAsync(existing);
        var builtIn = PortProfileService.BuiltIn[BuiltInPortProfile.Standard];
        var (added, skipped) = await _profiles.ImportAsync(
        [
            existing,
            existing with { Ports = "2" },
            builtIn with { Name = "Copy" },
            new PortProfile { Id = Guid.Empty, Name = new string('x', ProfileValidator.MaxNameLength), Ports = "5" },
            new PortProfile { Name = "Broken", Ports = "70000" },
            new PortProfile { Name = "Control\u001b", Ports = "1" },
            new PortProfile { Name = string.Empty, Ports = "1" },
        ]);
        Assert.Equal((3, 4), (added, skipped));
        Assert.Equal(["Own", "Own (2)", "Copy"], _profiles.Own.Take(3).Select(p => p.Name));
        Assert.Equal(existing, _profiles.Own[0]);
        Assert.Equal(4, _profiles.Own.Select(p => p.Id).Append(builtIn.Id).Except([Guid.Empty, builtIn.Id]).Count());
    }

    [Fact]
    public async Task Profiles_can_be_exchanged_as_a_file()
    {
        var file = _directory.File("export.json");
        var profile = new PortProfile { Name = "Büro", Ports = "80, 8000-8100" };
        await new PackageFile().WriteAsync(file, new ExportPackage { Kind = ExportPackage.ExpectedKind, PortProfiles = [profile] }, TestContext.Current.CancellationToken);
        var package = await new PackageFile().ReadAsync(file, TestContext.Current.CancellationToken);
        Assert.Equal(profile, Assert.Single(package.PortProfiles));
        Assert.Empty(package.Profiles);
    }

    private PortProfileService Create() => new(new JsonDocumentStore<List<PortProfile>>(StorePath, () => []));
}

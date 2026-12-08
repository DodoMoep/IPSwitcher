using IPSwitcher.App.ViewModels;
using IPSwitcher.Core.Scanning;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

public sealed class PortSelectionTests : IDisposable
{
    private readonly ScannerFixture _fixture = new(TestData.OtherAdapter("192.168.1.5", 30));

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public void Starts_with_the_standard_profile_but_switched_off()
    {
        var ports = _fixture.Create().Ports;
        Assert.Equal((false, "22, 80, 443, 445, 3389", 5), (ports.IsEnabled, ports.Text, ports.Count));
        Assert.Equal(PortProfileService.BuiltIn[BuiltInPortProfile.Standard].Id, ports.Profile?.Value?.Id);
        Assert.Equal(1 + PortProfileService.BuiltIn.Count, ports.Profiles.Count);
    }

    [Fact]
    public void Typing_and_choosing_a_profile_stay_consistent()
    {
        var ports = _fixture.Create().Ports;
        var voip = ports.Profiles.Single(p => p.Value?.Ports == "5060, 5061");
        ports.Profile = voip;
        Assert.Equal("5060, 5061", ports.Text);
        ports.Text = "5060";
        Assert.Null(ports.Profile!.Value);
        Assert.Equal("5060", ports.Text);
        ports.Profile = voip;
        Assert.Equal("5060, 5061", ports.Text);
    }

    [Fact]
    public async Task The_choice_is_remembered()
    {
        var scanner = _fixture.Create();
        scanner.Ports.IsEnabled = true;
        scanner.Ports.Profile = scanner.Ports.Profiles.Single(p => p.Value?.Ports == "5060, 5061");
        await scanner.StartCommand.ExecuteAsync(null);
        var restarted = _fixture.Create().Ports;
        Assert.Equal((true, "5060, 5061"), (restarted.IsEnabled, restarted.Profile?.Value?.Ports));

        scanner.Ports.Text = "7";
        await scanner.StartCommand.ExecuteAsync(null);
        restarted = _fixture.Create().Ports;
        Assert.Equal(("7", null), (restarted.Text, restarted.Profile?.Value));
    }

    [Fact]
    public async Task Own_profiles_can_be_saved_edited_and_deleted()
    {
        var scanner = _fixture.Create();
        var ports = scanner.Ports;
        ports.Text = "x";
        Assert.False(ports.SaveAsProfileCommand.CanExecute(null));
        ports.Text = "81,80";
        _fixture.Ui.EditPortProfile = e => e.Name = "Own";
        await ports.SaveAsProfileCommand.ExecuteAsync(null);
        Assert.Equal(("Own", "80, 81"), (ports.Profile?.Value?.Name, ports.Text));

        var manager = _fixture.CreatePortProfiles();
        _fixture.Ui.EditPortProfile = e => e.Ports = "90";
        await manager.EditCommand.ExecuteAsync(manager.Profiles[0]);
        Assert.Equal(("Own", "90"), (ports.Profile?.Value?.Name, ports.Text));

        await manager.DuplicateCommand.ExecuteAsync(manager.Profiles[0]);
        await manager.ToggleFavoriteCommand.ExecuteAsync(manager.Profiles.Single(p => p.Name == "Own (2)"));
        Assert.Equal(["Own (2)", "Own"], manager.Profiles.Where(p => p.IsOwn).Select(p => p.Name));
        Assert.Equal("★ Own (2)", ports.Profiles[1].Text);

        await manager.DeleteCommand.ExecuteAsync(manager.Profiles.Single(p => p.Name == "Own"));
        Assert.Equal(("90", null), (ports.Text, ports.Profile?.Value));
    }

    [Fact]
    public async Task A_cancelled_editor_changes_nothing()
    {
        var manager = _fixture.CreatePortProfiles();
        await manager.NewCommand.ExecuteAsync(null);
        Assert.Empty(_fixture.PortProfiles.Own);
    }

    [Fact]
    public async Task Built_in_profiles_can_be_duplicated_exported_and_imported()
    {
        using var directory = new TemporaryDirectory();
        var manager = _fixture.CreatePortProfiles();
        await manager.DuplicateCommand.ExecuteAsync(manager.Profiles[0]);
        _fixture.Ui.File = directory.File("ports.json");
        await manager.ExportCommand.ExecuteAsync(null);
        await manager.DeleteCommand.ExecuteAsync(manager.Profiles[0]);
        Assert.Empty(_fixture.PortProfiles.Own);
        await manager.ImportCommand.ExecuteAsync(null);
        Assert.Equal("22, 80, 443, 445, 3389", Assert.Single(_fixture.PortProfiles.Own).Ports);
        Assert.Equal(2, _fixture.Ui.Notifications.Count);

        await File.WriteAllTextAsync(_fixture.Ui.File, "{}", TestContext.Current.CancellationToken);
        await manager.ImportCommand.ExecuteAsync(null);
        Assert.Single(_fixture.Ui.Errors);
    }

    [Fact]
    public void The_editor_explains_invalid_input()
    {
        var editor = new PortProfileEditorViewModel(_fixture.PortProfiles, new PortProfile(), "Title");
        Assert.False(editor.IsValid);
        editor.Name = "A";
        editor.Ports = "0";
        Assert.Equal((string.Empty, false), (editor.NameError, editor.PortsError.Length == 0));
        editor.Ports = "1";
        Assert.True(editor.IsValid);
    }
}

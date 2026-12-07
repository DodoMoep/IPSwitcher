using IPSwitcher.Infrastructure.Windows;
using Microsoft.Win32;

namespace IPSwitcher.Tests;

/// <summary>Uses a key of its own; the real autostart of the machine is not touched.</summary>
public sealed class AutoStartTests : IDisposable
{
    private readonly string _key = $@"Software\IPSwitcher.Tests-{Guid.NewGuid():N}";

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_key, throwOnMissingSubKey: false);

    [Fact]
    public void Can_be_switched_on_and_off()
    {
        var autoStart = new AutoStart("IPSwitcher", "\"C:\\Program Files\\IPSwitcher\\IPSwitcher.exe\" --tray", _key);
        Assert.False(autoStart.IsEnabled);
        autoStart.IsEnabled = true;
        Assert.True(autoStart.IsEnabled);
        Assert.False(new AutoStart("IPSwitcher", "\"D:\\Other\\IPSwitcher.exe\" --tray", _key).IsEnabled);
        autoStart.IsEnabled = false;
        Assert.False(autoStart.IsEnabled);
        autoStart.IsEnabled = false;
    }
}

using Microsoft.Win32;

namespace IPSwitcher.Infrastructure.Windows;

/// <summary>Starts the app with Windows for the current user. The registry is the only place this is stored.</summary>
/// <param name="runKey">Only tests use a different key.</param>
public sealed class AutoStart(string valueName, string command, string runKey = AutoStart.RunKey)
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(runKey);

            // An entry for a copy of the app in another folder does not count.
            return string.Equals(key?.GetValue(valueName) as string, command, StringComparison.OrdinalIgnoreCase);
        }

        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(runKey);
            if (value)
            {
                key.SetValue(valueName, command);
            }
            else
            {
                key.DeleteValue(valueName, throwOnMissingValue: false);
            }
        }
    }
}

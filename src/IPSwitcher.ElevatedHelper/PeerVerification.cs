using System.Diagnostics;

namespace IPSwitcher.ElevatedHelper;

internal static class PeerVerification
{
    private const string AppFileName = "IPSwitcher.exe";

    /// <summary>The pipe must belong to the process that started the helper, and that must be the app next to it.</summary>
    public static bool IsTrustedApp(int pipeProcessId, int expectedProcessId)
    {
        if (pipeProcessId != expectedProcessId)
        {
            return false;
        }

        using var process = Process.GetProcessById(pipeProcessId);
        var expectedPath = Path.Combine(AppContext.BaseDirectory, AppFileName);
        return string.Equals(process.MainModule?.FileName, expectedPath, StringComparison.OrdinalIgnoreCase);
    }
}

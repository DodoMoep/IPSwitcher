using System.Security.Principal;

namespace IPSwitcher.IntegrationTests;

/// <summary>
/// Protects real systems from the tests that change the network configuration. All conditions must be set up
/// deliberately; see docs/NETWORK_CONFIGURATION.md. Do not weaken this check.
/// </summary>
internal static class ChangeGuard
{
    /// <summary>Tests that change the interface or depend on it must not run at the same time.</summary>
    public const string Collection = "Interface";

    public static Guid GetInterfaceOrSkip()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("IPSWITCHER_ALLOW_NETWORK_CHANGES") == "1",
            "Changes the network configuration. Runs only in a dedicated test environment.");
        Assert.SkipUnless(
            Guid.TryParse(Environment.GetEnvironmentVariable("IPSWITCHER_TEST_INTERFACE"), out var id),
            "IPSWITCHER_TEST_INTERFACE does not contain an interface GUID.");
        using var identity = WindowsIdentity.GetCurrent();
        Assert.SkipUnless(new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator), "Administrator rights are required.");
        return id;
    }
}

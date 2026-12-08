using System.Collections;
using System.Globalization;
using System.Text.RegularExpressions;
using IPSwitcher.App.Localization;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Diagnostics;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Profiles;
using IPSwitcher.Core.Scanning;
using IPSwitcher.Core.Validation;

namespace IPSwitcher.Tests;

public partial class LocalizationTests
{
    private static readonly Dictionary<string, string> _english = Load(CultureInfo.InvariantCulture);
    private static readonly Dictionary<string, string> _german = Load(CultureInfo.GetCultureInfo("de"));

    [Fact]
    public void Both_languages_have_the_same_keys() => Assert.Equal(_english.Keys.Order(), _german.Keys.Order());

    [Fact]
    public void Both_languages_use_the_same_placeholders() =>
        Assert.All(_english, entry => Assert.Equal(Placeholders(entry.Value), Placeholders(_german[entry.Key])));

    [Theory]
    [InlineData(typeof(AdapterStatus))]
    [InlineData(typeof(AppLanguage))]
    [InlineData(typeof(AppTheme))]
    [InlineData(typeof(ApplyMode))]
    [InlineData(typeof(AddressPreference))]
    [InlineData(typeof(DnsResponseCode))]
    [InlineData(typeof(NeighborState))]
    [InlineData(typeof(PingStatus))]
    [InlineData(typeof(PortStatus))]
    [InlineData(typeof(HostStatus))]
    [InlineData(typeof(DetectionMethod))]
    [InlineData(typeof(ScanEnd))]
    [InlineData(typeof(BuiltInPortProfile))]
    [InlineData(typeof(DeviceChangeKind))]
    [InlineData(typeof(ScanExportFormat))]
    [InlineData(typeof(IPSwitcher.App.ViewModels.ScanExportScope))]
    [InlineData(typeof(IPSwitcher.App.ViewModels.ScanFilter))]
    [InlineData(typeof(ConfirmationMode))]
    [InlineData(typeof(ImportConflictMode))]
    [InlineData(typeof(Ipv6Mode))]
    [InlineData(typeof(ProfileColor))]
    [InlineData(typeof(ProfileIcon))]
    [InlineData(typeof(ProfileSort))]
    [InlineData(typeof(ChangeReason))]
    [InlineData(typeof(ConflictCode))]
    [InlineData(typeof(DnsMode))]
    [InlineData(typeof(Ipv4Mode))]
    [InlineData(typeof(MetricMode))]
    [InlineData(typeof(OperationErrorCode))]
    [InlineData(typeof(OperationStatus))]
    [InlineData(typeof(OperationWarningCode))]
    [InlineData(typeof(ValidationCode))]
    public void Every_code_has_a_text(Type enumType) =>
        Assert.All(Enum.GetNames(enumType), name => Assert.Contains($"{enumType.Name}_{name}", _english.Keys));

    [Fact]
    public void Every_status_has_a_text_in_the_history() =>
        Assert.All(Enum.GetNames<OperationStatus>(), name => Assert.Contains($"History_{name}", _english.Keys));

    /// <summary>A missing key would only show up when the window is opened.</summary>
    [Fact]
    public void Every_key_used_in_xaml_and_code_exists()
    {
        var source = Path.Combine(FindRepository(), "src", "IPSwitcher.App");
        var keys = Directory.EnumerateFiles(source, "*.*", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && Path.GetExtension(f) is ".xaml" or ".cs")
            .SelectMany(f => KeyPattern().Matches(File.ReadAllText(f)))
            .Select(m => m.Groups[1].Value)
            .ToHashSet();
        Assert.True(keys.Count > 100);
        Assert.Empty(keys.Except(_english.Keys));
    }

    [Fact]
    public void Every_kind_of_step_has_a_text()
    {
        var steps = new ConfigurationStep[]
        {
            new SetDhcpStep(true), new SetDhcpStep(false),
            new AddGatewayStep(new("1.1.1.1")), new RemoveGatewayStep(new("1.1.1.1")),
            new AddAddressStep(new("1.1.1.1", 8)), new RemoveAddressStep(new("1.1.1.1", 8)),
            new AddRouteStep(new("10.0.0.0/8", "1.1.1.1", 1)), new RemoveRouteStep(new("10.0.0.0/8", "1.1.1.1", 1)),
            new AddRouteStep(new("10.0.0.0/8", "1.1.1.1", 1) { Persistent = false }),
            new SetInterfaceMetricStep(null), new SetInterfaceMetricStep(1),
            new SetDnsServersStep(false, string.Empty), new SetDnsServersStep(true, "::1"),
            new SetDnsSuffixStep(string.Empty), new SetDnsSuffixStep("a"),
            new SetDnsRegistrationStep(true), new SetDnsRegistrationStep(false),
        };
        Assert.Equal(steps.Length, steps.Select(Describe.Step).Distinct().Count());
        var known = typeof(ConfigurationStep).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(ConfigurationStep)));
        Assert.Equal(known.ToHashSet(), steps.Select(s => s.GetType()).ToHashSet());
    }

    [Theory]
    [InlineData(AppLanguage.German, "Speichern")]
    [InlineData(AppLanguage.English, "Save")]
    public async Task The_chosen_language_outlives_the_async_method_that_set_it(AppLanguage language, string expected)
    {
        try
        {
            await SetAsync();
            Assert.Equal(expected, Loc.Get("Common_Save"));
        }
        finally
        {
            Loc.SetLanguage(AppLanguage.System);
        }

        async Task SetAsync()
        {
            await Task.Yield();
            Loc.SetLanguage(language);
        }
    }

    private static Dictionary<string, string> Load(CultureInfo culture) =>
        Loc.Resources.GetResourceSet(culture, createIfNotExists: true, tryParents: false)!
            .Cast<DictionaryEntry>()
            .ToDictionary(e => (string)e.Key, e => (string)e.Value!);

    private static string FindRepository()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "IPSwitcher.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("The repository was not found.");
    }

    [GeneratedRegex("""(?:l:Loc |Loc\.(?:Get|Format)\(\s*")(\w+)""")]
    private static partial Regex KeyPattern();

    private static IEnumerable<string> Placeholders(string text) => PlaceholderPattern().Matches(text).Select(m => m.Value).Order();

    [GeneratedRegex(@"\{\d\}")]
    private static partial Regex PlaceholderPattern();
}

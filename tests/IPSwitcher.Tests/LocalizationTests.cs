using System.Collections;
using System.Globalization;
using System.Text.RegularExpressions;
using IPSwitcher.App.Localization;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Models;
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
    public void Every_kind_of_step_has_a_text()
    {
        var steps = new ConfigurationStep[]
        {
            new SetDhcpStep(true), new SetDhcpStep(false),
            new AddGatewayStep(new("1.1.1.1")), new RemoveGatewayStep(new("1.1.1.1")),
            new AddAddressStep(new("1.1.1.1", 8)), new RemoveAddressStep(new("1.1.1.1", 8)),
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

    private static IEnumerable<string> Placeholders(string text) => PlaceholderPattern().Matches(text).Select(m => m.Value).Order();

    [GeneratedRegex(@"\{\d\}")]
    private static partial Regex PlaceholderPattern();
}

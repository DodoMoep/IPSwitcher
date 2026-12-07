using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Localization;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Net;
using IPSwitcher.Core.Validation;

namespace IPSwitcher.App.ViewModels;

/// <summary>A line in the address or DNS server list.</summary>
public sealed partial class EditorRow(Action changed) : ObservableObject
{
    [ObservableProperty]
    public partial string Address { get; set; } = string.Empty;

    /// <summary>Prefix length or subnet mask; unused for DNS servers.</summary>
    [ObservableProperty]
    public partial string Prefix { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Error { get; set; } = string.Empty;

    /// <summary>Not editable, but must survive editing.</summary>
    public bool SkipAsSource { get; init; }

    partial void OnAddressChanged(string value)
    {
        // Allows pasting "192.168.1.10/24" into the address field.
        if (Prefix.Length > 0 && value.Split('/') is [var address, { Length: > 0 } prefix])
        {
            Address = address.Trim();
            Prefix = prefix.Trim();
        }

        changed();
    }

    partial void OnPrefixChanged(string value) => changed();
}

/// <summary>Edits a profile, or the configuration of an adapter without saving it as a profile.</summary>
public sealed partial class ProfileEditorViewModel : ObservableObject
{
    private readonly NetworkProfile _original;
    private readonly bool _initialized;
    private bool _edited;

    private ProfileEditorViewModel(NetworkProfile profile, string title, string acceptText, bool isProfile, IReadOnlyList<NetworkAdapterInfo> adapters)
    {
        _original = profile;
        Title = title;
        AcceptText = acceptText;
        IsProfile = isProfile;

        Name = profile.Name;
        Description = profile.Description;
        PreferredOptions = CreatePreferredOptions(profile.PreferredInterface, adapters);
        Preferred = PreferredOptions.First(o => o.Value?.InterfaceGuid == profile.PreferredInterface?.InterfaceGuid);

        Ipv4Mode = profile.Ipv4.Mode;
        foreach (var address in profile.Ipv4.Addresses)
        {
            Addresses.Add(new EditorRow(Validate)
            {
                Address = address.Address,
                Prefix = address.PrefixLength.ToString(CultureInfo.InvariantCulture),
                SkipAsSource = address.SkipAsSource,
            });
        }

        Gateway = profile.Ipv4.Gateway ?? string.Empty;
        GatewayMetric = FormatNumber(profile.Ipv4.GatewayMetric);
        MetricMode = profile.Ipv4.InterfaceMetric.Mode;
        InterfaceMetric = FormatNumber(profile.Ipv4.InterfaceMetric.Value);

        DnsMode = profile.Dns.Mode;
        foreach (var server in profile.Dns.Servers)
        {
            DnsServers.Add(new EditorRow(Validate) { Address = server });
        }

        SetSuffix = profile.Dns.Suffix is not null;
        Suffix = profile.Dns.Suffix ?? string.Empty;
        Registration = RegistrationOptions.First(o => o.Value == profile.Dns.RegisterAddresses);

        EnsureRows();
        _initialized = true;
        UpdateIssues();
    }

    public string Title { get; }

    public string AcceptText { get; }

    /// <summary>False while editing an adapter directly; then there is no name or preferred interface.</summary>
    public bool IsProfile { get; }

    public IReadOnlyList<Option<Ipv4Mode>> Ipv4Modes { get; } = Options.Of<Ipv4Mode>();

    public IReadOnlyList<Option<DnsMode>> DnsModes { get; } = Options.Of<DnsMode>();

    public IReadOnlyList<Option<MetricMode>> MetricModes { get; } = Options.Of<MetricMode>();

    public IReadOnlyList<Option<InterfaceIdentity?>> PreferredOptions { get; }

    public IReadOnlyList<Option<bool?>> RegistrationOptions { get; } =
    [
        new(null, Loc.Get("Option_Unchanged")),
        new(true, Loc.Get("Option_Enabled")),
        new(false, Loc.Get("Option_Disabled")),
    ];

    public ObservableCollection<EditorRow> Addresses { get; } = [];

    public ObservableCollection<EditorRow> DnsServers { get; } = [];

    [ObservableProperty]
    public partial string Name { get; set; }

    [ObservableProperty]
    public partial string Description { get; set; }

    [ObservableProperty]
    public partial Option<InterfaceIdentity?> Preferred { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStatic))]
    public partial Ipv4Mode Ipv4Mode { get; set; }

    [ObservableProperty]
    public partial string Gateway { get; set; }

    [ObservableProperty]
    public partial string GatewayMetric { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsManualMetric))]
    public partial MetricMode MetricMode { get; set; }

    [ObservableProperty]
    public partial string InterfaceMetric { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsManualDns))]
    public partial DnsMode DnsMode { get; set; }

    [ObservableProperty]
    public partial bool SetSuffix { get; set; }

    [ObservableProperty]
    public partial string Suffix { get; set; }

    [ObservableProperty]
    public partial Option<bool?> Registration { get; set; }

    public bool IsStatic => Ipv4Mode == Ipv4Mode.Static;

    public bool IsManualDns => DnsMode == DnsMode.Manual;

    public bool IsManualMetric => MetricMode == MetricMode.Manual;

    [ObservableProperty]
    public partial string NameError { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string AddressesError { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string GatewayError { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string GatewayMetricError { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string InterfaceMetricError { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string DnsServersError { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string SuffixError { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string GeneralWarning { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanAccept { get; private set; }

    public static ProfileEditorViewModel ForProfile(NetworkProfile profile, bool isNew, IReadOnlyList<NetworkAdapterInfo> adapters) =>
        new(profile, Loc.Get(isNew ? "Editor_NewTitle" : "Editor_EditTitle"), Loc.Get("Common_Save"), isProfile: true, adapters);

    /// <param name="current">The present configuration in the form of a profile.</param>
    public static ProfileEditorViewModel ForAdapter(NetworkProfile current) =>
        new(current, Loc.Format("Editor_DirectTitle", current.PreferredInterface?.Name), Loc.Get("Editor_Continue"), isProfile: false, []);

    /// <summary>Starting point for new profiles: a static address is what most profiles are for.</summary>
    public static NetworkProfile CreateTemplate() => new() { Ipv4 = new Ipv4Settings { Mode = Ipv4Mode.Static } };

    /// <summary>Values that cannot be parsed are passed on in a form that validation rejects.</summary>
    public NetworkProfile ToProfile() => _original with
    {
        Name = Name.Trim(),
        Description = Description.Trim(),
        PreferredInterface = Preferred.Value,
        Ipv4 = new Ipv4Settings
        {
            Mode = Ipv4Mode,
            Addresses = !IsStatic ? [] : [.. Addresses.Select(row => new Ipv4AddressEntry(
                row.Address.Trim(), Ipv4.TryParsePrefix(row.Prefix, out var prefix) ? prefix : -1)
            {
                SkipAsSource = row.SkipAsSource,
            })],
            Gateway = IsStatic && !string.IsNullOrWhiteSpace(Gateway) ? Gateway.Trim() : null,
            GatewayMetric = IsStatic && !string.IsNullOrWhiteSpace(Gateway) ? ParseNumber(GatewayMetric) : null,
            InterfaceMetric = new MetricSetting(MetricMode, IsManualMetric ? ParseNumber(InterfaceMetric) : null),
        },
        Dns = new DnsSettings
        {
            Mode = DnsMode,
            Servers = IsManualDns ? [.. DnsServers.Select(row => row.Address.Trim())] : [],
            Suffix = SetSuffix ? Suffix.Trim() : null,
            RegisterAddresses = Registration.Value,
        },
    };

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        switch (e.PropertyName)
        {
            case nameof(Ipv4Mode) or nameof(DnsMode) when _initialized:
                EnsureRows();
                Validate();
                break;
            case nameof(Name) or nameof(Gateway) or nameof(GatewayMetric) or nameof(MetricMode) or nameof(InterfaceMetric)
                or nameof(SetSuffix) or nameof(Suffix) or nameof(Registration):
                Validate();
                break;
        }
    }

    private static IReadOnlyList<Option<InterfaceIdentity?>> CreatePreferredOptions(
        InterfaceIdentity? current, IReadOnlyList<NetworkAdapterInfo> adapters)
    {
        var options = new List<Option<InterfaceIdentity?>> { new(null, Loc.Get("Common_None")) };
        options.AddRange(adapters
            .Where(a => a.Status != AdapterStatus.NotPresent || a.Id == current?.InterfaceGuid)
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(a => new Option<InterfaceIdentity?>(a.Identity, $"{a.Name} – {a.Identity.Description}")));
        if (current is not null && options.All(o => o.Value?.InterfaceGuid != current.InterfaceGuid))
        {
            options.Add(new(current, Loc.Format("Editor_PreferredMissing", current.Name)));
        }

        return options;
    }

    private static string FormatNumber(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    private static int? ParseNumber(string text) => string.IsNullOrWhiteSpace(text)
        ? null
        : int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : -1;

    /// <summary>Switching to manual offers an empty line right away.</summary>
    private void EnsureRows()
    {
        if (IsStatic && Addresses.Count == 0)
        {
            AddAddress();
        }

        if (IsManualDns && DnsServers.Count == 0)
        {
            AddDnsServer();
        }
    }

    [RelayCommand]
    private void AddAddress()
    {
        Addresses.Add(new EditorRow(Validate) { Prefix = "24" });
        Validate();
    }

    [RelayCommand]
    private void RemoveAddress(EditorRow row)
    {
        Addresses.Remove(row);
        Validate();
    }

    [RelayCommand]
    private void AddDnsServer()
    {
        DnsServers.Add(new EditorRow(Validate));
        Validate();
    }

    [RelayCommand]
    private void RemoveDnsServer(EditorRow row)
    {
        DnsServers.Remove(row);
        Validate();
    }

    private void Validate()
    {
        if (_initialized)
        {
            _edited = true;
            UpdateIssues();
        }
    }

    private void UpdateIssues()
    {
        var profile = ToProfile();
        var issues = IsProfile ? ProfileValidator.Validate(profile) : ProfileValidator.ValidateSettings(profile.Ipv4, profile.Dns);
        CanAccept = !issues.HasErrors();

        // A form that has just been opened should not greet the user with errors about empty fields.
        var visible = issues.Where(i => _edited || !IsAboutEmptyField(i)).ToList();
        NameError = TextFor(ValidationField.Name);
        AddressesError = TextFor(ValidationField.Addresses);
        GatewayError = TextFor(ValidationField.Gateway);
        GatewayMetricError = TextFor(ValidationField.GatewayMetric);
        InterfaceMetricError = TextFor(ValidationField.InterfaceMetric);
        DnsServersError = TextFor(ValidationField.DnsServers);
        SuffixError = TextFor(ValidationField.DnsSuffix);
        GeneralWarning = TextFor(ValidationField.General);
        UpdateRows(Addresses, ValidationField.Addresses);
        UpdateRows(DnsServers, ValidationField.DnsServers);

        string TextFor(ValidationField field, int? index = null) =>
            visible.FirstOrDefault(i => i.Field == field && i.Index == index) is { } issue ? Describe.Issue(issue) : string.Empty;

        void UpdateRows(ObservableCollection<EditorRow> rows, ValidationField field)
        {
            for (var i = 0; i < rows.Count; i++)
            {
                rows[i].Error = TextFor(field, i);
            }
        }
    }

    private static bool IsAboutEmptyField(ValidationIssue issue) =>
        issue.Code == ValidationCode.NameRequired
        || (issue.Code is ValidationCode.InvalidAddress or ValidationCode.InvalidDnsServer && string.IsNullOrEmpty(issue.Value));
}

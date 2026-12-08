using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Localization;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Net;
using IPSwitcher.Core.Scanning;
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

/// <summary>A static route in the editor.</summary>
public sealed partial class EditorRoute(Action changed) : ObservableObject
{
    [ObservableProperty]
    public partial string Destination { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Prefix { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NextHop { get; set; } = string.Empty;

    /// <summary>Empty uses the Windows default.</summary>
    [ObservableProperty]
    public partial string Metric { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool Persistent { get; set; } = true;

    [ObservableProperty]
    public partial string Error { get; set; } = string.Empty;

    partial void OnDestinationChanged(string value)
    {
        // Allows pasting "10.20.0.0/16" into the destination field.
        if (value.Split('/') is [var address, { Length: > 0 } prefix])
        {
            Destination = address.Trim();
            Prefix = prefix.Trim();
        }

        changed();
    }

    partial void OnPrefixChanged(string value) => changed();

    partial void OnNextHopChanged(string value) => changed();

    partial void OnMetricChanged(string value) => changed();
}

/// <summary>Edits a profile, or the configuration of an adapter without saving it as a profile.</summary>
public sealed partial class ProfileEditorViewModel : ObservableObject
{
    private readonly NetworkProfile _original;
    private readonly bool _initialized;
    private bool _edited;

    private ProfileEditorViewModel(NetworkProfile profile, string title, string acceptText, bool isProfile, IReadOnlyList<NetworkAdapterInfo> adapters, IReadOnlyList<ProfileCategory> categories, IReadOnlyList<ScanProfile> scanProfiles)
    {
        _original = profile;
        Title = title;
        AcceptText = acceptText;
        IsProfile = isProfile;

        Name = profile.Name;
        Description = profile.Description;
        PreferredOptions = CreatePreferredOptions(profile.PreferredInterface, adapters);
        Preferred = PreferredOptions.First(o => o.Value?.InterfaceGuid == profile.PreferredInterface?.InterfaceGuid);

        CategoryOptions =
        [
            new(null, Loc.Get("Common_None")),
            .. categories.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).Select(c => new Option<Guid?>(c.Id, c.Name)),
        ];
        Category = CategoryOptions.FirstOrDefault(o => o.Value == profile.CategoryId) ?? CategoryOptions[0];
        ScanProfiles = [new(null, Loc.Get("Common_None")), .. scanProfiles.Select(p => new Option<Guid?>(p.Id, p.Name))];
        ScanProfile = ScanProfiles.FirstOrDefault(o => o.Value == profile.ScanProfileId) ?? ScanProfiles[0];
        Color = Colors.First(o => o.Value == profile.Color);
        Icon = Icons.First(o => o.Value == profile.Icon);
        IsFavorite = profile.IsFavorite;
        Confirmation = profile.Confirmation;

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

        Ipv6Mode = profile.Ipv6.Mode;
        foreach (var address in profile.Ipv6.Addresses)
        {
            Ipv6Addresses.Add(new EditorRow(Validate)
            {
                Address = address.Address,
                Prefix = address.PrefixLength.ToString(CultureInfo.InvariantCulture),
            });
        }

        Ipv6Gateway = profile.Ipv6.Gateway ?? string.Empty;

        DnsMode = profile.Dns.Mode;
        foreach (var server in profile.Dns.Servers)
        {
            DnsServers.Add(new EditorRow(Validate) { Address = server });
        }

        SetSuffix = profile.Dns.Suffix is not null;
        Suffix = profile.Dns.Suffix ?? string.Empty;
        Registration = RegistrationOptions.First(o => o.Value == profile.Dns.RegisterAddresses);

        foreach (var route in profile.Routes)
        {
            Routes.Add(new EditorRoute(Validate)
            {
                Destination = route.DestinationPrefix,
                NextHop = route.NextHop,
                Metric = FormatNumber(route.Metric),
                Persistent = route.Persistent,
            });
        }

        EnsureRows();
        _initialized = true;
        UpdateIssues();
    }

    public string Title { get; }

    public string AcceptText { get; }

    /// <summary>False while editing an adapter directly; then there is no name or preferred interface.</summary>
    public bool IsProfile { get; }

    public IReadOnlyList<Option<Ipv4Mode>> Ipv4Modes { get; } = Options.Of<Ipv4Mode>();

    public IReadOnlyList<Option<Ipv6Mode>> Ipv6Modes { get; } = Options.Of<Ipv6Mode>();

    public IReadOnlyList<Option<ConfirmationMode>> Confirmations { get; } = Options.Of<ConfirmationMode>();

    public IReadOnlyList<ColorOption> Colors { get; } = ProfileLook.Colors;

    public IReadOnlyList<IconOption> Icons { get; } = ProfileLook.Icons;

    public IReadOnlyList<Option<Guid?>> CategoryOptions { get; }

    public IReadOnlyList<Option<Guid?>> ScanProfiles { get; }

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

    public ObservableCollection<EditorRow> Ipv6Addresses { get; } = [];

    public ObservableCollection<EditorRow> DnsServers { get; } = [];

    public ObservableCollection<EditorRoute> Routes { get; } = [];

    [ObservableProperty]
    public partial string Name { get; set; }

    [ObservableProperty]
    public partial string Description { get; set; }

    [ObservableProperty]
    public partial Option<InterfaceIdentity?> Preferred { get; set; }

    [ObservableProperty]
    public partial Option<Guid?> Category { get; set; }

    /// <summary>Scan that is offered after the profile was applied.</summary>
    [ObservableProperty]
    public partial Option<Guid?> ScanProfile { get; set; }

    [ObservableProperty]
    public partial ColorOption Color { get; set; }

    [ObservableProperty]
    public partial IconOption Icon { get; set; }

    [ObservableProperty]
    public partial bool IsFavorite { get; set; }

    [ObservableProperty]
    public partial ConfirmationMode Confirmation { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStaticIpv6))]
    public partial Ipv6Mode Ipv6Mode { get; set; }

    [ObservableProperty]
    public partial string Ipv6Gateway { get; set; }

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

    public bool IsStaticIpv6 => Ipv6Mode == Ipv6Mode.Static;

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
    public partial string DescriptionError { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Ipv6AddressesError { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Ipv6GatewayError { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string DnsServersError { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string RoutesError { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string SuffixError { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string GeneralWarning { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanAccept { get; private set; }

    public static ProfileEditorViewModel ForProfile(
        NetworkProfile profile,
        bool isNew,
        IReadOnlyList<NetworkAdapterInfo> adapters,
        IReadOnlyList<ProfileCategory>? categories = null,
        IReadOnlyList<ScanProfile>? scanProfiles = null) =>
        new(profile, Loc.Get(isNew ? "Editor_NewTitle" : "Editor_EditTitle"), Loc.Get("Common_Save"), isProfile: true, adapters, categories ?? [], scanProfiles ?? []);

    /// <param name="current">The present configuration in the form of a profile.</param>
    public static ProfileEditorViewModel ForAdapter(NetworkProfile current) =>
        new(current, Loc.Format("Editor_DirectTitle", current.PreferredInterface?.Name), Loc.Get("Editor_Continue"), isProfile: false, [], [], []);

    /// <summary>Starting point for new profiles: a static address is what most profiles are for.</summary>
    public static NetworkProfile CreateTemplate() => new() { Ipv4 = new Ipv4Settings { Mode = Ipv4Mode.Static } };

    /// <summary>Values that cannot be parsed are passed on in a form that validation rejects.</summary>
    public NetworkProfile ToProfile() => _original with
    {
        Name = Name.Trim(),
        Description = Description.Trim(),
        PreferredInterface = Preferred.Value,
        CategoryId = Category.Value,
        ScanProfileId = ScanProfile.Value,
        Color = Color.Value,
        Icon = Icon.Value,
        IsFavorite = IsFavorite,
        Confirmation = Confirmation,
        Ipv4 = new Ipv4Settings
        {
            Mode = Ipv4Mode,
            Addresses = !IsStatic ? [] : [.. Addresses.Select(row => new AddressEntry(
                row.Address.Trim(), Ipv4.TryParsePrefix(row.Prefix, out var prefix) ? prefix : -1)
            {
                SkipAsSource = row.SkipAsSource,
            })],
            Gateway = IsStatic && !string.IsNullOrWhiteSpace(Gateway) ? Gateway.Trim() : null,
            GatewayMetric = IsStatic && !string.IsNullOrWhiteSpace(Gateway) ? ParseNumber(GatewayMetric) : null,
            InterfaceMetric = new MetricSetting(MetricMode, IsManualMetric ? ParseNumber(InterfaceMetric) : null),
        },
        Ipv6 = new Ipv6Settings
        {
            Mode = Ipv6Mode,
            Addresses = !IsStaticIpv6 ? [] : [.. Ipv6Addresses.Select(row => new AddressEntry(row.Address.Trim(), ParseNumber(row.Prefix.Trim().TrimStart('/')) ?? -1))],
            Gateway = IsStaticIpv6 && !string.IsNullOrWhiteSpace(Ipv6Gateway) ? Ipv6Gateway.Trim() : null,
        },
        Dns = new DnsSettings
        {
            Mode = DnsMode,
            Servers = IsManualDns ? [.. DnsServers.Select(row => row.Address.Trim())] : [],
            Suffix = SetSuffix ? Suffix.Trim() : null,
            RegisterAddresses = Registration.Value,
        },
        Routes = [.. Routes.Select(ToRoute)],
    };

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        switch (e.PropertyName)
        {
            case nameof(Ipv4Mode) or nameof(Ipv6Mode) or nameof(DnsMode) when _initialized:
                EnsureRows();
                Validate();
                break;
            case nameof(Name) or nameof(Description) or nameof(Ipv6Gateway) or nameof(Gateway) or nameof(GatewayMetric) or nameof(MetricMode) or nameof(InterfaceMetric)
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

    /// <summary>For IPv4 a subnet mask is accepted as well; other text is passed on for validation to reject.</summary>
    private static StaticRoute ToRoute(EditorRoute row)
    {
        var destination = row.Destination.Trim();
        var prefix = !destination.Contains(':') && Ipv4.TryParsePrefix(row.Prefix, out var length) ? FormatNumber(length) : row.Prefix.Trim().TrimStart('/');
        return new StaticRoute($"{destination}/{prefix}", row.NextHop.Trim(), ParseNumber(row.Metric) ?? StaticRoute.DefaultMetric)
        {
            Persistent = row.Persistent,
        };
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

        if (IsStaticIpv6 && Ipv6Addresses.Count == 0)
        {
            AddIpv6Address();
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
    private void AddIpv6Address()
    {
        Ipv6Addresses.Add(new EditorRow(Validate) { Prefix = "64" });
        Validate();
    }

    [RelayCommand]
    private void RemoveIpv6Address(EditorRow row)
    {
        Ipv6Addresses.Remove(row);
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

    [RelayCommand]
    private void AddRoute()
    {
        Routes.Add(new EditorRoute(Validate) { Prefix = "24" });
        Validate();
    }

    [RelayCommand]
    private void RemoveRoute(EditorRoute row)
    {
        Routes.Remove(row);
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
        var issues = IsProfile ? ProfileValidator.Validate(profile) : ProfileValidator.ValidateSettings(profile.Ipv4, profile.Dns, profile.Ipv6, profile.Routes);
        CanAccept = !issues.HasErrors();

        // A form that has just been opened should not greet the user with errors about empty fields.
        var visible = issues.Where(i => _edited || !IsAboutEmptyField(i)).ToList();
        NameError = TextFor(ValidationField.Name);
        AddressesError = TextFor(ValidationField.Addresses);
        GatewayError = TextFor(ValidationField.Gateway);
        GatewayMetricError = TextFor(ValidationField.GatewayMetric);
        InterfaceMetricError = TextFor(ValidationField.InterfaceMetric);
        DescriptionError = TextFor(ValidationField.Description);
        Ipv6AddressesError = TextFor(ValidationField.Ipv6Addresses);
        Ipv6GatewayError = TextFor(ValidationField.Ipv6Gateway);
        DnsServersError = TextFor(ValidationField.DnsServers);
        RoutesError = TextFor(ValidationField.Routes);
        SuffixError = TextFor(ValidationField.DnsSuffix);
        GeneralWarning = TextFor(ValidationField.General);
        UpdateRows(Addresses, ValidationField.Addresses);
        UpdateRows(Ipv6Addresses, ValidationField.Ipv6Addresses);
        UpdateRows(DnsServers, ValidationField.DnsServers);
        for (var i = 0; i < Routes.Count; i++)
        {
            Routes[i].Error = TextFor(ValidationField.Routes, i);
        }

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
        || (issue.Code is ValidationCode.InvalidAddress or ValidationCode.InvalidIpv6Address or ValidationCode.InvalidDnsServer && string.IsNullOrEmpty(issue.Value));
}

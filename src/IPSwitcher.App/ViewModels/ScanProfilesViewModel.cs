using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Localization;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Scanning;
using IPSwitcher.Core.Validation;

namespace IPSwitcher.App.ViewModels;

public sealed class ScanProfileItem(ScanProfile profile, string? category)
{
    public ScanProfile Profile => profile;

    public string Name => profile.Name;

    public string DisplayName => profile.IsFavorite ? $"★ {profile.Name}" : profile.Name;

    public string Description => profile.Description;

    public string Category => category ?? string.Empty;

    public string Summary { get; } = Describe.Scan(profile.Configuration);

    public bool IsFavorite => profile.IsFavorite;

    public string FavoriteText => Loc.Get(profile.IsFavorite ? "Profiles_RemoveFavorite" : "Profiles_AddFavorite");

    /// <summary>Read out by screen readers for list entries.</summary>
    public override string ToString() => Name;
}

public sealed partial class ScanProfileEditorViewModel : ObservableObject
{
    private readonly ScanProfileService _service;
    private readonly ScanProfile _profile;
    private readonly ScanConfiguration _current;

    /// <param name="current">What is chosen in the scanner at the moment.</param>
    public ScanProfileEditorViewModel(ScannerStorage storage, ScanProfile profile, ScanConfiguration current, bool isNew)
    {
        _service = storage.ScanProfiles;
        _profile = profile;
        _current = current;
        IsNew = isNew;
        Title = Loc.Get(isNew ? "ScanProfiles_New" : "ScanProfiles_Edit");
        Name = profile.Name;
        Description = profile.Description;
        IsFavorite = profile.IsFavorite;
        Ranges = profile.Configuration.Ranges;
        KeepsInterface = profile.Configuration.Interface is not null;
        Categories =
        [
            new(null, Loc.Get("Common_None")),
            .. storage.Categories.Categories.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).Select(c => new Option<Guid?>(c.Id, c.Name)),
        ];
        Category = Categories.FirstOrDefault(c => c.Value == profile.CategoryId) ?? Categories[0];
    }

    public string Title { get; }

    public bool IsNew { get; }

    public bool IsExisting => !IsNew;

    public IReadOnlyList<Option<Guid?>> Categories { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameError), nameof(IsValid))]
    public partial string Name { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DescriptionError), nameof(IsValid))]
    public partial string Description { get; set; }

    [ObservableProperty]
    public partial Option<Guid?> Category { get; set; }

    /// <summary>Empty means the subnet of the interface.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RangesError), nameof(IsValid))]
    public partial string Ranges { get; set; }

    [ObservableProperty]
    public partial bool IsFavorite { get; set; }

    /// <summary>Without it, the profile can be used with any interface.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial bool KeepsInterface { get; set; }

    /// <summary>Replace methods, ports and limits of an existing profile with those in the scanner.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial bool TakesCurrent { get; set; }

    public string NameError => _service.ValidateName(Name, _profile.Id) is { } code ? Loc.Of(code) : string.Empty;

    public string DescriptionError => Description.Length > ProfileValidator.MaxDescriptionLength ? Loc.Of(ValidationCode.DescriptionTooLong) : string.Empty;

    public string RangesError => string.IsNullOrWhiteSpace(Ranges) || ScanRanges.TryParse(Ranges, out _, out var invalid) ? string.Empty : Loc.Format("Scan_RangeInvalid", invalid);

    public bool IsValid => NameError.Length == 0 && DescriptionError.Length == 0 && RangesError.Length == 0;

    /// <summary>What cannot be edited here.</summary>
    public string Summary
    {
        get
        {
            var configuration = CreateConfiguration();
            return string.Join(" · ", new[] { configuration.Interface?.Name, Describe.Methods(configuration.Options) }.OfType<string>());
        }
    }

    public ScanProfile ToProfile() => _profile with
    {
        Name = Name,
        Description = Description,
        CategoryId = Category.Value,
        IsFavorite = IsFavorite,
        Configuration = CreateConfiguration(),
    };

    partial void OnTakesCurrentChanged(bool value) => Ranges = value ? _current.Ranges : _profile.Configuration.Ranges;

    private ScanConfiguration CreateConfiguration()
    {
        var configuration = TakesCurrent ? _current : _profile.Configuration;

        // A profile without an interface can get one when it is edited.
        var origin = configuration.Interface is null ? _current : configuration;
        return configuration with
        {
            Ranges = Ranges.Trim(),
            Interface = KeepsInterface ? origin.Interface : null,
            SourceAddress = KeepsInterface ? origin.SourceAddress : null,
        };
    }
}

/// <summary>Choice and management of the scan profiles.</summary>
public sealed partial class ScanProfilesViewModel : ObservableObject
{
    private static readonly Option<ScanProfile?> _none = new(null, Loc.Get("ScanProfiles_None"));

    private readonly ScannerViewModel _scanner;
    private readonly ScannerStorage _storage;
    private readonly IUserInterface _ui;
    private bool _isUpdating;

    public ScanProfilesViewModel(ScannerViewModel scanner, ScannerStorage storage, IUserInterface ui)
    {
        _scanner = scanner;
        _storage = storage;
        _ui = ui;
        storage.ScanProfiles.Changed += (_, _) => ui.Post(Update);
        storage.Categories.Changed += (_, _) => ui.Post(Update);
        Update();
    }

    /// <summary>Raised when the window should close.</summary>
    public event EventHandler? Finished;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial IReadOnlyList<ScanProfileItem> Items { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<Option<ScanProfile?>> Choices { get; private set; } = [_none];

    /// <summary>Choosing a profile fills in the scanner, but does not start anything.</summary>
    [ObservableProperty]
    public partial Option<ScanProfile?>? Selected { get; set; } = _none;

    public bool IsEmpty => Items.Count == 0;

    public void Select(Guid id) => Selected = Choices.FirstOrDefault(c => c.Value?.Id == id) ?? _none;

    /// <summary>As soon as the user chooses something else, it is no longer the scan of the profile.</summary>
    public void Check()
    {
        if (!_isUpdating && Selected?.Value is { } profile && !_scanner.IsChosen(profile.Configuration))
        {
            Selected = _none;
        }
    }

    partial void OnSelectedChanged(Option<ScanProfile?>? value)
    {
        if (!_isUpdating && value?.Value is { } profile)
        {
            _isUpdating = true;
            _scanner.Apply(profile.Configuration);
            _isUpdating = false;
        }
    }

    private void Update()
    {
        var selected = Selected?.Value?.Id;
        _isUpdating = true;
        Items = [.. _storage.ScanProfiles.Profiles.Select(p => new ScanProfileItem(p, _storage.Categories.GetName(p.CategoryId)))];
        Choices = [_none, .. Items.Select(i => new Option<ScanProfile?>(i.Profile, i.DisplayName))];
        Selected = Choices.FirstOrDefault(c => c.Value is not null && c.Value.Id == selected) ?? _none;
        _isUpdating = false;
        Check();
    }

    private async Task<bool> EditAsync(ScanProfile profile, bool isNew)
    {
        var editor = new ScanProfileEditorViewModel(_storage, profile, _scanner.GetConfiguration(), isNew);
        if (!_ui.ShowScanProfileEditor(editor))
        {
            return false;
        }

        await _storage.ScanProfiles.SaveAsync(editor.ToProfile());
        return true;
    }

    [RelayCommand]
    private async Task SaveAsAsync()
    {
        var configuration = _scanner.GetConfiguration();
        if (!configuration.IsValid)
        {
            await _ui.ShowErrorAsync(Loc.Get("ScanProfiles_New"), Loc.Get("ScanProfiles_Invalid"));
            return;
        }

        var profile = new ScanProfile { Configuration = configuration };
        if (await EditAsync(profile, isNew: true))
        {
            Select(profile.Id);
        }
    }

    [RelayCommand]
    private void Manage() => _ui.ShowScanProfiles(this);

    [RelayCommand]
    private void Load(ScanProfileItem item)
    {
        Selected = _none;
        Select(item.Profile.Id);
        Finished?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private Task EditAsync(ScanProfileItem item) => EditAsync(item.Profile, isNew: false);

    [RelayCommand]
    private Task DuplicateAsync(ScanProfileItem item) => _storage.ScanProfiles.SaveAsync(
        item.Profile with { Id = Guid.NewGuid(), Name = _storage.ScanProfiles.GetUniqueName(item.Name), IsFavorite = false, LastUsedAt = null });

    [RelayCommand]
    private Task ToggleFavoriteAsync(ScanProfileItem item) => _storage.ScanProfiles.SaveAsync(item.Profile with { IsFavorite = !item.IsFavorite });

    [RelayCommand]
    private async Task DeleteAsync(ScanProfileItem item)
    {
        if (await _ui.ConfirmAsync(Loc.Get("ScanProfiles_DeleteTitle"), Loc.Format("Ports_DeleteText", item.Name), Loc.Get("Common_Delete")))
        {
            await _storage.ScanProfiles.DeleteAsync(item.Profile.Id);
        }
    }
}

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Localization;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Scanning;

namespace IPSwitcher.App.ViewModels;

public sealed class PortProfileItem(PortProfile profile, bool isOwn)
{
    public PortProfile Profile => profile;

    /// <summary>Those that come with the app cannot be changed, only duplicated.</summary>
    public bool IsOwn => isOwn;

    public string Name => profile.Name;

    public string Ports => profile.Ports;

    public bool IsFavorite => profile.IsFavorite;

    public string FavoriteText => Loc.Get(profile.IsFavorite ? "Profiles_RemoveFavorite" : "Profiles_AddFavorite");

    public string DisplayName => profile.IsFavorite ? $"★ {profile.Name}" : profile.Name;

    /// <summary>Read out by screen readers for list entries.</summary>
    public override string ToString() => Name;
}

public sealed partial class PortProfileEditorViewModel(PortProfileService service, PortProfile profile, string title) : ObservableObject
{
    public string Title => title;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameError), nameof(IsValid))]
    public partial string Name { get; set; } = profile.Name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PortsError), nameof(IsValid))]
    public partial string Ports { get; set; } = profile.Ports;

    public string NameError => service.ValidateName(Name, profile.Id) is { } code ? Loc.Of(code) : string.Empty;

    public string PortsError => PortSelectionViewModel.GetError(Ports);

    public bool IsValid => NameError.Length == 0 && PortsError.Length == 0;

    public PortProfile ToProfile() => profile with { Name = Name, Ports = Ports };
}

/// <summary>Window for managing the port profiles.</summary>
public sealed partial class PortProfilesViewModel : ObservableObject
{
    private readonly PortProfileService _service;
    private readonly TransferActions _transfer;
    private readonly IUserInterface _ui;

    public PortProfilesViewModel(PortProfileService service, TransferActions transfer, IUserInterface ui)
    {
        _service = service;
        _transfer = transfer;
        _ui = ui;
        service.Changed += (_, _) => ui.Post(Update);
        Update();
    }

    [ObservableProperty]
    public partial IReadOnlyList<PortProfileItem> Profiles { get; private set; } = [];

    /// <summary>Favorites first, then the other own ones, then those that come with the app.</summary>
    public static IEnumerable<PortProfileItem> GetItems(PortProfileService service) =>
    [
        .. service.Own.OrderByDescending(p => p.IsFavorite).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).Select(p => new PortProfileItem(p, true)),
        .. PortProfileService.BuiltIn.Select(p => new PortProfileItem(p.Value with { Name = Loc.Of(p.Key) }, false)),
    ];

    /// <returns>Null if cancelled.</returns>
    public Task<PortProfile?> CreateAsync(string ports) => EditAsync(new PortProfile { Ports = ports }, Loc.Get("Ports_New"));

    private void Update() => Profiles = [.. GetItems(_service)];

    private async Task<PortProfile?> EditAsync(PortProfile profile, string title)
    {
        var editor = new PortProfileEditorViewModel(_service, profile, title);
        if (!_ui.ShowPortProfileEditor(editor))
        {
            return null;
        }

        var edited = editor.ToProfile();
        await _service.SaveAsync(edited);
        return edited;
    }

    [RelayCommand]
    private Task NewAsync() => CreateAsync(string.Empty);

    [RelayCommand]
    private Task EditAsync(PortProfileItem item) => EditAsync(item.Profile, Loc.Get("Ports_Edit"));

    [RelayCommand]
    private Task DuplicateAsync(PortProfileItem item) =>
        _service.SaveAsync(new PortProfile { Name = _service.GetUniqueName(item.Name), Ports = item.Ports });

    [RelayCommand]
    private Task ToggleFavoriteAsync(PortProfileItem item) => _service.SaveAsync(item.Profile with { IsFavorite = !item.IsFavorite });

    [RelayCommand]
    private async Task DeleteAsync(PortProfileItem item)
    {
        if (await _ui.ConfirmAsync(Loc.Get("Ports_DeleteTitle"), Loc.Format("Ports_DeleteText", item.Name), Loc.Get("Common_Delete")))
        {
            await _service.DeleteAsync(item.Profile.Id);
        }
    }

    [RelayCommand]
    private Task ImportAsync() => _transfer.ImportPortProfilesAsync();

    [RelayCommand]
    private Task ExportAsync() => _transfer.ExportPortProfilesAsync();
}

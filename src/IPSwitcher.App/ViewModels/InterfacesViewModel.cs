using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Models;

namespace IPSwitcher.App.ViewModels;

public sealed partial class InterfacesViewModel : ObservableObject
{
    private readonly INetworkMonitor _monitor;
    private readonly SettingsService _settings;
    private readonly AdapterActions _actions;
    private readonly ScannerActions _scanner;

    public InterfacesViewModel(INetworkMonitor monitor, SettingsService settings, AdapterActions actions, ScannerActions scanner, IUserInterface ui)
    {
        _monitor = monitor;
        _settings = settings;
        _actions = actions;
        _scanner = scanner;
        monitor.Changed += (_, _) => ui.Post(Update);
        settings.Changed += (_, _) => ui.Post(OnSettingsChanged);
        Update();
    }

    [ObservableProperty]
    public partial IReadOnlyList<AdapterItem> Adapters { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyCanExecuteChangedFor(nameof(ApplyProfileCommand), nameof(EditCommand), nameof(EnableDhcpCommand), nameof(SaveAsProfileCommand))]
    [NotifyCanExecuteChangedFor(nameof(RenewLeaseCommand), nameof(EnableCommand), nameof(DisableCommand), nameof(RenameCommand), nameof(CopyCommand), nameof(ScanCommand))]
    public partial AdapterItem? Selected { get; set; }

    public bool HasSelection => Selected is not null;

    public bool ShowVirtual
    {
        get => _settings.Current.ShowVirtualAdapters;
        set => UpdateFilterAsync(s => s with { ShowVirtualAdapters = value });
    }

    public bool ShowInactive
    {
        get => _settings.Current.ShowInactiveAdapters;
        set => UpdateFilterAsync(s => s with { ShowInactiveAdapters = value });
    }

    private bool IsConfigurable => Selected?.IsConfigurable == true;

    private bool CanEnableDhcp => Selected?.CanEnableDhcp == true;

    private bool CanRenew => Selected is { IsConnected: true, UsesDhcp: true };

    private bool CanScan => Selected is { IsConnected: true, Adapter.Ipv4Addresses.Count: > 0 };

    private bool CanEnable => Selected?.CanEnable == true;

    private bool CanDisable => Selected?.CanDisable == true;

    private async void UpdateFilterAsync(Func<AppSettings, AppSettings> change)
    {
        if (change(_settings.Current) != _settings.Current)
        {
            await _settings.UpdateAsync(change);
        }
    }

    private void OnSettingsChanged()
    {
        OnPropertyChanged(nameof(ShowVirtual));
        OnPropertyChanged(nameof(ShowInactive));
        Update();
    }

    private void Update()
    {
        var selectedId = Selected?.Adapter.Id;
        Adapters = [.. _monitor.Adapters
            .Where(a => ShowVirtual || a.Kind != AdapterKind.Virtual)
            .Where(a => ShowInactive || a.Status is AdapterStatus.Connected or AdapterStatus.Disconnected)
            .OrderBy(a => a.Status)
            .ThenBy(a => a.Kind == AdapterKind.Virtual)
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(a => new AdapterItem(a))];
        Selected = Adapters.FirstOrDefault(a => a.Adapter.Id == selectedId) ?? Adapters.FirstOrDefault();
    }

    [RelayCommand(CanExecute = nameof(IsConfigurable))]
    private void ApplyProfile() => _actions.ApplyProfile(Selected!);

    [RelayCommand(CanExecute = nameof(IsConfigurable))]
    private void Edit() => _actions.EditConfiguration(Selected!);

    [RelayCommand(CanExecute = nameof(CanEnableDhcp))]
    private void EnableDhcp() => _actions.EnableDhcp(Selected!);

    [RelayCommand(CanExecute = nameof(IsConfigurable))]
    private Task SaveAsProfileAsync() => _actions.SaveAsProfileAsync(Selected!);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Copy() => _actions.CopyConfiguration(Selected!);

    /// <summary>Opens the scanner for the network of the interface.</summary>
    [RelayCommand(CanExecute = nameof(CanScan))]
    private Task ScanAsync() => _scanner.OpenAsync(Selected!.Adapter);

    [RelayCommand(CanExecute = nameof(CanRenew))]
    private Task RenewLeaseAsync() => _actions.RenewLeaseAsync(Selected!);

    [RelayCommand(CanExecute = nameof(CanEnable))]
    private Task EnableAsync() => _actions.EnableAsync(Selected!);

    [RelayCommand(CanExecute = nameof(CanDisable))]
    private Task DisableAsync() => _actions.DisableAsync(Selected!);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task RenameAsync() => _actions.RenameAsync(Selected!);
}

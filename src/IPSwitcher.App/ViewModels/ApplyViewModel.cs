using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IPSwitcher.App.Localization;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Profiles;

namespace IPSwitcher.App.ViewModels;

/// <summary>Shows what a change would do to the selected interface, then runs it.</summary>
public sealed partial class ApplyViewModel(
    INetworkMonitor monitor,
    ProfileService profiles,
    ChangeService changes,
    ConflictAnalyzer conflicts,
    ManagedRouteService managedRoutes,
    SettingsService settings,
    ScannerActions scanner,
    IUserInterface ui) : ObservableObject, IDisposable
{
    private ChangeRequest? _change;
    private TaskCompletionSource<bool>? _decision;
    private bool _confirmChosenByUser;
    private bool _updatingConfirm;

    /// <summary>Raised when the dialog should close.</summary>
    public event EventHandler? Finished;

    public string Title { get; private set; } = string.Empty;

    public IReadOnlyList<ProfileItem> Profiles { get; private set; } = [];

    public IReadOnlyList<Option<ApplyMode>> Modes { get; } = Options.Of<ApplyMode>();

    public string ConfirmText { get; } = Loc.Format("Apply_Confirm", settings.Current.ConfirmationSeconds);

    public bool ChoosesProfile { get; private set; }

    /// <summary>A profile can go to any interface; other changes belong to a particular one.</summary>
    public bool ChoosesAdapter { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<AdapterItem> Adapters { get; private set; } = [];

    [ObservableProperty]
    public partial AdapterItem? SelectedAdapter { get; set; }

    [ObservableProperty]
    public partial ProfileItem? SelectedProfile { get; set; }

    [ObservableProperty]
    public partial ApplyMode Mode { get; set; }

    /// <summary>Adding and removing only makes sense for profiles with addresses.</summary>
    [ObservableProperty]
    public partial bool ChoosesMode { get; private set; }

    /// <summary>Undo the change unless it is confirmed.</summary>
    [ObservableProperty]
    public partial bool Confirm { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<string> Steps { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<string> Warnings { get; private set; } = [];

    /// <summary>Explains why there is nothing to apply; empty otherwise.</summary>
    [ObservableProperty]
    public partial string Hint { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    public partial bool CanApply { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChoosing), nameof(IsWorking))]
    public partial bool IsRunning { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWorking))]
    public partial bool IsConfirming { get; private set; }

    [ObservableProperty]
    public partial string CountdownText { get; private set; } = string.Empty;

    public bool IsChoosing => !IsRunning;

    public bool IsWorking => IsRunning && !IsConfirming;

    public void Initialize(ChangeRequest? change, Guid? interfaceGuid)
    {
        _change = change;
        ChoosesProfile = change is null;
        ChoosesAdapter = change is null or { Reason: ChangeReason.ProfileApplied };
        Title = Loc.Get(change?.Reason switch
        {
            ChangeReason.DhcpEnabled => "Apply_TitleDhcp",
            ChangeReason.ManualChange => "Apply_TitleManual",
            ChangeReason.Restore => "Apply_TitleRestore",
            _ => "Apply_TitleProfile",
        });
        if (change?.Profile is { } profile)
        {
            Title += $": {profile.Name}";
        }

        Profiles = [.. profiles.Profiles
            .OrderByDescending(p => p.IsFavorite)
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(p => new ProfileItem(p))];
        UpdateAdapters();

        // Without a preselected or preferred interface the user has to choose; guessing could hit the wrong one.
        var preferred = interfaceGuid ?? change?.Profile?.PreferredInterface?.FindIn(monitor.Adapters)?.Id;
        SelectedAdapter = Adapters.FirstOrDefault(a => a.Adapter.Id == preferred);
        monitor.Changed += OnMonitorChanged;
        UpdatePlan();
    }

    public void Dispose() => monitor.Changed -= OnMonitorChanged;

    partial void OnSelectedAdapterChanged(AdapterItem? value) => UpdatePlan();

    partial void OnModeChanged(ApplyMode value)
    {
        if (_change?.Profile is { } profile)
        {
            _change = ChangeRequest.ForProfile(profile, value);
            UpdatePlan();
        }
    }

    partial void OnSelectedProfileChanged(ProfileItem? value)
    {
        _change = value is null ? null : ChangeRequest.ForProfile(value.Profile);
        Mode = ApplyMode.Replace;
        UpdatePlan();
    }

    partial void OnConfirmChanged(bool value) => _confirmChosenByUser |= !_updatingConfirm;

    private void OnMonitorChanged(object? sender, EventArgs e) => ui.Post(() =>
    {
        if (!IsRunning)
        {
            var selectedId = SelectedAdapter?.Adapter.Id;
            UpdateAdapters();
            SelectedAdapter = Adapters.FirstOrDefault(a => a.Adapter.Id == selectedId);
        }
    });

    private void UpdateAdapters() => Adapters = [.. monitor.Adapters
        .Where(a => a.Status != AdapterStatus.NotPresent)
        .OrderBy(a => a.Status)
        .ThenBy(a => a.Kind == AdapterKind.Virtual)
        .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
        .Select(a => new AdapterItem(a))];

    private void UpdatePlan()
    {
        Steps = [];
        Warnings = [];
        CanApply = false;
        ChoosesMode = _change?.Profile is { } profile && InterfaceTarget.StaticAddressesOf(profile).Count > 0;
        if (_change is null)
        {
            Hint = Loc.Get(Profiles.Count == 0 ? "Profiles_Empty" : "Apply_ChooseProfile");
        }
        else if (SelectedAdapter is null)
        {
            Hint = Loc.Get("Apply_ChooseInterface");
        }
        else if (SelectedAdapter.Adapter.Configuration is not { } configuration)
        {
            Hint = Loc.Get("Apply_NotConfigurable");
        }
        else
        {
            UpdatePlan(_change, SelectedAdapter.Adapter, configuration);
        }
    }

    private void UpdatePlan(ChangeRequest change, NetworkAdapterInfo adapter, InterfaceSnapshot configuration)
    {
        var target = managedRoutes.Complete(adapter, change).Resolve(configuration);
        if (target.NeedsIpv6 && configuration.Ipv6 is null)
        {
            Hint = Loc.Get("Apply_NoIpv6");
            return;
        }

        if (change.Reason == ChangeReason.AddressesRemoved
            && target is { Ipv4Mode: Ipv4Mode.Static, Addresses.Count: 0 } && configuration.Ipv4.StaticAddresses.Count > 0)
        {
            Hint = Loc.Get("Apply_LastAddress");
            return;
        }

        Steps = [.. ConfigurationPlanner.Plan(configuration, target).Select(Describe.Step)
            .Concat(target.StaticRoutes.Where(r => !configuration.HasRoute(r)).Select(r => Loc.Format("Step_Route", r.DestinationPrefix)))];
        CanApply = Steps.Count > 0;
        Hint = CanApply ? string.Empty : Loc.Get(change.Reason == ChangeReason.AddressesRemoved ? "Apply_NothingToRemove" : "Apply_NoChanges");
        var found = conflicts.Analyze(adapter, change.Target, monitor.Adapters);
        SuggestConfirmation(change, found.Any(w => w.Code == ConflictCode.RemoteSession));
        if (CanApply)
        {
            var isTemporary = configuration.Ipv4.DhcpEnabled && change.Target.AddedAddresses.Any(a => !a.IsIpv6);
            Warnings = [.. found.Select(Describe.Conflict), .. isTemporary ? [Loc.Get("Apply_Temporary")] : Array.Empty<string>()];
        }
    }

    /// <summary>A remote connection could be cut off, so there the safety net is suggested in any case.</summary>
    private void SuggestConfirmation(ChangeRequest change, bool isRemote)
    {
        if (_confirmChosenByUser)
        {
            return;
        }

        _updatingConfirm = true;
        Confirm = isRemote || change.Profile?.Confirmation switch
        {
            ConfirmationMode.Always => true,
            ConfirmationMode.Never => false,
            _ => settings.Current.ConfirmChanges,
        };
        _updatingConfirm = false;
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        var adapter = SelectedAdapter!;
        OperationResult result;
        IsRunning = true;
        try
        {
            result = await changes.ApplyAsync(adapter.Adapter, _change!, Confirm ? settings.Current.ConfirmationSeconds : null, ConfirmAsync);
            await monitor.RefreshAsync();
        }
        finally
        {
            IsConfirming = false;
            IsRunning = false;
        }

        // Declining the UAC prompt returns to the dialog, so the user can try again or cancel.
        if (result.Error == OperationErrorCode.ElevationDeclined)
        {
            return;
        }

        Finished?.Invoke(this, EventArgs.Empty);
        await ui.ReportAsync(result, Loc.Format("Result_Applied", adapter.Name));
        if (result.IsSuccess && _change is { Profile: { } profile, Reason: not ChangeReason.AddressesRemoved })
        {
            await scanner.OfferAsync(profile, adapter.Adapter);
        }
    }

    [RelayCommand]
    private void Keep() => Decide(true);

    [RelayCommand]
    private void Revert() => Decide(false);

    private void Decide(bool keep)
    {
        IsConfirming = false;
        _decision?.TrySetResult(keep);
    }

    /// <summary>Called on a background thread while the helper waits.</summary>
    private async Task<bool> ConfirmAsync(TimeSpan timeLimit, CancellationToken cancellationToken)
    {
        var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var registration = cancellationToken.Register(() => decision.TrySetCanceled(cancellationToken));
        ui.Post(() =>
        {
            _decision = decision;
            IsConfirming = true;
            _ = CountDownAsync(timeLimit, decision.Task);
        });
        return await decision.Task.ConfigureAwait(false);
    }

    /// <summary>Only a display: the helper measures the time and decides.</summary>
    private async Task CountDownAsync(TimeSpan timeLimit, Task decision)
    {
        var elapsed = Stopwatch.StartNew();
        while (!decision.IsCompleted && elapsed.Elapsed < timeLimit)
        {
            CountdownText = Loc.Format("Apply_Countdown", (int)Math.Ceiling((timeLimit - elapsed.Elapsed).TotalSeconds));
            await Task.Delay(200);
        }

        IsConfirming = false;
    }
}

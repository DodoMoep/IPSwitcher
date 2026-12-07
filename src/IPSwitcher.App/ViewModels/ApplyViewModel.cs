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
    IUserInterface ui) : ObservableObject, IDisposable
{
    private ChangeRequest? _change;

    /// <summary>Raised when the dialog should close.</summary>
    public event EventHandler? Finished;

    public string Title { get; private set; } = string.Empty;

    public IReadOnlyList<ProfileItem> Profiles { get; private set; } = [];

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
    public partial bool IsRunning { get; private set; }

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

        Profiles = [.. profiles.Profiles.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).Select(p => new ProfileItem(p))];
        UpdateAdapters();

        // Without a preselected or preferred interface the user has to choose; guessing could hit the wrong one.
        var preferred = interfaceGuid ?? change?.Profile?.PreferredInterface?.FindIn(monitor.Adapters)?.Id;
        SelectedAdapter = Adapters.FirstOrDefault(a => a.Adapter.Id == preferred);
        monitor.Changed += OnMonitorChanged;
        UpdatePlan();
    }

    public void Dispose() => monitor.Changed -= OnMonitorChanged;

    partial void OnSelectedAdapterChanged(AdapterItem? value) => UpdatePlan();

    partial void OnSelectedProfileChanged(ProfileItem? value)
    {
        _change = value is null ? null : ChangeRequest.ForProfile(value.Profile);
        UpdatePlan();
    }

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
            var target = _change.Target;
            Steps = [.. ConfigurationPlanner.Plan(configuration, target).Select(Describe.Step)
                .Concat(target.StaticRoutes.Except(configuration.StaticRoutes).Select(r => Loc.Format("Step_Route", r.DestinationPrefix)))];
            CanApply = Steps.Count > 0;
            Hint = CanApply ? string.Empty : Loc.Get("Apply_NoChanges");
            if (CanApply)
            {
                Warnings = [.. conflicts.Analyze(SelectedAdapter.Adapter, target, monitor.Adapters).Select(Describe.Conflict)];
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        var adapter = SelectedAdapter!;
        OperationResult result;
        IsRunning = true;
        try
        {
            result = await changes.ApplyAsync(adapter.Adapter.Id, _change!);
            await monitor.RefreshAsync();
        }
        finally
        {
            IsRunning = false;
        }

        // Declining the UAC prompt returns to the dialog, so the user can try again or cancel.
        if (result.Error == OperationErrorCode.ElevationDeclined)
        {
            return;
        }

        Finished?.Invoke(this, EventArgs.Empty);
        await ui.ReportAsync(result, Loc.Format("Result_Applied", adapter.Name));
    }
}

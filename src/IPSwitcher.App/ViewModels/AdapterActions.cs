using IPSwitcher.App.Localization;
using IPSwitcher.App.Services;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Profiles;
using IPSwitcher.Core.Scanning;
using IPSwitcher.Core.Validation;

namespace IPSwitcher.App.ViewModels;

/// <summary>Actions on an adapter that are offered in several places.</summary>
public sealed class AdapterActions(
    ChangeService changes, ProfileService profiles, CategoryService categories, ScanProfileService scanProfiles, INetworkMonitor monitor, IUserInterface ui)
{
    public void ApplyProfile(AdapterItem item) => ui.ShowApply(null, item.Adapter.Id);

    public void EnableDhcp(AdapterItem item) =>
        ui.ShowApply(new ChangeRequest(InterfaceTarget.Dhcp(), ChangeReason.DhcpEnabled), item.Adapter.Id);

    public void EditConfiguration(AdapterItem item)
    {
        if (item.Adapter.Configuration is not { } configuration)
        {
            return;
        }

        var current = profiles.CreateFrom(configuration);
        var editor = ProfileEditorViewModel.ForAdapter(current);
        if (ui.ShowEditor(editor))
        {
            var edited = editor.ToProfile();
            var target = InterfaceTarget.FromProfile(edited);

            // The editor showed exactly these routes, so whatever is missing now was removed by the user.
            target = target with { RemovedRoutes = [.. current.Routes.Except(target.Routes)] };
            ui.ShowApply(new ChangeRequest(target, ChangeReason.ManualChange), item.Adapter.Id);
        }
    }

    public void CopyConfiguration(AdapterItem item)
    {
        ui.CopyText(item.ToReport());
        ui.NotifySuccess(Loc.Get("Tools_Copied"));
    }

    public async Task SaveAsProfileAsync(AdapterItem item)
    {
        if (item.Adapter.Configuration is not { } configuration)
        {
            return;
        }

        var editor = ProfileEditorViewModel.ForProfile(profiles.CreateFrom(configuration), isNew: true, monitor.Adapters, categories.Categories, scanProfiles.Profiles);
        if (ui.ShowEditor(editor))
        {
            await profiles.SaveAsync(editor.ToProfile());
        }
    }

    public Task RenewLeaseAsync(AdapterItem item) => RunAsync(item.Name, () => changes.RenewDhcpLeaseAsync(item.Adapter));

    public Task EnableAsync(AdapterItem item) => RunAsync(item.Name, () => changes.SetAdapterEnabledAsync(item.Adapter, true));

    public async Task DisableAsync(AdapterItem item)
    {
        if (await ui.ConfirmAsync(Loc.Get("Disable_Title"), Loc.Format("Disable_Text", item.Name), Loc.Get("Action_Disable")))
        {
            await RunAsync(item.Name, () => changes.SetAdapterEnabledAsync(item.Adapter, false));
        }
    }

    public async Task RenameAsync(AdapterItem item)
    {
        var name = ui.PromptForText(
            Loc.Get("Rename_Title"),
            Loc.Get("Rename_Label"),
            item.Name,
            text => AdapterNameRules.IsValid(text) ? null : Loc.Get("Rename_Invalid"));
        if (name is not null && name != item.Name)
        {
            await RunAsync(name, () => changes.RenameAdapterAsync(item.Adapter, name));
        }
    }

    private async Task RunAsync(string name, Func<Task<OperationResult>> operation)
    {
        var result = await operation();
        await monitor.RefreshAsync();

        // Declining the UAC prompt is a decision, not an error.
        if (result.Error != OperationErrorCode.ElevationDeclined)
        {
            await ui.ReportAsync(result, Loc.Format("Result_AdapterChanged", name));
        }
    }
}

using IPSwitcher.App.ViewModels;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Scanning;

namespace IPSwitcher.App.Services;

/// <summary>Dialogs and messages, so that view models do not depend on windows.</summary>
public interface IUserInterface
{
    /// <summary>Runs on the UI thread; immediately if already there.</summary>
    void Post(Action action);

    Task<bool> ConfirmAsync(string title, string message, string confirmText);

    Task ShowErrorAsync(string title, string message);

    void NotifySuccess(string message);

    /// <returns>The entered text, or null if cancelled.</returns>
    string? PromptForText(string title, string label, string initialValue, Func<string, string?> validate);

    /// <summary>Shows the profile editor and returns true if the user accepted valid input.</summary>
    bool ShowEditor(ProfileEditorViewModel editor);

    bool ShowExport(ExportViewModel export);

    bool ShowImport(ImportViewModel import);

    void ShowPortProfiles(PortProfilesViewModel profiles);

    /// <summary>Shows the editor and returns true if the user accepted valid input.</summary>
    bool ShowPortProfileEditor(PortProfileEditorViewModel editor);

    void ShowScanProfiles(ScanProfilesViewModel profiles);

    /// <inheritdoc cref="ShowPortProfileEditor"/>
    bool ShowScanProfileEditor(ScanProfileEditorViewModel editor);

    void ShowScanHistory(ScanHistoryViewModel history);

    void ShowComparison(ScanComparisonViewModel comparison);

    bool ShowScanExport(ScanExportViewModel export);

    /// <returns>The chosen path, or null if cancelled.</returns>
    string? ChooseExportFile(string suggestedName, ScanExportFormat format);

    /// <summary>Shows everything that a scan found out about a device and returns true if the note is to be saved.</summary>
    bool ShowDevice(DeviceViewModel device);

    /// <summary>Opens the page with the scanner.</summary>
    void ShowScanner();

    /// <summary>Opens the page with the network tools.</summary>
    void ShowTools();

    /// <returns>The chosen path, or null if cancelled.</returns>
    string? ChooseFileToSave(string suggestedName);

    /// <inheritdoc cref="ChooseFileToSave"/>
    string? ChooseFileToOpen();

    /// <returns>The chosen vendor lists; empty if cancelled.</returns>
    IReadOnlyList<string> ChooseVendorFiles();

    /// <summary>Lets the user review and apply a change.</summary>
    /// <param name="change">Null lets the user choose a profile.</param>
    /// <param name="interfaceGuid">Preselected interface.</param>
    void ShowApply(ChangeRequest? change, Guid? interfaceGuid);

    /// <summary>Reports the outcome of a change to the user.</summary>
    Task ReportAsync(OperationResult result, string successMessage);

    void OpenFolder(string path);

    void CopyText(string text);

    /// <summary>Ends the app, even if it normally keeps running in the notification area.</summary>
    void Exit();
}

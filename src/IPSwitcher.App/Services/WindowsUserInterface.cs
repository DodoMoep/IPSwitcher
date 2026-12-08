using System.Diagnostics;
using System.Windows;
using IPSwitcher.App.Localization;
using IPSwitcher.App.ViewModels;
using IPSwitcher.App.Views;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Scanning;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using Wpf.Ui;
using Wpf.Ui.Controls;
using MessageBox = Wpf.Ui.Controls.MessageBox;
using MessageBoxResult = Wpf.Ui.Controls.MessageBoxResult;

namespace IPSwitcher.App.Services;

public sealed class WindowsUserInterface(IServiceProvider services, ISnackbarService snackbar) : IUserInterface
{
    private static readonly TimeSpan _notificationTime = TimeSpan.FromSeconds(5);

    /// <summary>A message for the user while the main window is hidden.</summary>
    public event Action<string>? NotifiedWhileHidden;

    private static string FileFilter => $"{Loc.Get("Transfer_FileType")} (*.json)|*.json";

    /// <summary>Brings an open dialog to the front. Only one may be open at a time.</summary>
    /// <returns>False if there is none.</returns>
    public static bool ActivateOpenDialog()
    {
        var dialog = Application.Current.Windows.OfType<Window>()
            .LastOrDefault(w => w.IsVisible && w is (FluentWindow or MessageBox) and not MainWindow);
        dialog?.Activate();
        return dialog is not null;
    }

    public void Post(Action action)
    {
        // The dispatcher is gone while the app shuts down.
        if (Application.Current?.Dispatcher is not { } dispatcher)
        {
            return;
        }

        if (dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.BeginInvoke(action);
        }
    }

    public async Task<bool> ConfirmAsync(string title, string message, string confirmText)
    {
        var box = CreateMessageBox(title, message);
        box.PrimaryButtonText = confirmText;
        box.CloseButtonText = Loc.Get("Common_Cancel");
        return await box.ShowDialogAsync() == MessageBoxResult.Primary;
    }

    public async Task ShowErrorAsync(string title, string message)
    {
        var box = CreateMessageBox(title, message);
        box.CloseButtonText = Loc.Get("Common_Close");
        await box.ShowDialogAsync();
    }

    public void NotifySuccess(string message)
    {
        if (Application.Current.MainWindow?.IsVisible != true)
        {
            NotifiedWhileHidden?.Invoke(message);
            return;
        }

        snackbar.Show(Loc.Get("Result_SuccessTitle"), message, ControlAppearance.Success, new SymbolIcon(SymbolRegular.Checkmark24), _notificationTime);
    }

    public string? PromptForText(string title, string label, string initialValue, Func<string, string?> validate)
    {
        var viewModel = new TextPromptViewModel(title, label, initialValue, validate);
        return ShowDialog(new TextPromptWindow(viewModel)) ? viewModel.Text : null;
    }

    public bool ShowEditor(ProfileEditorViewModel editor) => ShowDialog(new ProfileEditorWindow(editor));

    public bool ShowExport(ExportViewModel export) => ShowDialog(new ExportWindow(export));

    public bool ShowImport(ImportViewModel import) => ShowDialog(new ImportWindow(import));

    public void ShowPortProfiles(PortProfilesViewModel profiles) => ShowDialog(new PortProfilesWindow(profiles));

    public bool ShowPortProfileEditor(PortProfileEditorViewModel editor) => ShowDialog(new PortProfileWindow(editor));

    public void ShowScanProfiles(ScanProfilesViewModel profiles) => ShowDialog(new ScanProfilesWindow(profiles));

    public bool ShowScanProfileEditor(ScanProfileEditorViewModel editor) => ShowDialog(new ScanProfileWindow(editor));

    public void ShowScanHistory(ScanHistoryViewModel history) => ShowDialog(new ScanHistoryWindow(history));

    public void ShowComparison(ScanComparisonViewModel comparison) => ShowDialog(new ScanComparisonWindow(comparison));

    public bool ShowScanExport(ScanExportViewModel export) => ShowDialog(new ScanExportWindow(export));

    public string? ChooseExportFile(string suggestedName, ScanExportFormat format)
    {
        var extension = format.ToString().ToLowerInvariant();
        var dialog = new SaveFileDialog { FileName = suggestedName, Filter = $"{extension.ToUpperInvariant()} (*.{extension})|*.{extension}", DefaultExt = $".{extension}" };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public bool ShowDevice(DeviceViewModel device) => ShowDialog(new DeviceWindow(device));

    public void ShowScanner() => services.GetRequiredService<MainWindow>().ShowPage(typeof(ScannerPage));

    public void ShowTools() => services.GetRequiredService<MainWindow>().ShowPage(typeof(ToolsPage));

    public string? ChooseFileToSave(string suggestedName)
    {
        var dialog = new SaveFileDialog { FileName = suggestedName, Filter = FileFilter, DefaultExt = ".json" };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? ChooseFileToOpen()
    {
        var dialog = new OpenFileDialog { Filter = FileFilter };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public IReadOnlyList<string> ChooseVendorFiles()
    {
        var dialog = new OpenFileDialog { Filter = "CSV (*.csv)|*.csv", Multiselect = true };
        return dialog.ShowDialog() == true ? dialog.FileNames : [];
    }

    public void ShowApply(ChangeRequest? change, Guid? interfaceGuid)
    {
        using var viewModel = ActivatorUtilities.CreateInstance<ApplyViewModel>(services);
        viewModel.Initialize(change, interfaceGuid);
        ShowDialog(new ApplyWindow(viewModel));
    }

    public async Task ReportAsync(OperationResult result, string successMessage)
    {
        if (result.Status is OperationStatus.RevertedOnRequest or OperationStatus.RevertedUnconfirmed && result.Warnings.Count == 0)
        {
            NotifySuccess(Loc.Of(result.Status));
        }
        else if (!result.IsSuccess)
        {
            await ShowErrorAsync(Loc.Get("Result_FailedTitle"), Describe.Failure(result));
        }
        else if (result.Warnings.Count > 0)
        {
            await ShowErrorAsync(Loc.Get("Result_WarningTitle"), string.Join(Environment.NewLine, Describe.Warnings(result.Warnings).Prepend(successMessage)));
        }
        else
        {
            NotifySuccess(successMessage);
        }
    }

    public void OpenFolder(string path)
    {
        using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    public void Exit() => Application.Current.Shutdown();

    public void CopyText(string text) => Clipboard.SetDataObject(text, copy: true);

    private static bool ShowDialog(Window window)
    {
        SetOwner(window);
        return window.ShowDialog() == true;
    }

    /// <summary>The main window cannot own a dialog while it is hidden in the notification area.</summary>
    private static void SetOwner(Window window)
    {
        var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w != window) ?? Application.Current.MainWindow;
        if (owner is { IsVisible: true } && owner != window)
        {
            window.Owner = owner;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            window.ShowInTaskbar = true;
            window.Loaded += (_, _) => window.Activate();
        }
    }

    private static MessageBox CreateMessageBox(string title, string message)
    {
        var box = new MessageBox
        {
            Title = title,
            Content = new System.Windows.Controls.TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            MaxWidth = 560,
        };
        SetOwner(box);
        return box;
    }
}

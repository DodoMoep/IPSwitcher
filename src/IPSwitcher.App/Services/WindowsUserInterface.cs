using System.Diagnostics;
using System.Windows;
using IPSwitcher.App.Localization;
using IPSwitcher.App.ViewModels;
using IPSwitcher.App.Views;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Models;
using Microsoft.Extensions.DependencyInjection;
using Wpf.Ui;
using Wpf.Ui.Controls;
using MessageBox = Wpf.Ui.Controls.MessageBox;
using MessageBoxResult = Wpf.Ui.Controls.MessageBoxResult;

namespace IPSwitcher.App.Services;

public sealed class WindowsUserInterface(IServiceProvider services, ISnackbarService snackbar) : IUserInterface
{
    private static readonly TimeSpan _notificationTime = TimeSpan.FromSeconds(5);

    private static Window? Owner =>
        Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current.MainWindow;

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

    public void NotifySuccess(string message) =>
        snackbar.Show(Loc.Get("Result_SuccessTitle"), message, ControlAppearance.Success, new SymbolIcon(SymbolRegular.Checkmark24), _notificationTime);

    public string? PromptForText(string title, string label, string initialValue, Func<string, string?> validate)
    {
        var viewModel = new TextPromptViewModel(title, label, initialValue, validate);
        return new TextPromptWindow(viewModel) { Owner = Owner }.ShowDialog() == true ? viewModel.Text : null;
    }

    public bool ShowEditor(ProfileEditorViewModel editor) =>
        new ProfileEditorWindow(editor) { Owner = Owner }.ShowDialog() == true;

    public void ShowApply(ChangeRequest? change, Guid? interfaceGuid)
    {
        using var viewModel = ActivatorUtilities.CreateInstance<ApplyViewModel>(services);
        viewModel.Initialize(change, interfaceGuid);
        new ApplyWindow(viewModel) { Owner = Owner }.ShowDialog();
    }

    public async Task ReportAsync(OperationResult result, string successMessage)
    {
        if (!result.IsSuccess)
        {
            await ShowErrorAsync(Loc.Get("Result_FailedTitle"), Describe.Failure(result));
        }
        else if (result.Warnings.Count > 0)
        {
            await ShowErrorAsync(Loc.Get("Result_WarningTitle"), string.Join(Environment.NewLine, Describe.Warnings(result).Prepend(successMessage)));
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

    private static MessageBox CreateMessageBox(string title, string message) => new()
    {
        Title = title,
        Content = new System.Windows.Controls.TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
        Owner = Owner,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        MaxWidth = 560,
    };
}

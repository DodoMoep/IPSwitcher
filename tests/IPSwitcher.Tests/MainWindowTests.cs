using System.Runtime.ExceptionServices;
using IPSwitcher.App.Services;
using IPSwitcher.App.Views;
using IPSwitcher.Core.Models;
using IPSwitcher.Tests.Fakes;
using Wpf.Ui;
using Wpf.Ui.Abstractions;

namespace IPSwitcher.Tests;

public class MainWindowTests
{
    /// <summary>With a fixed theme the app once failed to start. Everything is in one test because there can be only one application object.</summary>
    [Fact]
    public void Starts_with_every_theme_and_can_switch_between_them()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                Run();
            }
            catch (Exception exception)
            {
                error = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            ExceptionDispatchInfo.Throw(error);
        }
    }

    private static void Run()
    {
        var app = new App.App { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        foreach (var start in Enum.GetValues<AppTheme>())
        {
            using var settings = new SettingsService(new MemoryDocument<AppSettings>(new AppSettings { Theme = start }));
            settings.LoadAsync().GetAwaiter().GetResult();
            var window = new MainWindow(settings, new NoPages(), new SnackbarService());

            // While the app is hidden in the notification area, the window has never been shown.
            foreach (var theme in Enum.GetValues<AppTheme>())
            {
                settings.UpdateAsync(s => s with { Theme = theme }).GetAwaiter().GetResult();
            }

            window.Close();
        }
    }

    private sealed class NoPages : INavigationViewPageProvider
    {
        public object? GetPage(Type pageType) => null;
    }
}

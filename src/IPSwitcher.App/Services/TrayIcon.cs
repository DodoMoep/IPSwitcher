using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using IPSwitcher.App.Localization;
using IPSwitcher.App.ViewModels;
using IPSwitcher.App.Views;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Profiles;
using Forms = System.Windows.Forms;

namespace IPSwitcher.App.Services;

/// <summary>Icon and menu in the notification area. Shown only if the app is set to keep running there.</summary>
public sealed partial class TrayIcon : IDisposable
{
    private readonly MainWindow _window;
    private readonly SettingsService _settings;
    private readonly ProfileService _profiles;
    private readonly INetworkMonitor _monitor;
    private readonly AdapterActions _adapters;
    private readonly RestoreActions _restore;
    private readonly IUserInterface _ui;
    private readonly Forms.NotifyIcon _icon;
    private readonly System.Drawing.Icon _image;

    public TrayIcon(
        MainWindow window,
        SettingsService settings,
        ProfileService profiles,
        INetworkMonitor monitor,
        AdapterActions adapters,
        RestoreActions restore,
        WindowsUserInterface ui)
    {
        _window = window;
        _settings = settings;
        _profiles = profiles;
        _monitor = monitor;
        _adapters = adapters;
        _restore = restore;
        _ui = ui;

        using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/IPSwitcher;component/Assets/IPSwitcher.ico")).Stream;
        _image = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
        _icon = new Forms.NotifyIcon { Icon = _image, Text = "IPSwitcher" };
        _icon.MouseClick += OnClick;
        ui.NotifiedWhileHidden += message => _icon.ShowBalloonTip(5000, "IPSwitcher", message, Forms.ToolTipIcon.Info);
        settings.Changed += (_, _) => ui.Post(UpdateVisibility);
        UpdateVisibility();
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _image.Dispose();
    }

    /// <summary>Built anew each time, so it always reflects the current profiles and adapters.</summary>
    internal ContextMenu CreateMenu()
    {
        var menu = new ContextMenu();
        menu.Items.Add(Item(Loc.Get("Tray_Open"), _window.BringToFront));
        menu.Items.Add(Item(Loc.Get("Tray_Interfaces"), () => _window.ShowPage(typeof(InterfacesPage))));
        menu.Items.Add(new Separator());
        menu.Items.Add(ProfileMenu("Tray_Favorites", OverviewViewModel.GetFavorites(_profiles)));
        menu.Items.Add(ProfileMenu("Tray_Recent", OverviewViewModel.GetRecent(_profiles)));
        menu.Items.Add(Menu(
            Loc.Get("Action_EnableDhcp"),
            GetAdapters().Where(a => a.CanEnableDhcp).Select(a => Dialog(a.Name, () => _adapters.EnableDhcp(a)))));
        menu.Items.Add(Dialog(Loc.Get("Tray_RestoreLast"), async () => await _restore.RestoreLastAsync()));
        menu.Items.Add(new Separator());
        menu.Items.Add(Dialog(Loc.Get("Tray_Exit"), Application.Current.Shutdown));
        return menu;
    }

    private static MenuItem Item(string text, Action action)
    {
        // An underscore would be taken for an access key.
        var item = new MenuItem { Header = new TextBlock { Text = text } };
        System.Windows.Automation.AutomationProperties.SetName(item, text);
        item.Click += (_, _) => action();
        return item;
    }

    /// <summary>
    /// An item that must not act while a dialog is open. This also keeps the app from exiting during a change.
    /// </summary>
    private static MenuItem Dialog(string text, Action action) => Item(text, () =>
    {
        if (!WindowsUserInterface.ActivateOpenDialog())
        {
            action();
        }
    });

    private static MenuItem Menu(string text, IEnumerable<MenuItem> items)
    {
        var menu = new MenuItem { Header = new TextBlock { Text = text } };
        System.Windows.Automation.AutomationProperties.SetName(menu, text);
        foreach (var item in items)
        {
            menu.Items.Add(item);
        }

        menu.IsEnabled = menu.Items.Count > 0;
        return menu;
    }

    private MenuItem ProfileMenu(string key, IEnumerable<NetworkProfile> profiles) =>
        Menu(Loc.Get(key), profiles.Select(profile => Menu(
            profile.Name,
            GetAdapters()
                .OrderByDescending(a => a.Adapter.Id == profile.PreferredInterface?.InterfaceGuid)
                .Select(a => Dialog(a.Name, () => _ui.ShowApply(ChangeRequest.ForProfile(profile), a.Adapter.Id))))));

    private IEnumerable<AdapterItem> GetAdapters() => _monitor.Adapters
        .Where(a => a.Configuration is not null && (_settings.Current.ShowVirtualAdapters || a.Kind != AdapterKind.Virtual))
        .OrderBy(a => a.Status)
        .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
        .Select(a => new AdapterItem(a));

    private void UpdateVisibility() => _icon.Visible = _settings.Current.CloseToTray;

    private void OnClick(object? sender, Forms.MouseEventArgs e)
    {
        if (e.Button == Forms.MouseButtons.Left)
        {
            _window.BringToFront();
            return;
        }

        if (e.Button != Forms.MouseButtons.Right)
        {
            return;
        }

        var menu = CreateMenu();
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        menu.IsOpen = true;

        // Without the focus the menu would not close when the user clicks elsewhere.
        if (PresentationSource.FromVisual(menu) is HwndSource source)
        {
            SetForegroundWindow(source.Handle);
        }
    }

    [System.Runtime.InteropServices.LibraryImport("user32.dll")]
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);
}

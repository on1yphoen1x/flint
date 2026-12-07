using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Flint.Core;
using Flint.Ember;
using Flint.Media;
using Forms = System.Windows.Forms;

namespace Flint;

public partial class App : System.Windows.Application
{
    private Mutex? _instanceLock;
    private Forms.NotifyIcon? _tray;
    private Forms.ToolStripMenuItem? _updateItem;
    private AvailableUpdate? _pendingUpdate;
    private SettingsWindow? _settingsWindow;
    private MediaWatcher? _media;
    private EmberBridge? _ember;
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromHours(6) };

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Updater.CleanUpOldVersion();

        var args = e.Args;
        if (!args.Contains("--portable") && Installer.InstallAndRelaunch())
        {
            Shutdown();
            return;
        }

        _instanceLock = new Mutex(false, @"Local\FlintIsland");
        var waitFor = args.Contains("--updated") || args.Contains("--installed") ? TimeSpan.FromSeconds(10) : TimeSpan.Zero;
        bool acquired;
        try
        {
            acquired = _instanceLock.WaitOne(waitFor);
        }
        catch (AbandonedMutexException)
        {
            acquired = true;
        }
        if (!acquired)
        {
            Shutdown();
            return;
        }

        _media = new MediaWatcher(Dispatcher);
        _ember = new EmberBridge(Dispatcher);
        CreateTray();

        var island = new IslandWindow(_media, _ember);
        island.Show();

        _ember.Start();
        await _media.StartAsync();

        if (args.Contains("--installed"))
            _tray!.ShowBalloonTip(6000, "Flint is running",
                "Look at the top of your screen. Right-click the Flint icon down here for settings.", Forms.ToolTipIcon.None);

        _updateTimer.Tick += async (_, _) => await CheckForUpdatesAsync(false);
        _updateTimer.Start();
        await CheckForUpdatesAsync(false);
    }

    private void CreateTray()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Settings", null, (_, _) => ShowSettings());
        _updateItem = new Forms.ToolStripMenuItem("Install update", null, async (_, _) => await InstallPendingAsync()) { Visible = false };
        menu.Items.Add(_updateItem);
        menu.Items.Add("Check for updates", null, async (_, _) => await CheckForUpdatesAsync(true));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Uninstall Flint", null, (_, _) => ConfirmUninstall());
        menu.Items.Add("Quit Flint", null, (_, _) => Quit());

        _tray = new Forms.NotifyIcon
        {
            Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Application,
            Text = "Flint",
            ContextMenuStrip = menu,
            Visible = true
        };
        _tray.DoubleClick += (_, _) => ShowSettings();
        _tray.BalloonTipClicked += async (_, _) =>
        {
            if (_pendingUpdate != null)
                await InstallPendingAsync();
        };
    }

    private void ShowSettings()
    {
        if (_settingsWindow != null)
        {
            _settingsWindow.Activate();
            return;
        }
        _settingsWindow = new SettingsWindow(() => CheckForUpdatesAsync(false));
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private async Task<bool> CheckForUpdatesAsync(bool announceResult)
    {
        var update = await Updater.CheckAsync();
        if (update == null)
        {
            if (announceResult)
                _tray?.ShowBalloonTip(4000, "Flint is up to date", $"You have build {Updater.CurrentBuild}.", Forms.ToolTipIcon.None);
            return false;
        }

        var isNew = _pendingUpdate?.Build != update.Build;
        _pendingUpdate = update;
        if (_updateItem != null)
        {
            _updateItem.Text = $"Install update (build {update.Build})";
            _updateItem.Visible = true;
        }
        if (isNew || announceResult)
            _tray?.ShowBalloonTip(6000, "Flint update ready", $"Build {update.Build} is out. Click here to install it.", Forms.ToolTipIcon.None);
        return true;
    }

    private async Task InstallPendingAsync()
    {
        if (_pendingUpdate == null)
            return;
        try
        {
            await Updater.InstallAsync(_pendingUpdate);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Flint couldn't update: {ex.Message}", "Flint", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ConfirmUninstall()
    {
        var answer = System.Windows.MessageBox.Show(
            "This removes Flint, its Start menu shortcut and its settings from this PC.",
            "Uninstall Flint", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK)
            return;
        Installer.Uninstall();
        Quit();
    }

    private void Quit()
    {
        _ember?.Stop();
        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_tray != null)
            _tray.Visible = false;
        try
        {
            _instanceLock?.ReleaseMutex();
        }
        catch (ApplicationException)
        {
        }
        base.OnExit(e);
    }
}

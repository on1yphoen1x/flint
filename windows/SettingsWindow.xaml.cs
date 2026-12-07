using System;
using System.Collections.Generic;
using System.Windows;
using Flint.Core;
using Forms = System.Windows.Forms;

namespace Flint;

public partial class SettingsWindow : Window
{
    private readonly List<(MonitorChoice Choice, string Device)> _monitorOptions = new();
    private readonly Func<System.Threading.Tasks.Task<bool>> _checkForUpdates;
    private bool _loading = true;

    public SettingsWindow(Func<System.Threading.Tasks.Task<bool>> checkForUpdates)
    {
        _checkForUpdates = checkForUpdates;
        InitializeComponent();
        Load();
        _loading = false;
    }

    private void Load()
    {
        var settings = AppSettings.Current;
        topOption.IsChecked = settings.Placement == IslandPlacement.TopCentre;
        taskbarOption.IsChecked = settings.Placement == IslandPlacement.AboveTaskbar;

        _monitorOptions.Add((MonitorChoice.Primary, ""));
        monitorPicker.Items.Add("Main display");
        _monitorOptions.Add((MonitorChoice.FollowMouse, ""));
        monitorPicker.Items.Add("Whichever display the mouse is on");
        var screens = Forms.Screen.AllScreens;
        for (var i = 0; i < screens.Length; i++)
        {
            _monitorOptions.Add((MonitorChoice.Specific, screens[i].DeviceName));
            monitorPicker.Items.Add(ScreenPlacement.Describe(screens[i], i));
        }
        var selected = _monitorOptions.FindIndex(o => o.Choice == settings.Monitor &&
            (o.Choice != MonitorChoice.Specific || o.Device == settings.MonitorDevice));
        monitorPicker.SelectedIndex = Math.Max(selected, 0);

        onlyWhenActiveOption.IsChecked = settings.OnlyWhenActive;
        fullscreenOption.IsChecked = settings.HideInFullscreen;
        clockOption.IsChecked = settings.ShowClock;
        emberOption.IsChecked = settings.ShowEmber;
        startupOption.IsChecked = Installer.StartsWithWindows;
        versionText.Text = $"Build {Updater.CurrentBuild}";
    }

    private void OnChanged(object sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        var settings = AppSettings.Current;
        settings.Placement = taskbarOption.IsChecked == true ? IslandPlacement.AboveTaskbar : IslandPlacement.TopCentre;
        if (monitorPicker.SelectedIndex >= 0)
        {
            var option = _monitorOptions[monitorPicker.SelectedIndex];
            settings.Monitor = option.Choice;
            settings.MonitorDevice = option.Device;
        }
        settings.OnlyWhenActive = onlyWhenActiveOption.IsChecked == true;
        settings.HideInFullscreen = fullscreenOption.IsChecked == true;
        settings.ShowClock = clockOption.IsChecked == true;
        settings.ShowEmber = emberOption.IsChecked == true;
        settings.Save();
    }

    private void OnStartupChanged(object sender, RoutedEventArgs e)
    {
        if (!_loading)
            Installer.StartsWithWindows = startupOption.IsChecked == true;
    }

    private async void OnCheckUpdatesClick(object sender, RoutedEventArgs e)
    {
        updateButton.IsEnabled = false;
        versionText.Text = "Checking...";
        var found = await _checkForUpdates();
        versionText.Text = found ? "An update is ready. Use the tray icon to install it." : $"Build {Updater.CurrentBuild} is the latest.";
        updateButton.IsEnabled = true;
    }
}

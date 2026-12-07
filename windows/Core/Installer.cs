using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace Flint.Core;

/// Copies Flint into the user's Programs folder on first run so it doesn't live in Downloads.
public static class Installer
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "Flint";

    public static string InstallFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Flint");

    public static string InstalledExe => Path.Combine(InstallFolder, "Flint.exe");

    private static string ShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Flint.lnk");

    public static bool IsInstalled =>
        string.Equals(Path.GetFullPath(Environment.ProcessPath ?? ""), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase);

    public static bool StartsWithWindows
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunValue) != null;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value)
                key.SetValue(RunValue, $"\"{InstalledExe}\"");
            else
                key.DeleteValue(RunValue, false);
        }
    }

    /// Returns true when the installed copy was launched and this process should exit.
    public static bool InstallAndRelaunch()
    {
        var source = Environment.ProcessPath;
        if (source == null || IsInstalled)
            return false;

        try
        {
            Directory.CreateDirectory(InstallFolder);
            foreach (var running in Process.GetProcessesByName("Flint"))
            {
                if (running.Id == Environment.ProcessId)
                    continue;
                try
                {
                    running.Kill();
                    running.WaitForExit(3000);
                }
                catch (Exception)
                {
                }
            }
            File.Copy(source, InstalledExe, true);
            CreateShortcut();
            StartsWithWindows = true;
            Process.Start(new ProcessStartInfo(InstalledExe, "--installed") { UseShellExecute = false });
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static void Uninstall()
    {
        StartsWithWindows = false;
        TryDelete(ShortcutPath);
        var settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Flint");
        // The exe can't delete itself while running, so a short-lived cmd waits for it to exit first.
        var script = $"/c timeout /t 2 /nobreak >nul & rmdir /s /q \"{InstallFolder}\" & rmdir /s /q \"{settings}\"";
        Process.Start(new ProcessStartInfo("cmd.exe", script) { CreateNoWindow = true, UseShellExecute = false });
    }

    private static void CreateShortcut()
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType == null)
            return;
        dynamic shell = Activator.CreateInstance(shellType)!;
        dynamic shortcut = shell.CreateShortcut(ShortcutPath);
        shortcut.TargetPath = InstalledExe;
        shortcut.WorkingDirectory = InstallFolder;
        shortcut.Description = "Flint";
        shortcut.Save();
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception)
        {
        }
    }
}

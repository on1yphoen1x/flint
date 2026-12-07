using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Flint.Core;

public sealed record AvailableUpdate(int Build, string DownloadUrl);

/// Windows builds are published to the same repo as the Mac app, tagged win-build-N.
public static class Updater
{
    private const string ReleasesUrl = "https://api.github.com/repos/on1yphoen1x/flint/releases?per_page=30";
    private const string AssetName = "Flint-Windows.exe";
    private static readonly Regex TagPattern = new(@"^win-build-(\d+)$", RegexOptions.Compiled);
    private static readonly HttpClient Http = CreateClient();

    public static int CurrentBuild => Assembly.GetEntryAssembly()?.GetName().Version?.Build ?? 0;

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Flint-Windows");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static async Task<AvailableUpdate?> CheckAsync()
    {
        try
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(ReleasesUrl));
            AvailableUpdate? best = null;
            foreach (var release in doc.RootElement.EnumerateArray())
            {
                var match = TagPattern.Match(release.GetProperty("tag_name").GetString() ?? "");
                if (!match.Success)
                    continue;
                var build = int.Parse(match.Groups[1].Value);
                if (build <= CurrentBuild || (best != null && build <= best.Build))
                    continue;
                foreach (var asset in release.GetProperty("assets").EnumerateArray())
                {
                    if (asset.GetProperty("name").GetString() == AssetName)
                        best = new AvailableUpdate(build, asset.GetProperty("browser_download_url").GetString()!);
                }
            }
            return best;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static async Task InstallAsync(AvailableUpdate update)
    {
        var exePath = Environment.ProcessPath ?? throw new InvalidOperationException("Flint couldn't find its own file.");
        var newPath = exePath + ".new";
        var oldPath = exePath + ".old";

        await using (var download = await Http.GetStreamAsync(update.DownloadUrl))
        await using (var file = File.Create(newPath))
            await download.CopyToAsync(file);

        // A running exe can't be overwritten on Windows, but it can be renamed out of the way.
        File.Move(exePath, oldPath, true);
        File.Move(newPath, exePath, true);

        Process.Start(new ProcessStartInfo(exePath, "--updated") { UseShellExecute = false });
        System.Windows.Application.Current.Shutdown();
    }

    public static void CleanUpOldVersion()
    {
        var exePath = Environment.ProcessPath;
        if (exePath == null)
            return;
        try
        {
            File.Delete(exePath + ".old");
            File.Delete(exePath + ".new");
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

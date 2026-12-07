using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Flint.Core;

public enum IslandPlacement
{
    TopCentre,
    AboveTaskbar
}

public enum MonitorChoice
{
    Primary,
    FollowMouse,
    Specific
}

public sealed class AppSettings
{
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Flint");
    private static readonly string FilePath = Path.Combine(Folder, "settings.json");
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public IslandPlacement Placement { get; set; } = IslandPlacement.TopCentre;
    public MonitorChoice Monitor { get; set; } = MonitorChoice.Primary;
    public string MonitorDevice { get; set; } = "";
    public bool OnlyWhenActive { get; set; }
    public bool HideInFullscreen { get; set; } = true;
    public bool ShowEmber { get; set; } = true;
    public bool ShowClock { get; set; } = true;

    public static event Action? Changed;

    public static AppSettings Current { get; private set; } = Load();

    private static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions) ?? new AppSettings();
        }
        catch (JsonException)
        {
        }
        catch (IOException)
        {
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch (IOException)
        {
        }
        Changed?.Invoke();
    }
}

using System.Text.Json;

namespace RoutEx;

/// <summary>Saved settings of a device.</summary>
/// <summary>Apps = null: all of the source's sound, otherwise only the sound of the chosen apps (process names).</summary>
public record DeviceSettings(bool On, double Volume, int Delay, bool Muted, string[]? Apps = null,
    bool Except = false, string[]? Excluded = null);

/// <summary>General settings from the "General" tab.</summary>
public record GeneralSettings(bool StartWithWindows, bool RunInTray, bool StartMinimized, int BufferMs,
    bool AutoUpdate = true)
{
    public static GeneralSettings Default => new(false, false, false, 10);
}

/// <summary>Remembers the settings per device (by device id) in %LOCALAPPDATA%\RoutEx\devices.json.</summary>
public static class SettingsStore
{
    private static readonly string FilePath = Path.Combine(
        AppPaths.Dir, "devices.json");

    public static Dictionary<string, DeviceSettings> Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var d = JsonSerializer.Deserialize<Dictionary<string, DeviceSettings>>(File.ReadAllText(FilePath));
                if (d != null) return d;
            }
        }
        catch { }
        return new Dictionary<string, DeviceSettings>();
    }

    private static readonly string GeneralPath = Path.Combine(
        AppPaths.Dir, "general.json");

    public static GeneralSettings LoadGeneral()
    {
        try
        {
            if (File.Exists(GeneralPath))
                return JsonSerializer.Deserialize<GeneralSettings>(File.ReadAllText(GeneralPath)) ?? GeneralSettings.Default;
        }
        catch { }
        return GeneralSettings.Default;
    }

    public static void SaveGeneral(GeneralSettings s)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(GeneralPath)!);
            File.WriteAllText(GeneralPath, JsonSerializer.Serialize(s));
        }
        catch { }
    }

    public static void Save(Dictionary<string, DeviceSettings> data)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}

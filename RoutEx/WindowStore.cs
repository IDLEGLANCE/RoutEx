using System.Text.Json;

namespace RoutEx;

public record WindowState(int X, int Y, int W, int H, double K = 1);

/// <summary>Remembers window size and position between starts (%LOCALAPPDATA%\RoutEx\window.json).</summary>
public static class WindowStore
{
    private static readonly string FilePath = Path.Combine(
        AppPaths.Dir, "window.json");

    public static WindowState? Load()
    {
        try
        {
            return File.Exists(FilePath)
                ? JsonSerializer.Deserialize<WindowState>(File.ReadAllText(FilePath))
                : null;
        }
        catch { return null; }
    }

    public static void Save(WindowState state)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(state));
        }
        catch { }
    }
}

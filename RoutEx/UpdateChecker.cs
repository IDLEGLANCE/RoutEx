using System.Net.Http;
using System.Text.Json;

namespace RoutEx;

/// <summary>
/// Asks GitHub for the latest release. Nothing about the user or the PC is sent, and nothing is downloaded
/// or installed: the app only shows that a newer version exists. The result is remembered in
/// %LOCALAPPDATA%\RoutEx\update.json so that GitHub is asked at most once per day.
/// </summary>
internal static class UpdateChecker
{
    private const string LatestUrl = "https://api.github.com/repos/IDLEGLANCE/RoutEx/releases/latest";
    private static readonly string FilePath = Path.Combine(AppPaths.Dir, "update.json");

    private record State(DateTime LastCheckUtc, string? Latest);

    /// <summary>A newer version than the running one, or null.</summary>
    public static string? Available => Newer(Load()?.Latest);

    public static bool IsDue => Load() is not { } s || DateTime.UtcNow - s.LastCheckUtc >= TimeSpan.FromDays(1)
                                || s.LastCheckUtc > DateTime.UtcNow;

    public static string ReleaseUrl(string version) => $"{AppInfo.RepoUrl}/releases/tag/v{version}";

    /// <summary>Returns false if GitHub could not be reached.</summary>
    public static async Task<bool> CheckAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("RoutEx"); // GitHub rejects requests without one
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            using var json = JsonDocument.Parse(await http.GetStringAsync(LatestUrl));
            var tag = json.RootElement.GetProperty("tag_name").GetString()?.TrimStart('v');
            // Only a plain version number is accepted, it ends up in the release address.
            if (!Version.TryParse(tag, out var v) || v.Build < 0) return false;
            Save(new State(DateTime.UtcNow, v.ToString(3)));
            return true;
        }
        catch { return false; }
    }

    private static string? Newer(string? latest) =>
        Version.TryParse(latest, out var l) && Version.TryParse(AppInfo.Version, out var mine) && l > mine ? latest : null;

    private static State? Load()
    {
        try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<State>(File.ReadAllText(FilePath)) : null; }
        catch { return null; }
    }

    private static void Save(State s)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(s));
        }
        catch { }
    }
}

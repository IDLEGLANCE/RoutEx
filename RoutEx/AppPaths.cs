namespace RoutEx;

/// <summary>Data folder of the app: %LOCALAPPDATA%\RoutEx.</summary>
internal static class AppPaths
{
    public static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RoutEx");
}

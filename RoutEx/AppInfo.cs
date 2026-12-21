using System.Reflection;

namespace RoutEx;

public static class AppInfo
{
    /// <summary>Address of the project page on GitHub.</summary>
    public const string RepoUrl = "https://github.com/IDLEGLANCE/RoutEx";

    /// <summary>Version in the format YY.MM.N, for example 26.12.1. The source is &lt;Version&gt; in RoutEx.csproj.</summary>
    public static string Version
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v == null ? "?" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }
}

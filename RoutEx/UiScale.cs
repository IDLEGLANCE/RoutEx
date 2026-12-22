using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;

namespace RoutEx;

/// <summary>
/// Makes the app keep the proportions it has on a 1080p screen. The window grows with the screen resolution,
/// and the content is zoomed by the part that the Windows display scaling does not already cover.
/// </summary>
internal static class UiScale
{
    /// <summary>Window size in pixels on a 1080p screen at 100 %.</summary>
    public const int BaseWidth = 1023, BaseHeight = 658;

    private const double ReferenceSide = 1080;

    /// <summary>Additional zoom of the content on top of the Windows scaling (never below 1).</summary>
    public static double Zoom { get; set; } = 1;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    /// <summary>
    /// For the screen the window is on: Factor = window pixels relative to the base size,
    /// Zoom = content zoom that is needed in addition to the Windows scaling.
    /// </summary>
    public static (double Factor, double Zoom) For(AppWindow window, IntPtr hWnd)
    {
        var dpi = Math.Max(1, GetDpiForWindow(hWnd) / 96.0);
        var area = DisplayArea.GetFromWindowId(window.Id, DisplayAreaFallback.Nearest);
        var factor = Math.Max(dpi, Math.Min(area.OuterBounds.Width, area.OuterBounds.Height) / ReferenceSide);
        // Never larger than what fits on the screen.
        var fit = Math.Min((double)area.WorkArea.Width / BaseWidth, (double)area.WorkArea.Height / BaseHeight);
        factor = Math.Min(factor, Math.Max(1, fit));
        return (factor, Math.Max(1, factor / dpi));
    }
}

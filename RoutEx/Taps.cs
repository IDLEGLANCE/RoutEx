using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace RoutEx;

internal static class Taps
{
    /// <summary>
    /// Turns off double-tap detection for an element and all its children. Otherwise Windows takes a quick
    /// second click on the same element for a double click and does not raise "Tapped": every second click was
    /// lost. Setting only the element with the handler is not enough, because the gesture belongs to the child
    /// under the mouse pointer (shape, icon, text).
    /// </summary>
    public static void NoDoubleTap(FrameworkElement root)
    {
        void Walk(DependencyObject d)
        {
            if (d is UIElement u) u.IsDoubleTapEnabled = false;
            var n = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < n; i++) Walk(VisualTreeHelper.GetChild(d, i));
        }
        root.IsDoubleTapEnabled = false;
        if (root.IsLoaded) Walk(root);
        root.Loaded += (_, _) => Walk(root);
    }
}

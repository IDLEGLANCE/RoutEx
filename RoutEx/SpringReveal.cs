using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace RoutEx;

/// <summary>
/// Expands an area with the same springy animation as the device rows:
/// a short overshoot when opening, a fast, soft ease-out when closing.
/// </summary>
internal sealed class SpringReveal
{
    private readonly Grid _host;
    private readonly FrameworkElement _content;
    private bool _open, _animating;
    private double _full, _h0, _h1;
    private DateTime _t0;

    public bool IsOpen => _open;

    /// <param name="host">Container whose height is animated (it sits in the layout).</param>
    /// <param name="content">Content inside the container, aligned to the top.</param>
    public SpringReveal(Grid host, FrameworkElement content)
    {
        _host = host;
        _content = content;
        host.Height = 0;
        host.Visibility = Visibility.Collapsed;
        content.VerticalAlignment = VerticalAlignment.Top;
        content.Opacity = 0;
    }

    public void Set(bool open, double width)
    {
        _content.Measure(new Windows.Foundation.Size(Math.Max(width, 100), double.PositiveInfinity));
        _full = _content.DesiredSize.Height;
        _open = open;
        _h0 = _host.Height;
        _h1 = open ? _full : 0;
        _t0 = DateTime.UtcNow;
        if (open) _host.Visibility = Visibility.Visible;
        if (!_animating)
        {
            _animating = true;
            CompositionTarget.Rendering += OnFrame;
        }
    }

    private void OnFrame(object? sender, object e)
    {
        var dur = _open ? 430.0 : 200.0;
        var t = Math.Clamp((DateTime.UtcNow - _t0).TotalMilliseconds / dur, 0, 1);
        var k = _open ? EaseOutBack(t, 1.9) : 1 - Math.Pow(1 - t, 3);
        var h = Math.Max(0, _h0 + (_h1 - _h0) * k);
        _host.Height = h;
        _host.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, _host.ActualWidth, h) };
        _content.Opacity = _full > 0 ? Math.Clamp(h / _full, 0, 1) : 0;
        if (t >= 1)
        {
            if (!_open) _host.Visibility = Visibility.Collapsed;
            CompositionTarget.Rendering -= OnFrame;
            _animating = false;
        }
    }

    private static double EaseOutBack(double t, double c1)
    {
        var c3 = c1 + 1;
        var u = t - 1;
        return 1 + c3 * u * u * u + c1 * u * u;
    }
}

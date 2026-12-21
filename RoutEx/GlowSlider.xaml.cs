using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace RoutEx;

/// <summary>Custom slider with a glowing fill and a glowing thumb.</summary>
public sealed partial class GlowSlider : UserControl
{
    private const float BarHeight = 4;
    private const double Inset = 10; // half the thumb diameter

    private double _min, _max = 100, _value;
    private Color _accent = Color.FromArgb(255, 0xB9, 0xA7, 0xFF);
    private bool _drag;
    private DropShadow? _barShadow, _thumbShadow;
    private SpriteVisual? _barVisual;

    public event EventHandler<double>? ValueChanged;

    public GlowSlider()
    {
        InitializeComponent();
        Fill.Background = new SolidColorBrush(_accent);

        // The glow is only created once the slider has really been measured as visible
        // (the delay slider initially sits in a collapsed area).
        Host.SizeChanged += (_, _) =>
        {
            if (Host.ActualWidth > 2 * Inset) InitGlow();
            LayoutParts();
        };
        IsEnabledChanged += (_, _) => ApplyEnabled();

        Host.PointerPressed += (_, e) =>
        {
            if (!IsEnabled) return;
            _drag = true;
            Host.CapturePointer(e.Pointer);
            SetFromX(e.GetCurrentPoint(Host).Position.X);
        };
        Host.PointerMoved += (_, e) =>
        {
            if (_drag) SetFromX(e.GetCurrentPoint(Host).Position.X);
        };
        Host.PointerReleased += (_, e) => { _drag = false; Host.ReleasePointerCapture(e.Pointer); };
        Host.PointerCaptureLost += (_, _) => _drag = false;
    }

    public double Minimum { get => _min; set { _min = value; LayoutParts(); } }
    public double Maximum { get => _max; set { _max = value; LayoutParts(); } }

    public double Value
    {
        get => _value;
        set
        {
            var v = Math.Clamp(value, _min, _max);
            if (Math.Abs(v - _value) < 1e-9) return;
            _value = v;
            LayoutParts();
            ValueChanged?.Invoke(this, v);
        }
    }

    public void SetAccent(Color c)
    {
        _accent = c;
        ApplyEnabled();
        if (_barShadow != null) _barShadow.Color = c;
        if (_thumbShadow != null) _thumbShadow.Color = c;
    }

    private void SetFromX(double x)
    {
        var w = Host.ActualWidth;
        if (w <= 2 * Inset) return;
        var frac = Math.Clamp((x - Inset) / (w - 2 * Inset), 0, 1);
        Value = _min + frac * (_max - _min);
    }

    private void LayoutParts()
    {
        var w = Host.ActualWidth;
        if (w <= 2 * Inset) return;
        var span = _max - _min;
        var frac = span > 0 ? (_value - _min) / span : 0;
        var x = Inset + (w - 2 * Inset) * frac;
        var m = new Thickness(x - Inset, 0, 0, 0);
        Thumb.Margin = m;
        ThumbGlow.Margin = m;
        var fillW = Math.Max(0, x - Inset);
        Fill.Width = fillW;
        if (_barVisual != null)
        {
            _barVisual.Size = new Vector2((float)Math.Max(0.01, fillW), BarHeight);
            _barVisual.Offset = new Vector3((float)Inset, (float)((Host.Height - BarHeight) / 2), 0);
        }
    }

    private void InitGlow()
    {
        if (_barShadow != null) return;
        (_barShadow, _barVisual) = Glow.Create(BarGlow, _accent, 14, 0.9f, new Vector2(1, BarHeight), solidBar: true);

        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            (_thumbShadow, _) = Glow.Create(ThumbGlow, _accent, 16, 0.95f, new Vector2(20, 20), Glow.Mask(Thumb));
            ApplyEnabled();
        });
        LayoutParts();
        ApplyEnabled();
    }

    private void ApplyEnabled()
    {
        var on = IsEnabled;
        Fill.Background = new SolidColorBrush(on ? _accent : Color.FromArgb(255, 0x6B, 0x64, 0x78));
        if (_barShadow != null) Glow.FadeTo(_barShadow, on ? 0.9f : 0f, 220);
        if (_thumbShadow != null) Glow.FadeTo(_thumbShadow, on ? 0.95f : 0f, 220);
    }
}

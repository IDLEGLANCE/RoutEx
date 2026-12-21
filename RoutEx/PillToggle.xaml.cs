using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace RoutEx;

/// <summary>Round on/off switch in the style of the app: the thumb overshoots slightly when toggled.</summary>
public sealed partial class PillToggle : UserControl
{
    private const double Travel = 22; // travel of the thumb (width 52, thumb 22, margin 4)
    private bool _on;

    public event Action<bool>? Toggled;

    public PillToggle()
    {
        InitializeComponent();
        Taps.NoDoubleTap(Host); // otherwise a quick second click gets lost
        Host.Tapped += (_, e) =>
        {
            e.Handled = true;
            Set(!_on, true);
            Toggled?.Invoke(_on);
        };
    }

    public bool IsOn
    {
        get => _on;
        set => Set(value, false);
    }

    private void Set(bool on, bool animate)
    {
        _on = on;
        if (!animate)
        {
            KnobX.X = on ? Travel : 0;
            OnBg.Opacity = on ? 1 : 0;
            KnobOn.Opacity = on ? 1 : 0;
            return;
        }

        var sb = new Storyboard();
        Add(sb, KnobX, "X", on ? Travel : 0, 300, new BackEase { Amplitude = 0.7, EasingMode = EasingMode.EaseOut });
        Add(sb, OnBg, "Opacity", on ? 1 : 0, 160, new CubicEase { EasingMode = EasingMode.EaseOut });
        Add(sb, KnobOn, "Opacity", on ? 1 : 0, 160, new CubicEase { EasingMode = EasingMode.EaseOut });
        sb.Begin();
    }

    private static void Add(Storyboard sb, DependencyObject target, string prop, double to, double ms, EasingFunctionBase ease)
    {
        var a = new DoubleAnimation { To = to, Duration = TimeSpan.FromMilliseconds(ms), EasingFunction = ease };
        Storyboard.SetTarget(a, target);
        Storyboard.SetTargetProperty(a, prop);
        sb.Children.Add(a);
    }
}

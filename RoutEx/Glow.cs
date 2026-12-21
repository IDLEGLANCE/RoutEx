using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace RoutEx;

/// <summary>Soft colored glow via a composition DropShadow.</summary>
internal static class Glow
{
    /// <summary>
    /// Attaches a glow to <paramref name="host"/>. The host must sit BEHIND the glowing element,
    /// otherwise its area is covered.
    /// </summary>
    public static (DropShadow Shadow, SpriteVisual Visual) Create(
        FrameworkElement host, Color color, float blur, float opacity, Vector2 size,
        CompositionBrush? mask = null, bool solidBar = false)
    {
        var comp = ElementCompositionPreview.GetElementVisual(host).Compositor;
        var shadow = comp.CreateDropShadow();
        shadow.Color = color;
        shadow.BlurRadius = blur;
        shadow.Opacity = opacity;
        if (mask != null) shadow.Mask = mask;

        var visual = comp.CreateSpriteVisual();
        visual.Size = size;
        visual.Shadow = shadow;
        if (solidBar) visual.Brush = comp.CreateColorBrush(color);
        ElementCompositionPreview.SetElementChildVisual(host, visual);
        return (shadow, visual);
    }

    public static CompositionBrush? Mask(UIElement e) => e switch
    {
        Shape s => s.GetAlphaMask(),
        TextBlock t => t.GetAlphaMask(),
        _ => null,
    };

    public static void FadeTo(DropShadow shadow, float to, double ms = 260)
    {
        var a = shadow.Compositor.CreateScalarKeyFrameAnimation();
        a.InsertKeyFrame(1f, to);
        a.Duration = TimeSpan.FromMilliseconds(ms);
        shadow.StartAnimation("Opacity", a);
    }
}

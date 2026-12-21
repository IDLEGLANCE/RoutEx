using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI;

namespace RoutEx;

public sealed partial class DeviceRow : UserControl
{
    private static readonly Color Dark = Color.FromArgb(255, 0x1A, 0x14, 0x24);
    private static readonly Color OffTile = Color.FromArgb(255, 0x26, 0x20, 0x33);
    private static readonly Color OffIcon = Color.FromArgb(255, 0xA7, 0x9F, 0xB8);
    private const double AnimMs = 420;
    private const float MuteGlowOpacity = 0.9f; // glow of the mute icon on hover (like the gear)
    private const int N = ShapeCatalog.N;
    private static readonly double[] Theta = ShapeCatalog.Theta;

    // "off": rounded square (superellipse)
    private static readonly double[] ROff = Theta
        .Select(t => 23.5 / Math.Pow(Math.Pow(Math.Abs(Math.Cos(t)), 4) + Math.Pow(Math.Abs(Math.Sin(t)), 4), 0.25))
        .ToArray();

    private readonly Color _accent;
    private readonly double[] _rOn;
    private readonly SolidColorBrush _tileBrush = new(OffTile);
    private readonly SolidColorBrush _iconBrush = new(OffIcon);
    private string _prefix;
    private bool _isSource;
    private bool _on;
    private int _delayMs;

    // ---- Interface to the audio engine ----
    public string DeviceId { get; }
    public bool IsOn => _on;
    public bool IsSource => _isSource;
    public bool IsMuted => _muted;
    public double Volume01 => MiniSlider.Value / 100.0;

    public event Action<DeviceRow, bool>? PowerChanged;
    public event Action<DeviceRow, double>? VolumeChanged;
    public event Action<DeviceRow, bool>? MuteChanged;
    public event Action<DeviceRow, int>? DelayChanged;

    public int DelayMs => _delayMs;

    /// <summary>Sets the volume without raising the event (e.g. when taking over the Windows volume).</summary>
    public void SetVolumeSilently(double volume01)
    {
        _silent = true;
        MiniSlider.Value = Math.Round(Math.Clamp(volume01, 0, 1) * 100);
        _silent = false;
    }

    private bool _muted;

    private void ApplyMuteVisual(bool m)
    {
        MuteIcon.Text = m ? "\uE74F" : "\uE767";
        Tile.Opacity = m ? 0.4 : 1;
        // Different icon: rebuild the mask and the size of the glow.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, RefreshMuteGlow);
    }

    private void RefreshMuteGlow()
    {
        if (_muteShadow == null || _muteVisual == null) return;
        var size = new Vector2((float)MuteIcon.ActualWidth, (float)MuteIcon.ActualHeight);
        _muteShadow.Mask = Glow.Mask(MuteIcon);
        _muteVisual.Size = size;
        _muteVisual.Offset = new Vector3((22 - size.X) / 2, (22 - size.Y) / 2, 0);
    }

    /// <summary>Restores saved settings without raising events (call before connecting the events).</summary>
    public void Restore(bool on, double volume01, int delayMs, bool muted, string[]? apps = null)
    {
        if (apps != null)
        {
            _apps.Clear();
            _apps.AddRange(apps);
            UpdateBadge();
        }
        if (!_isSource)
        {
            _silent = true;
            MiniSlider.Value = Math.Round(Math.Clamp(volume01, 0, 1) * 100);
            _silent = false;
        }
        DelaySlider.Value = Math.Clamp(delayMs, 0, 400);
        if (muted)
        {
            _muted = true;
            ApplyMuteVisual(true);
        }
        if (!_isSource) SetOn(on, false);
    }

    /// <summary>Switches the device on/off without an event (e.g. when it could not be started).</summary>
    public void SetPower(bool on) => SetOn(on, true);

    private bool _silent;

    public DeviceRow(DeviceInfo info, Color accent, bool first, int shapeIndex)
    {
        InitializeComponent();
        DeviceId = info.Id;
        Root.BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0);

        _accent = accent;
        _isSource = info.IsDefault;
        _rOn = ShapeCatalog.Radii(shapeIndex);
        MiniSlider.SetAccent(accent);
        DelaySlider.SetAccent(accent);

        Shape.Fill = _tileBrush;
        Icon.Foreground = _iconBrush;
        Icon.Glyph = info.Glyph;
        NameText.Text = info.Name;
        _prefix = info.IsDefault ? "Default device · Source" : "Output device";
        SetDelay(0);

        MiniSlider.ValueChanged += (_, v) =>
        {
            ValueText.Text = ((int)Math.Round(v)).ToString();
            if (!_silent) VolumeChanged?.Invoke(this, v / 100.0);
        };
        DelaySlider.ValueChanged += (_, v) =>
        {
            SetDelay(v);
            DelayChanged?.Invoke(this, _delayMs);
        };
        MiniSlider.Value = 60;

        // Mute icon: blank at rest, background, lavender and glow only on hover (like the gear).
        var muteHoverBg = new SolidColorBrush(OffTile);
        var muteIdleBg = new SolidColorBrush(Color.FromArgb(0, OffTile.R, OffTile.G, OffTile.B));
        MuteBtn.Background = muteIdleBg;
        MuteBtn.BackgroundTransition = new BrushTransition { Duration = TimeSpan.FromMilliseconds(140) };
        MuteBtn.PointerEntered += (_, _) =>
        {
            if (_muteShadow != null) Glow.FadeTo(_muteShadow, MuteGlowOpacity, 160);
            MuteBtn.Background = muteHoverBg;
            MuteIcon.Foreground = new SolidColorBrush(_accent);
        };
        MuteBtn.PointerExited += (_, _) =>
        {
            if (_muteShadow != null) Glow.FadeTo(_muteShadow, 0f, 240);
            MuteBtn.Background = muteIdleBg;
            MuteIcon.Foreground = new SolidColorBrush(OffIcon);
        };
        // Without this Windows takes a quick second click for a double click and does not raise "Tapped":
        // every second click was lost. We do not need double clicks anywhere.
        Taps.NoDoubleTap(Root);
        MuteBtn.Tapped += (_, e) =>
        {
            e.Handled = true;
            _muted = !_muted;
            ApplyMuteVisual(_muted);
            MuteChanged?.Invoke(this, _muted);
        };

        // The icon tile switches the device on/off (the source always stays on).
        Tile.Tapped += (_, e) =>
        {
            e.Handled = true;
            if (_isSource) return;
            SetOn(!_on, true);
            PowerChanged?.Invoke(this, _on);
        };
        SetOn(_isSource, false);

        // The source (default device) cannot be expanded: no delay is allowed there.
        Head.Tapped += (_, e) =>
        {
            if (_isSource || InControl(e.OriginalSource as DependencyObject)) return;
            SetOpen(!_open);
        };

        InitBadge();

        Loaded += (_, _) => InitGlow();
    }

    // ---- Sound source of the device: all sound or only chosen apps (as a copy) ----
    private static readonly Color Chip = OffTile;
    private static readonly Color Ink = Color.FromArgb(255, 0xF4, 0xEF, 0xFA);
    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    // Process Loopback only exists from Windows 10 build 20348 (Windows 11).
    private static readonly bool AppCaptureSupported = Environment.OSVersion.Version.Build >= 20348;

    private readonly List<string> _apps = new();
    private Flyout? _flyout;
    private StackPanel? _flyItems;
    private ScrollViewer? _flyScroll;
    private Border? _flyFoot;
    private const int MaxVisibleApps = 3;
    private TextBlock? _flyEmpty, _flyNote;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _appTimer;
    private string _appSig = "";

    /// <summary>null = all of the source's sound (nothing chosen), otherwise the names of the chosen apps.</summary>
    public string[]? Apps => _apps.Count > 0 ? _apps.ToArray() : null;

    public event Action<DeviceRow, string[]?>? AppsChanged;

    // The badge sits at the edge of the shape at the bottom right (45°) and follows the shape when switching on/off.
    private static readonly int BadgeIdx = Enumerable.Range(0, N).MinBy(i => Math.Abs(Theta[i] - Math.PI / 4));

    private readonly TranslateTransform _badgeMove = new();

    private void InitBadge()
    {
        AppBadge.RenderTransform = _badgeMove;
        AppBadge.BackgroundTransition = new BrushTransition { Duration = TimeSpan.FromMilliseconds(160) };
        AppBadge.PointerEntered += (_, _) => { if (_apps.Count == 0) AppBadge.Background = new SolidColorBrush(Chip); };
        AppBadge.PointerExited += (_, _) => UpdateBadge();
        AppBadge.IsDoubleTapEnabled = false;
        AppBadge.Tapped += (_, e) =>
        {
            e.Handled = true;
            if (_isSource || !_on) return;
            OpenAppPicker();
        };
        UpdateBadge();
    }

    private void PlaceBadge(double[] radii)
    {
        // Offset 8 px outwards so that the badge does not cover the device icon in the middle.
        var r = Math.Max(8, radii[BadgeIdx]) + 8;
        // Shifted by a transform instead of a margin so that the badge is not cut off at the 56 px tile.
        _badgeMove.X = 28 + r * Math.Cos(Theta[BadgeIdx]) - 12;
        _badgeMove.Y = 28 + r * Math.Sin(Theta[BadgeIdx]) - 12;
    }

    private void UpdateBadge()
    {
        var set = _apps.Count > 0;
        // Without a selection a down arrow (opens the picker), with a selection the number of apps.
        BadgeText.Text = set ? _apps.Count.ToString() : "\uE70D";
        BadgeText.FontFamily = set ? FontFamily : IconFont;
        BadgeText.FontSize = set ? 12 : 10;
        BadgeText.Foreground = new SolidColorBrush(set ? Dark : _accent);
        AppBadge.Background = new SolidColorBrush(set ? _accent : Dark);
        AppBadge.BorderBrush = new SolidColorBrush(_accent);

        // The badge only exists on an enabled additional device: it fades out when switching off.
        var show = _on && !_isSource;
        if (show == _badgeShown) return;
        _badgeShown = show;
        if (show)
        {
            AppBadge.Visibility = Visibility.Visible;
            Fade(AppBadge, 0, 1, 220);
        }
        else
        {
            Fade(AppBadge, 1, 0, 140, () => { if (!_badgeShown) AppBadge.Visibility = Visibility.Collapsed; });
        }
    }

    private bool _badgeShown;

    private void EnsureFlyout()
    {
        if (_flyout != null) return;
        _flyItems = new StackPanel { Spacing = 2 };
        _flyEmpty = new TextBlock
        {
            FontSize = 12, Foreground = new SolidColorBrush(OffIcon), TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 18, 16, 18), Visibility = Visibility.Collapsed,
        };
        _flyNote = new TextBlock
        {
            FontSize = 12, Foreground = new SolidColorBrush(OffIcon), TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 4, 12, 6), Visibility = Visibility.Collapsed,
        };
        var foot = _flyFoot = new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x1F, 255, 255, 255)),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Margin = new Thickness(6, 4, 6, 2),
            Padding = new Thickness(8, 10, 8, 6),
            Child = new TextBlock
            {
                Text = "Nothing ticked = all sound. Apps keep playing on your default device too.",
                FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(OffIcon),
            },
        };
        // Fixed width (presenter 300 minus border and padding), otherwise long app names and the check mark get cut off.
        var stack = new StackPanel { Width = 286 };
        // The list scrolls if there is not enough room in the window under the badge (see OpenAppPicker).
        _flyScroll = new ScrollViewer
        {
            Content = _flyItems,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Disabled,
        };
        stack.Children.Add(_flyScroll);
        stack.Children.Add(_flyEmpty);
        stack.Children.Add(_flyNote);
        stack.Children.Add(foot);

        var style = new Style(typeof(FlyoutPresenter));
        style.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromArgb(255, 0x13, 0x0F, 0x1B))));
        style.Setters.Add(new Setter(Control.BorderBrushProperty, new SolidColorBrush(Color.FromArgb(0x1F, 255, 255, 255))));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        style.Setters.Add(new Setter(Control.CornerRadiusProperty, new CornerRadius(20)));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(6)));
        style.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, 300.0));
        style.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, 300.0));

        _flyout = new Flyout
        {
            Content = stack,
            FlyoutPresenterStyle = style,
            // Opens under the badge, left-aligned, and stays inside the window.
            Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft,
        };
        _flyout.Opened += (_, _) =>
        {
            if (_appTimer == null)
            {
                _appTimer = DispatcherQueue.CreateTimer();
                _appTimer.Interval = TimeSpan.FromMilliseconds(2000);
                _appTimer.Tick += (_, _) => RebuildApps(false);
            }
            _appTimer.Start();
        };
        _flyout.Closed += (_, _) => _appTimer?.Stop();
    }

    private void OpenAppPicker()
    {
        EnsureFlyout();
        RebuildApps(true);

        // Room under the badge down to the bottom edge of the window: the list height is limited so that the flyout
        // does not flip upwards and does not stick out over the edge (border/padding about 14, hint line about 66).
        // At most 3 apps are visible, from the fourth on the list scrolls. If the room under the badge is not enough
        // for the list and the hint line, the hint line is dropped so that all 3 apps stay visible.
        if (AppBadge.XamlRoot is { } root && _flyScroll != null && _flyFoot != null)
        {
            const double ItemH = 44, Gap = 2, Chrome = 14, FootH = 66;
            var below = AppBadge.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0)).Y + 24;
            var room = root.Size.Height - below - 20;
            var n = Math.Clamp(_flyItems?.Children.Count ?? 1, 1, MaxVisibleApps);
            var listH = n * ItemH + (n - 1) * Gap;
            var footFits = room >= Chrome + listH + FootH;
            _flyFoot.Visibility = footFits ? Visibility.Visible : Visibility.Collapsed;
            var cap = MaxVisibleApps * ItemH + (MaxVisibleApps - 1) * Gap;
            _flyScroll.MaxHeight = Math.Max(2 * ItemH, Math.Min(cap, room - Chrome - (footFits ? FootH : 0)));
        }
        _flyout!.ShowAt(AppBadge);
    }

    private void RebuildApps(bool force)
    {
        if (_flyItems == null || _flyEmpty == null || _flyNote == null) return;
        if (!AppCaptureSupported)
        {
            _flyItems.Children.Clear();
            _flyEmpty.Visibility = Visibility.Collapsed;
            _flyNote.Text = "Per-app sound needs Windows 11.";
            _flyNote.Visibility = Visibility.Visible;
            return;
        }

        var running = AppSessions.List();
        var keys = running.Select(a => a.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var items = new List<AppEntry>(running);
        // Chosen apps that are not running right now stay visible (dimmed) so that they can be unchosen again.
        foreach (var k in _apps)
            if (!keys.Contains(k)) items.Add(new AppEntry(k, k, false, false, null));
        items = items.OrderByDescending(a => a.Playing).ThenByDescending(a => a.Running)
                     .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        var sig = string.Join("|", items.Select(a => $"{a.Key}:{a.Playing}:{a.Running}"));
        if (!force && sig == _appSig) return;
        _appSig = sig;

        _flyItems.Children.Clear();
        foreach (var a in items) _flyItems.Children.Add(BuildAppItem(a));
        _flyEmpty.Text = "No app is playing sound right now.\nStart something and it shows up here.";
        _flyEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Shows a message under the app list (for example if the sound of an app could not be captured).</summary>
    public void ShowAppNote(string? text)
    {
        EnsureFlyout();
        _flyNote!.Text = text ?? "";
        _flyNote.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private bool IsPicked(string key) => _apps.Contains(key, StringComparer.OrdinalIgnoreCase);

    private Border BuildAppItem(AppEntry a)
    {
        var clear = Color.FromArgb(0, Chip.R, Chip.G, Chip.B);
        var icon = new TextBlock
        {
            Text = a.Playing ? "\uE767" : "\uE74F",
            FontFamily = IconFont,
            FontSize = 13,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        // Icon background: chosen = fixed shape "Flower 5", otherwise a rounded square (like the switched-off devices).
        // When chosen, the shape changes with the same springy animation as on the devices.
        const double Disc = 26, Scale = Disc / 56.0;
        var flower = ShapeCatalog.Radii(ShapeCatalog.Flower5);
        var poly = new Microsoft.UI.Xaml.Shapes.Polygon { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var polyBrush = new SolidColorBrush(Chip);
        poly.Fill = polyBrush;
        var disc = new Grid { Width = Disc, Height = Disc, VerticalAlignment = VerticalAlignment.Center };
        disc.Children.Add(poly);
        disc.Children.Add(icon);

        double p = IsPicked(a.Key) ? 1 : 0, from = p, to = p;
        DateTime t0 = DateTime.UtcNow;
        bool animating = false;

        void Draw(double v)
        {
            var pts = new PointCollection();
            for (int i = 0; i < N; i++)
            {
                var r = Math.Max(3, ROff[i] + (flower[i] - ROff[i]) * v) * Scale;
                pts.Add(new Windows.Foundation.Point(Disc / 2 + r * Math.Cos(Theta[i]), Disc / 2 + r * Math.Sin(Theta[i])));
            }
            poly.Points = pts;
            polyBrush.Color = Mix(Chip, _accent, v);
            icon.Foreground = new SolidColorBrush(Mix(OffIcon, Dark, v));
        }

        void Frame(object? s, object e)
        {
            var t = Math.Clamp((DateTime.UtcNow - t0).TotalMilliseconds / 380.0, 0, 1);
            p = from + (to - from) * EaseOutBack(t);
            Draw(p);
            if (t >= 1)
            {
                p = to;
                Draw(p);
                CompositionTarget.Rendering -= Frame;
                animating = false;
            }
        }

        void Morph(bool on)
        {
            from = p;
            to = on ? 1 : 0;
            t0 = DateTime.UtcNow;
            if (!animating)
            {
                animating = true;
                CompositionTarget.Rendering += Frame;
            }
        }
        Draw(p);

        var name = new TextBlock
        {
            Text = a.Name,
            FontSize = 14,
            Foreground = new SolidColorBrush(Ink),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(name, 1);
        grid.Children.Add(disc);
        grid.Children.Add(name);

        var item = new Border
        {
            Height = 44,
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(12, 0, 12, 0),
            Child = grid,
            Background = new SolidColorBrush(clear),
            BackgroundTransition = new BrushTransition { Duration = TimeSpan.FromMilliseconds(140) },
            Opacity = a.Running ? 1 : 0.55,
        };

        item.PointerEntered += (_, _) => item.Background = new SolidColorBrush(Chip);
        item.PointerExited += (_, _) => item.Background = new SolidColorBrush(clear);
        Taps.NoDoubleTap(item);
        item.Tapped += (_, e) =>
        {
            e.Handled = true;
            var at = _apps.FindIndex(k => k.Equals(a.Key, StringComparison.OrdinalIgnoreCase));
            if (at >= 0) _apps.RemoveAt(at); else _apps.Add(a.Key);
            Morph(at < 0);
            UpdateBadge();
            AppsChanged?.Invoke(this, Apps);
        };
        // If the list is rebuilt while an entry is still animating, detach the handler cleanly.
        item.Unloaded += (_, _) => { if (animating) { CompositionTarget.Rendering -= Frame; animating = false; } };
        return item;
    }

    // ---- Glow ----
    private DropShadow? _tileShadow, _muteShadow;
    private SpriteVisual? _tileVisual, _muteVisual;

    private void InitGlow()
    {
        if (_tileShadow != null) return;
        (_tileShadow, _tileVisual) = Glow.Create(TileGlow, _accent, 22, 0f, new Vector2(56, 56));
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (_on && !_animating) ShowTileGlow();
            // Mute glow: off at rest, only visible on hover.
            var size = new Vector2((float)MuteIcon.ActualWidth, (float)MuteIcon.ActualHeight);
            (_muteShadow, _muteVisual) = Glow.Create(MuteGlow, _accent, 8, 0f, size, Glow.Mask(MuteIcon));
            _muteVisual.Offset = new Vector3((22 - size.X) / 2, (22 - size.Y) / 2, 0);
        });
    }

    private void ShowTileGlow()
    {
        if (_tileShadow == null || _tileVisual == null) return;
        _tileShadow.Mask = Glow.Mask(Shape);
        _tileVisual.Size = new Vector2((float)Shape.ActualWidth, (float)Shape.ActualHeight);
        Glow.FadeTo(_tileShadow, 0.85f, 300);
    }

    // ---- Expanding with a springy animation ----
    private bool _open, _panelAnimating;
    private double _panelH, _ph0, _ph1;
    private DateTime _pt0;

    private void SetOpen(bool open)
    {
        Panel.Measure(new Windows.Foundation.Size(Math.Max(Head.ActualWidth, 100), double.PositiveInfinity));
        _panelH = Panel.DesiredSize.Height;
        _open = open;
        _ph0 = PanelHost.Height;
        _ph1 = open ? _panelH : 0;
        _pt0 = DateTime.UtcNow;
        if (open) PanelHost.Visibility = Visibility.Visible;
        Head.Background = new SolidColorBrush(open ? Color.FromArgb(255, 0x17, 0x12, 0x1F) : Colors.Transparent);
        if (!_panelAnimating)
        {
            _panelAnimating = true;
            CompositionTarget.Rendering += OnPanelFrame;
        }
    }

    private void OnPanelFrame(object? sender, object e)
    {
        var dur = _open ? 430.0 : 200.0;
        var t = Math.Clamp((DateTime.UtcNow - _pt0).TotalMilliseconds / dur, 0, 1);
        var k = _open ? EaseOutBack(t, 1.9) : 1 - Math.Pow(1 - t, 3);
        var h = Math.Max(0, _ph0 + (_ph1 - _ph0) * k);
        PanelHost.Height = h;
        PanelHost.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, PanelHost.ActualWidth, h) };
        Panel.Opacity = _panelH > 0 ? Math.Clamp(h / _panelH, 0, 1) : 0;
        if (t >= 1)
        {
            if (!_open) PanelHost.Visibility = Visibility.Collapsed;
            CompositionTarget.Rendering -= OnPanelFrame;
            _panelAnimating = false;
        }
    }

    // ---- Skeleton loading state (placeholder instead of text, with shimmer) ----
    private readonly TranslateTransform _shimmer = new();
    private bool _skelAnimating, _loadingOn;
    private DateTime _skelT0;

    private static void Fade(UIElement el, double from, double to, double ms, Action? done = null)
    {
        var anim = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = TimeSpan.FromMilliseconds(ms),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        Storyboard.SetTarget(anim, el);
        Storyboard.SetTargetProperty(anim, "Opacity");
        var sb = new Storyboard();
        sb.Children.Add(anim);
        if (done != null) sb.Completed += (_, _) => done();
        sb.Begin();
    }

    public void SetLoading(bool on)
    {
        _loadingOn = on;
        if (on)
        {
            if (SkelName.Background == null)
            {
                var brush = new LinearGradientBrush
                {
                    StartPoint = new Windows.Foundation.Point(0, 0),
                    EndPoint = new Windows.Foundation.Point(1, 0),
                    RelativeTransform = _shimmer,
                };
                brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 0x2A, 0x22, 0x36), Offset = 0 });
                brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 0x44, 0x39, 0x58), Offset = 0.5 });
                brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 0x2A, 0x22, 0x36), Offset = 1 });
                SkelName.Background = brush;
                SkelSub.Background = brush;
            }
            SkelStack.Visibility = Visibility.Visible;
            Fade(SkelStack, 0, 1, 140);
            Fade(TextStack, 1, 0, 110, () => { if (_loadingOn) TextStack.Visibility = Visibility.Collapsed; });
            _skelT0 = DateTime.UtcNow;
            if (!_skelAnimating)
            {
                _skelAnimating = true;
                CompositionTarget.Rendering += OnShimmer;
            }
        }
        else
        {
            // Fade the text back in softly and quickly, the placeholder fades out at the same time.
            TextStack.Visibility = Visibility.Visible;
            Fade(TextStack, 0, 1, 240);
            Fade(SkelStack, 1, 0, 160, () =>
            {
                if (_loadingOn) return;
                SkelStack.Visibility = Visibility.Collapsed;
                if (_skelAnimating)
                {
                    CompositionTarget.Rendering -= OnShimmer;
                    _skelAnimating = false;
                }
            });
        }
    }

    private void OnShimmer(object? sender, object e)
    {
        var t = ((DateTime.UtcNow - _skelT0).TotalMilliseconds % 1100) / 1100;
        _shimmer.X = -1 + 2 * t;
    }

    // ---- Update on re-reading (state is kept) ----
    public void SetFirst(bool first) => Root.BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0);

    /// <summary>Returns true if the role (source / not source) has changed.</summary>
    public bool UpdateSource(bool isSource)
    {
        if (isSource == _isSource) return false;
        _isSource = isSource;
        _prefix = isSource ? "Default device · Source" : "Output device";
        if (isSource && _open) SetOpen(false);
        SetDelay(DelaySlider.Value);
        if (isSource && !_on) SetOn(true, true);
        // A device that is no longer the source starts switched off (like all the others).
        else if (!isSource && _on) SetOn(false, true);
        else ApplyInteractivity();
        return true;
    }

    // ---- On/off with shape and color animation ----
    private double _p, _fromP, _toP;
    private DateTime _t0;
    private bool _animating;

    private void ApplyInteractivity()
    {
        MiniSlider.IsEnabled = _on;
        MiniSlider.Opacity = _on ? 1 : 0.4;
        ValueText.Opacity = _on ? 1 : 0.4;
        NameText.Opacity = _on ? 1 : 0.7;
        // Mute like the sliders: only usable while the device is on.
        MuteBtn.IsHitTestVisible = _on;
        MuteBtn.Opacity = _on ? 1 : 0.4;
        // Delay: only movable while the device is on and never for the source.
        var delayOk = _on && !_isSource;
        DelaySlider.IsEnabled = delayOk;
        DelaySlider.Opacity = delayOk ? 1 : 0.4;
        // App badge: only usable on an enabled additional device, otherwise dimmed like the sliders.
        AppBadge.IsHitTestVisible = _on && !_isSource;
        UpdateBadge();
    }

    private void SetOn(bool on, bool animate)
    {
        _on = on;
        _fromP = _p;
        _toP = on ? 1 : 0;
        _t0 = DateTime.UtcNow;
        ApplyInteractivity();

        if (_tileShadow != null && !on) Glow.FadeTo(_tileShadow, 0f, 160);

        if (!animate)
        {
            _p = _toP;
            Apply(_p, 0);
            return;
        }
        if (!_animating)
        {
            _animating = true;
            CompositionTarget.Rendering += OnFrame;
        }
    }

    private void OnFrame(object? sender, object e)
    {
        var t = Math.Clamp((DateTime.UtcNow - _t0).TotalMilliseconds / AnimMs, 0, 1);
        var p = _fromP + (_toP - _fromP) * EaseOutBack(t);
        Apply(p, Math.Sin(Math.PI * t));
        if (t >= 1)
        {
            _p = _toP;
            Apply(_p, 0);
            CompositionTarget.Rendering -= OnFrame;
            _animating = false;
            if (_on) DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, ShowTileGlow);
        }
        else _p = p;
    }

    private static double EaseOutBack(double t, double c1 = 2.2)
    {
        var c3 = c1 + 1;
        var u = t - 1;
        return 1 + c3 * u * u * u + c1 * u * u;
    }

    private static byte L(byte a, byte b, double t) => (byte)Math.Clamp(a + (b - a) * t, 0, 255);

    private static Color Mix(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb(255, L(a.R, b.R, t), L(a.G, b.G, t), L(a.B, b.B, t));
    }

    private void Apply(double p, double pulse)
    {
        var pts = new PointCollection();
        for (int i = 0; i < N; i++)
        {
            var r = Math.Max(8, ROff[i] + (_rOn[i] - ROff[i]) * p);
            pts.Add(new Windows.Foundation.Point(28 + r * Math.Cos(Theta[i]), 28 + r * Math.Sin(Theta[i])));
        }
        Shape.Points = pts;
        PlaceBadge(Enumerable.Range(0, N).Select(i => Math.Max(8, ROff[i] + (_rOn[i] - ROff[i]) * p)).ToArray());
        _tileBrush.Color = Mix(OffTile, _accent, p);
        _iconBrush.Color = Mix(OffIcon, Dark, p);
        var s = 1 + 0.12 * pulse;
        TileScale.ScaleX = TileScale.ScaleY = s;
    }

    private void SetDelay(double v)
    {
        _delayMs = (int)Math.Round(v);
        DelayText.Text = _delayMs.ToString();
        // The default device (source) shows no delay in the description.
        SubText.Text = _isSource ? _prefix : $"{_prefix} · {_delayMs} ms";
    }

    private bool InControl(DependencyObject? d)
    {
        while (d != null)
        {
            if (d is GlowSlider || ReferenceEquals(d, MuteBtn)) return true;
            d = VisualTreeHelper.GetParent(d);
        }
        return false;
    }
}

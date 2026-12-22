using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Graphics;
using Windows.UI;

namespace RoutEx;

public sealed partial class MainWindow : Window
{
    // One uniform accent color (lavender); the devices differ by their shape.
    private static readonly Color Accent = Color.FromArgb(255, 0xB9, 0xA7, 0xFF);

    private readonly DeviceService _service = new();
    private readonly AudioEngine _engine = new();
    private readonly Dictionary<string, DeviceRow> _rows = new();
    private readonly DispatcherQueueTimer _debounce;
    private readonly TrayIcon _tray = new();
    private bool _exiting;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    // ---- Tray and autostart ----
    private void ApplyGeneral(GeneralSettings s, bool changed)
    {
        // The tray icon is needed as soon as RoutEx should run in the background or start hidden.
        _tray.SetVisible(s.RunInTray || s.StartMinimized);
        // At startup only refresh the path (in case the app was moved), otherwise set it on every change.
        if (changed || s.StartWithWindows) Autostart.Set(s.StartWithWindows);
    }

    private void ShowFromTray()
    {
        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter p && p.State == OverlappedPresenterState.Minimized) p.Restore();
        Activate();
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
    }

    /// <summary>Hides the window right after startup if "Start minimized" is on.</summary>
    public void HideIfStartMinimized()
    {
        if (Settings.Current.StartMinimized) AppWindow.Hide();
    }

    public MainWindow()
    {
        InitializeComponent();
        Title = "RoutEx";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarGrid);
        RestoreWindow();
        InitScaling();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "app.ico"));
        // With "Keep running in tray" closing only hides the window: RoutEx keeps running in the background.
        AppWindow.Closing += (_, args) =>
        {
            SaveWindow();
            SaveSettingsNow();
            if (!_exiting && Settings.Current.RunInTray)
            {
                args.Cancel = true;
                AppWindow.Hide();
            }
        };

        var tb = AppWindow.TitleBar;
        tb.ButtonBackgroundColor = Colors.Transparent;
        tb.ButtonInactiveBackgroundColor = Colors.Transparent;
        tb.ButtonForegroundColor = Color.FromArgb(255, 0xA7, 0x9F, 0xB8);
        tb.ButtonHoverBackgroundColor = Color.FromArgb(0x1F, 255, 255, 255);
        tb.ButtonHoverForegroundColor = Color.FromArgb(255, 0xF4, 0xEF, 0xFA);

        _debounce = DispatcherQueue.CreateTimer();
        _debounce.Interval = TimeSpan.FromMilliseconds(400);
        _debounce.IsRepeating = false;
        _debounce.Tick += (_, _) => Refresh();

        _service.Changed += () => DispatcherQueue.TryEnqueue(() => { _debounce.Stop(); _debounce.Start(); });
        // If a device fails or cannot be started, its tile jumps back to "off".
        _engine.Failed += (id, _) => DispatcherQueue.TryEnqueue(() =>
        {
            if (!_rows.TryGetValue(id, out var r)) return;
            r.SetPower(false);
            _engine.SetPower(id, false, r.Volume01, r.IsMuted, r.DelayMs);
            ScheduleSave(r);
        });
        _engine.AppCaptureFailed += (id, msg) => DispatcherQueue.TryEnqueue(() =>
        {
            if (_rows.TryGetValue(id, out var r)) r.ShowAppNote("Could not capture an app's sound: " + msg);
        });
        Closed += (_, _) =>
        {
            _tray.Dispose();
            _service.Dispose();
            _engine.Dispose();
            // Everything is saved and released here. Ending the process now avoids a crash inside
            // Microsoft.UI.Xaml during its own teardown, which kept the busy cursor up for seconds.
            Environment.Exit(0);
        };

        InitSourceSlider();

        // Grid background: follows the mouse pointer across the whole window, lights up only next to the cards and rests while the window is hidden.
        Bg.Occluders.Add(SourceCard);
        Bg.Occluders.Add(DevicesCard);
        Bg.Occluders.Add(Settings.GeneralCard);
        Bg.Occluders.Add(Settings.AboutCard);
        Bg.IsHostVisible = () => AppWindow.IsVisible && !(AppWindow.Presenter is OverlappedPresenter op && op.State == OverlappedPresenterState.Minimized);
        Root.AddHandler(UIElement.PointerMovedEvent,
            new Microsoft.UI.Xaml.Input.PointerEventHandler((_, e) => Bg.SetPointer(e.GetCurrentPoint(Bg).Position)), true);
        Root.AddHandler(UIElement.PointerExitedEvent,
            new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => Bg.SetPointer(null)), true);

        // Settings: the gear opens the page, the buffer is applied immediately.
        _engine.OutputLatencyMs = Settings.Current.BufferMs;
        Settings.BufferChanged += ms => _engine.SetLatency(ms);
        Settings.CloseRequested += CloseSettings;
        Taps.NoDoubleTap(SettingsBtn); // otherwise a quick second click gets lost
        SettingsBtn.Tapped += (_, _) => OpenSettings();

        // The tray icon and autostart follow the settings.
        _tray.OpenRequested += ShowFromTray;
        _tray.ExitRequested += () => { _exiting = true; Close(); };
        Settings.Changed += s => ApplyGeneral(s, true);
        ApplyGeneral(Settings.Current, false);

        Refresh();
        InitUpdateCheck();
        Root.Loaded += (_, _) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => { InitRefreshGlow(); InitSettingsGlow(); UpdateSourceGlow(); });
    }

    // ---- Update check (at most once per day, also while waiting in the tray) ----
    private DispatcherQueueTimer? _updateTimer;

    private void InitUpdateCheck()
    {
        Settings.UpdateChecked += ShowUpdateDot;
        Settings.Changed += _ => CheckForUpdates();
        _updateTimer = DispatcherQueue.CreateTimer();
        _updateTimer.Interval = TimeSpan.FromHours(1);
        _updateTimer.Tick += (_, _) => CheckForUpdates();
        _updateTimer.Start();
        // Same soft glow as on the buttons; created once the dot has its size.
        UpdateDotShape.SizeChanged += (_, _) => Glow.Create(UpdateDotGlow, Accent, 9, 0.9f,
            new System.Numerics.Vector2(10, 10), Glow.Mask(UpdateDotShape));
        ShowUpdateDot();
        CheckForUpdates();
    }

    private async void CheckForUpdates()
    {
        if (!Settings.Current.AutoUpdate || !UpdateChecker.IsDue) return;
        if (!await UpdateChecker.CheckAsync()) return;
        Settings.ShowUpdateState();
        ShowUpdateDot();
    }

    private void ShowUpdateDot() =>
        UpdateDot.Visibility = UpdateChecker.Available != null ? Visibility.Visible : Visibility.Collapsed;

    // ---- Open and close the settings ----
    // The settings are transparent so that the grid background is visible there, too.
    // That is why the main view fades out while they are open.
    private void OpenSettings()
    {
        FadeMain(0, 160, () => MainScroll.Visibility = Visibility.Collapsed);
        Settings.Open();
    }

    private void CloseSettings()
    {
        MainScroll.Visibility = Visibility.Visible;
        FadeMain(1, 220, null);
        Settings.Close();
    }

    private void FadeMain(double to, double ms, Action? done)
    {
        var a = new DoubleAnimation
        {
            To = to,
            Duration = TimeSpan.FromMilliseconds(ms),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        Storyboard.SetTarget(a, MainScroll);
        Storyboard.SetTargetProperty(a, "Opacity");
        var sb = new Storyboard();
        sb.Children.Add(a);
        if (done != null) sb.Completed += (_, _) => done();
        sb.Begin();
    }

    // ---- Remember window size and position, scaled to the screen ----
    private double _factor = 1;
    private DispatcherQueueTimer? _scaleTimer;

    private IntPtr Handle => WinRT.Interop.WindowNative.GetWindowHandle(this);

    private void RestoreWindow()
    {
        var s = WindowStore.Load();
        if (s != null && s.W >= 400 && s.H >= 300)
        {
            // Only apply if the window is still on a screen (e.g. monitor unplugged).
            if (DisplayArea.GetFromRect(new RectInt32(s.X, s.Y, s.W, s.H), DisplayAreaFallback.None) is { } area)
            {
                AppWindow.Move(new PointInt32(s.X, s.Y));
                (_factor, UiScale.Zoom) = UiScale.For(AppWindow, Handle);
                // The saved size belongs to the factor it was saved with.
                var ratio = _factor / (s.K > 0 ? s.K : 1);
                int w = (int)Math.Round(s.W * ratio), h = (int)Math.Round(s.H * ratio);
                var work = area.WorkArea;
                // A window that has grown must not stick out over the edge.
                int x = ratio > 1 ? Math.Max(work.X, Math.Min(s.X, work.X + work.Width - w)) : s.X;
                int y = ratio > 1 ? Math.Max(work.Y, Math.Min(s.Y, work.Y + work.Height - h)) : s.Y;
                AppWindow.MoveAndResize(new RectInt32(x, y, w, h));
                return;
            }
        }
        (_factor, UiScale.Zoom) = UiScale.For(AppWindow, Handle);
        AppWindow.Resize(new SizeInt32((int)Math.Round(UiScale.BaseWidth * _factor),
                                       (int)Math.Round(UiScale.BaseHeight * _factor)));
    }

    // Follows the window to another screen (debounced, so nothing jumps while dragging).
    private void InitScaling()
    {
        _scaleTimer = DispatcherQueue.CreateTimer();
        _scaleTimer.Interval = TimeSpan.FromMilliseconds(400);
        _scaleTimer.IsRepeating = false;
        _scaleTimer.Tick += (_, _) => Rescale();
        void Restart() { _scaleTimer.Stop(); _scaleTimer.Start(); }

        AppWindow.Changed += (_, e) => { if (e.DidPositionChange) Restart(); };
        Host.SizeChanged += (_, _) => FitContent();
        Host.Loaded += (_, _) => { FitContent(); Host.XamlRoot.Changed += (_, _) => Restart(); };
    }

    private void Rescale()
    {
        var (factor, zoom) = UiScale.For(AppWindow, Handle);
        _factor = factor;
        var ratio = zoom / UiScale.Zoom;
        if (Math.Abs(ratio - 1) < 0.001) return;
        UiScale.Zoom = zoom;
        FitContent();
        // Windows already resizes the window for its own scaling, so only the extra zoom is applied here.
        if (AppWindow.Presenter is OverlappedPresenter p && p.State != OverlappedPresenterState.Restored) return;
        var size = AppWindow.Size;
        AppWindow.Resize(new SizeInt32((int)Math.Round(size.Width * ratio), (int)Math.Round(size.Height * ratio)));
    }

    private void FitContent()
    {
        if (Host.ActualWidth <= 0 || Host.ActualHeight <= 0) return;
        Root.Width = Host.ActualWidth / UiScale.Zoom;
        Root.Height = Host.ActualHeight / UiScale.Zoom;
    }

    private void SaveWindow()
    {
        // Nothing is saved while maximized or minimized, so the normal size is kept.
        if (AppWindow.Presenter is OverlappedPresenter p && p.State != OverlappedPresenterState.Restored) return;
        var pos = AppWindow.Position;
        var size = AppWindow.Size;
        WindowStore.Save(new WindowState(pos.X, pos.Y, size.Width, size.Height, _factor));
    }

    // ---- Glow on the refresh icon ----
    private Microsoft.UI.Composition.DropShadow? _refreshShadow;

    // ---- Glow on the settings icon (stronger on hover) ----
    private void InitSettingsGlow()
    {
        var size = new System.Numerics.Vector2((float)SettingsIcon.ActualWidth, (float)SettingsIcon.ActualHeight);
        // Resting state: dimmed icon without glow. Only on hover: glow, lavender and background.
        var (shadow, visual) = Glow.Create(SettingsGlow, Accent, 8, 0f, size, Glow.Mask(SettingsIcon));
        visual.Offset = new System.Numerics.Vector3((22 - size.X) / 2, (22 - size.Y) / 2, 0);
        // Background and icon color cross-fade softly (without the Windows default states that flash white briefly).
        var hoverBg = new Microsoft.UI.Xaml.Media.SolidColorBrush(Color.FromArgb(255, 0x26, 0x20, 0x33));
        var idleBg = new Microsoft.UI.Xaml.Media.SolidColorBrush(Color.FromArgb(0xB3, 0x13, 0x0F, 0x1B));
        var iconBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(Color.FromArgb(255, 0xA7, 0x9F, 0xB8));
        SettingsBtn.Background = idleBg;
        SettingsIcon.Foreground = iconBrush;
        SettingsBtn.BackgroundTransition = new Microsoft.UI.Xaml.BrushTransition { Duration = TimeSpan.FromMilliseconds(140) };

        SettingsBtn.PointerEntered += (_, _) =>
        {
            Glow.FadeTo(shadow, 0.9f, 160);
            SettingsBtn.Background = hoverBg;
            SettingsIcon.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Accent);
        };
        SettingsBtn.PointerExited += (_, _) =>
        {
            Glow.FadeTo(shadow, 0f, 240);
            SettingsBtn.Background = idleBg;
            SettingsIcon.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Color.FromArgb(255, 0xA7, 0x9F, 0xB8));
        };
    }

    private void InitRefreshGlow()
    {
        var size = new System.Numerics.Vector2((float)RefreshIcon.ActualWidth, (float)RefreshIcon.ActualHeight);
        var (shadow, visual) = Glow.Create(RefreshGlow, Accent, 10, 0.35f, size, Glow.Mask(RefreshIcon));
        visual.Offset = new System.Numerics.Vector3((22 - size.X) / 2, (22 - size.Y) / 2, 0);
        _refreshShadow = shadow;
    }

    private bool _loading;

    // Manual refresh: the icon spins, the device names briefly show a
    // skeleton placeholder with shimmer. Afterwards only differences are applied.
    private async void OnRefresh(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _loading = true;

        var spin = new Storyboard();
        var anim = new DoubleAnimation
        {
            From = 0,
            To = 360,
            Duration = TimeSpan.FromMilliseconds(750),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
        };
        Storyboard.SetTarget(anim, RefreshRot);
        Storyboard.SetTargetProperty(anim, "Angle");
        spin.Children.Add(anim);
        spin.Begin();
        if (_refreshShadow != null) Glow.FadeTo(_refreshShadow, 0.95f, 200);

        foreach (var row in _rows.Values) row.SetLoading(true);
        await Task.Delay(750);
        Refresh();
        foreach (var row in _rows.Values) row.SetLoading(false);
        if (_refreshShadow != null) Glow.FadeTo(_refreshShadow, 0.35f, 400);

        _loading = false;
    }

    // ---- Remember settings per device ----
    private readonly Dictionary<string, DeviceSettings> _saved = SettingsStore.Load();
    private DispatcherQueueTimer? _saveTimer;

    private void Snapshot(DeviceRow r)
    {
        _saved.TryGetValue(r.DeviceId, out var old);
        // The volume of the source belongs to Windows and is not remembered as a device setting.
        var vol = r.IsSource && old != null ? old.Volume : r.Volume01;
        _saved[r.DeviceId] = new DeviceSettings(r.IsOn && !r.IsSource, vol, r.DelayMs, r.IsMuted,
            r.OnlyApps, r.ExceptMode, r.ExcludedApps);
    }

    private void ScheduleSave(DeviceRow r)
    {
        Snapshot(r);
        if (_saveTimer == null)
        {
            _saveTimer = DispatcherQueue.CreateTimer();
            _saveTimer.Interval = TimeSpan.FromMilliseconds(600);
            _saveTimer.IsRepeating = false;
            _saveTimer.Tick += (_, _) => SettingsStore.Save(_saved);
        }
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    // On closing, save everything at once. Unplugged devices keep their last remembered state.
    private void SaveSettingsNow()
    {
        foreach (var r in _rows.Values) Snapshot(r);
        SettingsStore.Save(_saved);
    }

    // ---- Source: the fixed Windows default device, separate from the additional devices ----
    private string? _sourceId;
    private bool _sourceSilent;

    private void InitSourceSlider()
    {
        // The source slider controls the Windows volume of the default device.
        SourceSlider.ValueChanged += (_, v) =>
        {
            SourceValue.Text = ((int)Math.Round(v)).ToString();
            if (!_sourceSilent && _sourceId != null) _engine.SetVolume(_sourceId, v / 100.0);
        };
    }

    // The source also carries one of the 20 shapes (random per start, like the additional devices).
    private Microsoft.UI.Composition.DropShadow? _srcShadow;
    private Microsoft.UI.Composition.SpriteVisual? _srcVisual;
    private int _srcShape = -1;

    private void SetSourceShape(string deviceId)
    {
        var idx = ShapeCatalog.ShapeFor(deviceId);
        if (idx == _srcShape) return;
        _srcShape = idx;

        var radii = ShapeCatalog.Radii(idx);
        var pts = new Microsoft.UI.Xaml.Media.PointCollection();
        for (int i = 0; i < ShapeCatalog.N; i++)
            pts.Add(new Windows.Foundation.Point(28 + radii[i] * Math.Cos(ShapeCatalog.Theta[i]), 28 + radii[i] * Math.Sin(ShapeCatalog.Theta[i])));
        SourceShape.Points = pts;

        if (Root.IsLoaded) DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, UpdateSourceGlow);
    }

    private void UpdateSourceGlow()
    {
        if (_srcShape < 0) return;
        if (_srcShadow == null)
            (_srcShadow, _srcVisual) = Glow.Create(SourceGlow, Accent, 22, 0f, new System.Numerics.Vector2(56, 56));
        _srcShadow.Mask = Glow.Mask(SourceShape);
        _srcVisual!.Size = new System.Numerics.Vector2((float)SourceShape.ActualWidth, (float)SourceShape.ActualHeight);
        Glow.FadeTo(_srcShadow, 0.85f, 300);
    }

    private void UpdateSourceCard(DeviceSnapshot snap, DeviceInfo? defaultDev)
    {
        _sourceId = defaultDev?.Id;
        if (defaultDev != null) SetSourceShape(defaultDev.Id);
        if (defaultDev == null)
        {
            SourceName.Text = "No default device";
            SourceInfo.Text = "";
            SourceSlider.IsEnabled = false;
            SourceSlider.Opacity = 0.4;
            SourceValue.Opacity = 0.4;
            return;
        }

        SourceName.Text = defaultDev.Name;
        SourceGlyph.Glyph = defaultDev.Glyph;
        SourceInfo.Text = $"Default device · {snap.SourceInfo}";
        SourceSlider.IsEnabled = true;
        SourceSlider.Opacity = 1;
        SourceValue.Opacity = 1;

        // Show the current Windows volume without changing it.
        var v = _engine.GetEndpointVolume(defaultDev.Id);
        if (v != null)
        {
            _sourceSilent = true;
            SourceSlider.Value = Math.Round(v.Value * 100);
            _sourceSilent = false;
        }
    }

    private void Refresh()
    {
        var snap = _service.Read();

        // The Windows default device sits on top as the fixed source. Below it are only the additional devices,
        // they play a copy of the source's sound.
        var defaultDev = snap.Devices.FirstOrDefault(d => d.IsDefault);
        var sourceId = defaultDev?.Id;
        UpdateSourceCard(snap, defaultDev);

        var visible = snap.Devices
            .Where(d => d.Id != sourceId)
            .Select(d => d with { IsDefault = false })
            .ToList();

        // Only apply differences: existing rows keep their state
        // (volume, delay, on/off, expanded).
        var ids = visible.Select(d => d.Id).ToHashSet();
        foreach (var id in _rows.Keys.Where(k => !ids.Contains(k)).ToList())
        {
            DeviceList.Children.Remove(_rows[id]);
            _rows.Remove(id);
        }
        foreach (var d in visible)
        {
            if (!_rows.TryGetValue(d.Id, out var row))
            {
                row = new DeviceRow(d, Accent, false, ShapeCatalog.ShapeFor(d.Id));
                // Restore saved settings (also after unplugging/restart).
                if (_saved.TryGetValue(d.Id, out var s)) row.Restore(s.On, s.Volume, s.Delay, s.Muted, s.Apps, s.Except, s.Excluded);
                row.PowerChanged += (r, on) => { _engine.SetPower(r.DeviceId, on, r.Volume01, r.IsMuted, r.DelayMs); ScheduleSave(r); };
                row.DelayChanged += (r, ms) => { _engine.SetDelay(r.DeviceId, ms); ScheduleSave(r); };
                row.VolumeChanged += (r, v) => { _engine.SetVolume(r.DeviceId, v); ScheduleSave(r); };
                row.MuteChanged += (r, m) => { _engine.SetMuted(r.DeviceId, m); ScheduleSave(r); };
                row.AppsChanged += r => { _engine.SetApps(r.DeviceId, r.Apps, r.ExceptMode); ScheduleSave(r); };
                _rows[d.Id] = row;
                DeviceList.Children.Add(row);
            }
        }

        // Match the engine to the visible state (source, enabled devices, volume).
        _engine.Apply(
            sourceId,
            _rows.Values.Select(r => new OutputState(r.DeviceId, r.IsOn, r.Volume01, r.IsMuted, r.DelayMs, r.Apps, r.ExceptMode)));
        for (int i = 0; i < DeviceList.Children.Count; i++)
            ((DeviceRow)DeviceList.Children[i]).SetFirst(i == 0);
        EmptyText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}

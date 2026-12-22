using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI;

namespace RoutEx;

/// <summary>Settings with the tabs "General" and "About". Sits as a layer above the main window.</summary>
public sealed partial class SettingsPage : UserControl
{
    private static readonly Color Accent = Color.FromArgb(255, 0xB9, 0xA7, 0xFF);
    private static readonly Color Mute = Color.FromArgb(255, 0xA7, 0x9F, 0xB8);
    private static readonly Color Dark = Color.FromArgb(255, 0x1A, 0x14, 0x24);
    private static readonly Color Chip = Color.FromArgb(255, 0x26, 0x20, 0x33);
    private static readonly Color Ink = Color.FromArgb(255, 0xF4, 0xEF, 0xFA);
    private static readonly int[] BufferChoices = { 10, 20, 30 };

    private GeneralSettings _s;
    private bool _aboutTab;
    private readonly List<(Border Pill, TextBlock Label, TextBlock Check, int Ms)> _pills = new();
    private int _bufferSel = -1;

    // For the grid background logic: these cards cover the grid.
    public FrameworkElement GeneralCard => GeneralPanel;
    public FrameworkElement AboutCard => AboutPanel;

    public event Action? CloseRequested;
    public event Action<int>? BufferChanged;
    public event Action<GeneralSettings>? Changed;

    public GeneralSettings Current => _s;

    public SettingsPage()
    {
        InitializeComponent();
        _s = SettingsStore.LoadGeneral();

        StartToggle.IsOn = _s.StartWithWindows;
        TrayToggle.IsOn = _s.RunInTray;
        MinToggle.IsOn = _s.StartMinimized;
        StartToggle.Toggled += on => { _s = _s with { StartWithWindows = on }; Persist(); };
        TrayToggle.Toggled += on => { _s = _s with { RunInTray = on }; Persist(); };
        MinToggle.Toggled += on => { _s = _s with { StartMinimized = on }; Persist(); };

        UpdateToggle.IsOn = _s.AutoUpdate;
        UpdateToggle.Toggled += on => { _s = _s with { AutoUpdate = on }; Persist(); };
        InitUpdateButton();

        BuildBufferPills();
        VersionText.Text = $"Version {AppInfo.Version}";
        BuildLicenses();

        // Back button: hover like the gear (dark background, lavender icon).
        var hover = new SolidColorBrush(Chip);
        var idle = new SolidColorBrush(Color.FromArgb(0, Chip.R, Chip.G, Chip.B));
        BackBtn.Background = idle;
        BackBtn.BackgroundTransition = new BrushTransition { Duration = TimeSpan.FromMilliseconds(140) };
        BackBtn.PointerEntered += (_, _) => { BackBtn.Background = hover; BackIcon.Foreground = new SolidColorBrush(Accent); };
        BackBtn.PointerExited += (_, _) => { BackBtn.Background = idle; BackIcon.Foreground = new SolidColorBrush(Mute); };
        // Quick follow-up clicks must not be swallowed as a double click.
        Taps.NoDoubleTap(BackBtn);
        Taps.NoDoubleTap(TabGeneral);
        Taps.NoDoubleTap(TabAbout);
        BackBtn.Tapped += (_, _) => CloseRequested?.Invoke();

        // GitHub link in the About tab: same hover behaviour as the back button.
        var ghIdle = new SolidColorBrush(Color.FromArgb(0, Chip.R, Chip.G, Chip.B));
        GitHubBtn.Background = ghIdle;
        GitHubBtn.BackgroundTransition = new BrushTransition { Duration = TimeSpan.FromMilliseconds(140) };
        GitHubBtn.PointerEntered += (_, _) =>
        {
            GitHubBtn.Background = new SolidColorBrush(Chip);
            GitHubLabel.Foreground = GitHubIcon.Foreground = new SolidColorBrush(Accent);
        };
        GitHubBtn.PointerExited += (_, _) =>
        {
            GitHubBtn.Background = ghIdle;
            GitHubLabel.Foreground = GitHubIcon.Foreground = new SolidColorBrush(Mute);
        };
        Taps.NoDoubleTap(GitHubBtn);
        GitHubBtn.Tapped += async (_, _) =>
            await Windows.System.Launcher.LaunchUriAsync(new Uri(AppInfo.RepoUrl));

        TabGeneral.Tapped += (_, _) => ShowTab(false);
        TabAbout.Tapped += (_, _) => ShowTab(true);

        // Esc closes the page without Windows showing an "Esc" popup on hover.
        Layer.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        var esc = new KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
        esc.Invoked += (_, e) => { e.Handled = true; CloseRequested?.Invoke(); };
        Layer.KeyboardAccelerators.Add(esc);
    }

    // ---- Update check ----
    private static readonly Color AccentLight = Color.FromArgb(255, 0xD3, 0xC7, 0xFF);
    private Microsoft.UI.Composition.DropShadow? _updateShadow;
    private bool _checking, _updateHover;

    /// <summary>A check has finished (the gear shows a dot when a newer version exists).</summary>
    public event Action? UpdateChecked;

    private void InitUpdateButton()
    {
        UpdateBtn.BackgroundTransition = new BrushTransition { Duration = TimeSpan.FromMilliseconds(140) };
        UpdateBtn.PointerEntered += (_, _) => { _updateHover = true; PaintUpdateButton(); };
        UpdateBtn.PointerExited += (_, _) => { _updateHover = false; PaintUpdateButton(); };
        UpdateFill.Loaded += (_, _) => ShowUpdateGlow();
        UpdateFill.SizeChanged += (_, _) => ShowUpdateGlow();
        Taps.NoDoubleTap(UpdateBtn);
        UpdateBtn.Tapped += async (_, _) =>
        {
            if (UpdateChecker.Available is { } version)
            {
                // Only opens the release page, nothing is downloaded or installed by the app.
                await Windows.System.Launcher.LaunchUriAsync(new Uri(UpdateChecker.ReleaseUrl(version)));
                return;
            }
            if (_checking) return;
            _checking = true;
            UpdateLabel.Text = "Checking\u2026";
            var reached = await UpdateChecker.CheckAsync();
            _checking = false;
            ShowUpdateState();
            UpdateChecked?.Invoke();
            if (UpdateChecker.Available != null) return;
            // Short answer in place of the slogan.
            SloganText.Text = reached ? "You\u2019re up to date." : "Couldn\u2019t reach GitHub.";
            await Task.Delay(3000);
            ShowUpdateState();
        };
        ShowUpdateState();
    }

    /// <summary>Brings button and text up to date with the last check.</summary>
    public void ShowUpdateState()
    {
        if (_checking) return;
        var version = UpdateChecker.Available;
        SloganText.Text = version == null ? "Route your sound." : "A new version is available.";
        UpdateLabel.Text = version == null ? "Check for updates" : $"Download {version}";
        UpdateIcon.Text = version == null ? "\uE72C" : "\uE896";
        PaintUpdateButton();
        ShowUpdateGlow();
    }

    private void PaintUpdateButton()
    {
        var available = UpdateChecker.Available != null;
        UpdateFill.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
        UpdateFill.Fill = new SolidColorBrush(_updateHover ? AccentLight : Accent);
        var clear = Color.FromArgb(0, Chip.R, Chip.G, Chip.B);
        UpdateBtn.Background = new SolidColorBrush(!available && _updateHover ? Chip : clear);
        UpdateBtn.BorderBrush = new SolidColorBrush(available ? Color.FromArgb(0, 255, 255, 255) : Color.FromArgb(0x2E, 255, 255, 255));
        UpdateLabel.Foreground = UpdateIcon.Foreground =
            new SolidColorBrush(available ? Dark : _updateHover ? Accent : Mute);
    }

    private void ShowUpdateGlow()
    {
        var available = UpdateChecker.Available != null;
        if (_updateShadow != null) _updateShadow.Opacity = available ? 0.7f : 0f;
        if (!available || UpdateFill.ActualWidth <= 0 || _updateShadow != null) return;
        var size = new System.Numerics.Vector2((float)UpdateFill.ActualWidth, (float)UpdateFill.ActualHeight);
        (_updateShadow, _) = Glow.Create(UpdateGlow, Accent, 14, 0.7f, size, Glow.Mask(UpdateFill));
    }

    private void Persist()
    {
        SettingsStore.SaveGeneral(_s);
        Changed?.Invoke(_s);
    }

    // ---- Fading the whole page in and out ----
    public void Open()
    {
        Visibility = Visibility.Visible;
        ShowTab(false, animate: false);
        ShowUpdateState();
        Run(null, (Layer, "Opacity", 0, 1, 220), (LayerY, "Y", 18, 0, 320));
    }

    public void Close()
    {
        Run(() => Visibility = Visibility.Collapsed, (Layer, "Opacity", 1, 0, 160), (LayerY, "Y", 0, 12, 160));
    }

    private static void Run(Action? done, params (DependencyObject Target, string Prop, double From, double To, double Ms)[] items)
    {
        var sb = new Storyboard();
        foreach (var (target, prop, from, to, ms) in items)
        {
            var a = new DoubleAnimation
            {
                From = from,
                To = to,
                Duration = TimeSpan.FromMilliseconds(ms),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            };
            Storyboard.SetTarget(a, target);
            Storyboard.SetTargetProperty(a, prop);
            sb.Children.Add(a);
        }
        if (done != null) sb.Completed += (_, _) => done();
        sb.Begin();
    }

    // ---- Tabs ----
    private void ShowTab(bool about, bool animate = true)
    {
        if (animate && about == _aboutTab) return;
        _aboutTab = about;

        TabGeneralText.Foreground = new SolidColorBrush(about ? Mute : Dark);
        TabAboutText.Foreground = new SolidColorBrush(about ? Dark : Mute);

        var x = about ? 150 : 0;
        if (animate)
        {
            var a = new DoubleAnimation
            {
                To = x,
                Duration = TimeSpan.FromMilliseconds(320),
                EasingFunction = new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut },
            };
            Storyboard.SetTarget(a, TabHiX);
            Storyboard.SetTargetProperty(a, "X");
            var sb = new Storyboard();
            sb.Children.Add(a);
            sb.Begin();
        }
        else TabHiX.X = x;

        GeneralPanel.Visibility = about ? Visibility.Collapsed : Visibility.Visible;
        AboutPanel.Visibility = about ? Visibility.Visible : Visibility.Collapsed;
        UIElement shown = about ? AboutPanel : GeneralPanel;
        if (animate) Run(null, (shown, "Opacity", 0, 1, 180));
    }

    // ---- Output buffer ----
    private void BuildBufferPills()
    {
        var clear = Color.FromArgb(0, Chip.R, Chip.G, Chip.B);
        foreach (var ms in BufferChoices)
        {
            var label = new TextBlock
            {
                Text = $"{ms} ms",
                FontSize = 13,
                FontWeight = Microsoft.UI.Text.FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center,
            };
            // Check mark like Material You segments; only visible on the chosen segment.
            var check = new TextBlock
            {
                Text = "\uE73E",
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 12,
                Foreground = new SolidColorBrush(Dark),
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
            };
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            row.Children.Add(check);
            row.Children.Add(label);

            var pill = new Border
            {
                Width = 78,
                Height = 36,
                CornerRadius = new CornerRadius(18),
                Background = new SolidColorBrush(clear),
                BackgroundTransition = new BrushTransition { Duration = TimeSpan.FromMilliseconds(160) },
                Child = row,
            };
            var value = ms;
            Taps.NoDoubleTap(pill);
            pill.Tapped += (_, _) => SelectBuffer(value, true);
            // Hover: soft tint only on segments that are not chosen.
            pill.PointerEntered += (_, _) => { if (_bufferSel != value) pill.Background = new SolidColorBrush(Chip); };
            pill.PointerExited += (_, _) => { if (_bufferSel != value) pill.Background = new SolidColorBrush(clear); };
            _pills.Add((pill, label, check, ms));
            BufferPills.Children.Add(pill);
        }
        SelectBuffer(BufferChoices.Contains(_s.BufferMs) ? _s.BufferMs : 10, false);
    }

    private void SelectBuffer(int ms, bool raise)
    {
        var changed = ms != _bufferSel;
        _bufferSel = ms;
        foreach (var (pill, label, check, v) in _pills)
        {
            var on = v == ms;
            pill.Background = new SolidColorBrush(on ? Accent : Color.FromArgb(0, Chip.R, Chip.G, Chip.B));
            label.Foreground = new SolidColorBrush(on ? Dark : Mute);
            if (on)
            {
                var wasHidden = check.Visibility == Visibility.Collapsed;
                check.Visibility = Visibility.Visible;
                if (wasHidden && changed) Run(null, (check, "Opacity", 0, 1, 180));
            }
            else check.Visibility = Visibility.Collapsed;
        }
        if (!raise) return;
        _s = _s with { BufferMs = ms };
        Persist();
        BufferChanged?.Invoke(ms);
    }

    // ---- Licenses (from THIRD-PARTY-NOTICES.txt next to the app) ----
    private record Notice(string Name, string License, string Copyright, string Text);

    private static List<Notice> ReadNotices()
    {
        var list = new List<Notice>();
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.txt");
            if (!File.Exists(path)) return list;
            string? name = null, lic = "", copy = "";
            var text = new System.Text.StringBuilder();

            void Flush()
            {
                if (name != null) list.Add(new Notice(name, lic ?? "", copy ?? "", text.ToString().Trim()));
                text.Clear();
            }

            foreach (var line in File.ReadAllLines(path))
            {
                if (line.StartsWith("### "))
                {
                    Flush();
                    var parts = line[4..].Split('|', StringSplitOptions.TrimEntries);
                    name = parts[0];
                    lic = parts.Length > 1 ? parts[1] : "";
                    copy = parts.Length > 2 ? parts[2] : "";
                }
                else text.AppendLine(line);
            }
            Flush();
        }
        catch { }
        return list;
    }

    private void BuildLicenses()
    {
        var notices = ReadNotices();
        if (notices.Count == 0)
        {
            LicenseList.Children.Add(new TextBlock
            {
                Text = "License file not found",
                Foreground = new SolidColorBrush(Mute),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 24, 0, 24),
            });
            return;
        }

        for (int i = 0; i < notices.Count; i++)
        {
            var n = notices[i];
            var title = new TextBlock { Text = n.Name, FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.Medium, Foreground = new SolidColorBrush(Ink) };
            var sub = new TextBlock { Text = $"{n.License} · {n.Copyright}", FontSize = 12, Foreground = new SolidColorBrush(Mute), TextTrimming = TextTrimming.CharacterEllipsis };
            var chevron = new TextBlock
            {
                Text = "\uE70D",
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 14,
                Foreground = new SolidColorBrush(Mute),
                VerticalAlignment = VerticalAlignment.Center,
            };

            var head = new Grid { Padding = new Thickness(22, 16, 22, 16), Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)), ColumnSpacing = 18 };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(title);
            left.Children.Add(sub);
            head.Children.Add(left);
            Grid.SetColumn(chevron, 1);
            head.Children.Add(chevron);

            var body = new ScrollViewer
            {
                MaxHeight = 240,
                Padding = new Thickness(0, 0, 14, 0),
                Margin = new Thickness(22, 4, 22, 18),
                Content = new TextBlock
                {
                    Text = n.Text,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 11,
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true,
                    Foreground = new SolidColorBrush(Mute),
                },
            };

            // Same springy expand animation as on the device rows; when expanded the area gets slightly lighter.
            var lifted = new SolidColorBrush(Color.FromArgb(255, 0x17, 0x12, 0x1F));
            var clear = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
            var host = new Grid { Background = lifted };
            host.Children.Add(body);
            var reveal = new SpringReveal(host, body);

            Taps.NoDoubleTap(head);
            head.Tapped += (_, _) =>
            {
                var open = !reveal.IsOpen;
                chevron.Text = open ? "\uE70E" : "\uE70D";
                head.Background = open ? lifted : clear;
                reveal.Set(open, head.ActualWidth);
            };

            var stack = new StackPanel();
            stack.Children.Add(head);
            stack.Children.Add(host);
            LicenseList.Children.Add(new Border
            {
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x1F, 255, 255, 255)),
                BorderThickness = new Thickness(0, i == 0 ? 0 : 1, 0, 0),
                Child = stack,
            });
        }
    }
}

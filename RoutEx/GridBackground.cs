using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace RoutEx;

/// <summary>
/// Fine grid as a background. The cell under the mouse pointer lights up and fades out again at once (no trail).
/// The lines around the pointer get brighter. In addition, random cells light up slowly and softly now and then (ambient),
/// only where they do not disappear behind the cards. Runs only while the window is visible.
/// </summary>
public sealed class GridBackground : Grid
{
    // ---- Settings (inspired by React Bits "Cursor Grid") ----
    private const double CellSize = 30;          // cellSize
    private const double LineWidth = 0.6;        // lineWidth
    private const double GridOpacity = 0.07;     // gridOpacity: lines at rest
    private const double Radius = 110;           // radius: reach of the brighter lines
    private const double Spotlight = 1.0;        // spotlight
    private const double EdgeFade = 0.4;         // edgeFade: the grid fades out towards the edges
    private const double Ambient = 0.25;         // ambient: frequency of the random cells
    private const double AmbientPerSecond = 6;   // cells per second at Ambient = 1

    // Times in milliseconds
    private const double SpotSmoothMs = 60;      // smoothing of the brighter lines at the pointer (no trail)
    private const double AmbientRiseMs = 350;
    private const double AmbientHoldMs = 500;    // holdTime
    private const double AmbientFadeMs = 1400;

    // Brightness (opacity) of the lit cells
    private const double LitFill = 0.10;         // fillOpacity: fill under the pointer
    private const double LitStroke = 0.28;       // outline of the lit cell
    private const double AmbientFillFactor = 1.0; // random cells as bright as the cell at the pointer
    private const double SpotAlpha = 0.30;       // lines at the pointer (in addition to GridOpacity)

    private static readonly Color Lavender = Color.FromArgb(255, 0xAC, 0x94, 0xFF);
    private static readonly Color Back = Color.FromArgb(255, 0x0E, 0x0B, 0x14);

    private sealed class CellState
    {
        public int C, R;
        public Rectangle Rect = null!;
        public double Spot, SpotTarget;
        public double AmbAge = -1;   // < 0: no ambient active
        public byte FillA, StrokeA;
    }

    private readonly Canvas _layer = new() { IsHitTestVisible = false };
    private readonly Microsoft.UI.Xaml.Shapes.Path _lines = new() { IsHitTestVisible = false };
    private readonly Rectangle _fadeL = new(), _fadeR = new(), _fadeT = new(), _fadeB = new();
    private readonly Dictionary<long, CellState> _cells = new();
    private readonly List<CellState> _buffer = new();
    private readonly Stack<Rectangle> _pool = new();
    private readonly Random _rng = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private int _cols, _rows;
    private double _offX, _offY;
    private Point? _ptr;
    private long _last;
    private double _spawnAcc;
    private bool _subscribed;

    /// <summary>Elements that cover the grid (the cards). Random cells only appear outside of them.</summary>
    public List<FrameworkElement> Occluders { get; } = new();

    /// <summary>Queried every frame. While the window is hidden or minimized, the grid rests.</summary>
    public Func<bool>? IsHostVisible { get; set; }

    public GridBackground()
    {
        IsHitTestVisible = false;
        _lines.Stroke = new SolidColorBrush(Color.FromArgb((byte)Math.Round(GridOpacity * 255), Lavender.R, Lavender.G, Lavender.B));
        _lines.StrokeThickness = LineWidth;

        Children.Add(_lines);
        Children.Add(_layer);

        // Soft edges: four strips in the background color that fade out towards the inside.
        SetupFade(_fadeL, HorizontalAlignment.Left, VerticalAlignment.Stretch, 0, 0, 1, 0);
        SetupFade(_fadeR, HorizontalAlignment.Right, VerticalAlignment.Stretch, 1, 0, 0, 0);
        SetupFade(_fadeT, HorizontalAlignment.Stretch, VerticalAlignment.Top, 0, 0, 0, 1);
        SetupFade(_fadeB, HorizontalAlignment.Stretch, VerticalAlignment.Bottom, 0, 1, 0, 0);

        SizeChanged += (_, _) => Rebuild();
        Loaded += (_, _) => Subscribe(true);
        Unloaded += (_, _) => Subscribe(false);
    }

    private void SetupFade(Rectangle r, HorizontalAlignment h, VerticalAlignment v, double x0, double y0, double x1, double y1)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(x0, y0), EndPoint = new Point(x1, y1) };
        brush.GradientStops.Add(new GradientStop { Offset = 0, Color = Color.FromArgb(230, Back.R, Back.G, Back.B) });
        brush.GradientStops.Add(new GradientStop { Offset = 1, Color = Color.FromArgb(0, Back.R, Back.G, Back.B) });
        r.Fill = brush;
        r.HorizontalAlignment = h;
        r.VerticalAlignment = v;
        r.IsHitTestVisible = false;
        Children.Add(r);
    }

    /// <summary>Position of the mouse pointer relative to the grid, or null if it has left the window.</summary>
    public void SetPointer(Point? p) => _ptr = p;

    private void Subscribe(bool on)
    {
        if (on == _subscribed) return;
        _subscribed = on;
        if (on) { _last = _clock.ElapsedTicks; CompositionTarget.Rendering += OnFrame; }
        else CompositionTarget.Rendering -= OnFrame;
    }

    // ---- Rebuild the grid (size changed) ----
    private void Rebuild()
    {
        double w = ActualWidth, h = ActualHeight;
        foreach (var st in _cells.Values) Release(st);
        _cells.Clear();
        _cols = (int)Math.Floor(w / CellSize);
        _rows = (int)Math.Floor(h / CellSize);
        // The grid is centered so that the same margin remains left and right (top and bottom).
        _offX = (w - _cols * CellSize) / 2;
        _offY = (h - _rows * CellSize) / 2;

        var pg = new PathGeometry();
        for (int i = 0; i <= _cols; i++)
        {
            double x = _offX + i * CellSize;
            pg.Figures.Add(Line(x, _offY, x, _offY + _rows * CellSize));
        }
        for (int j = 0; j <= _rows; j++)
        {
            double y = _offY + j * CellSize;
            pg.Figures.Add(Line(_offX, y, _offX + _cols * CellSize, y));
        }
        _lines.Data = pg;

        _fadeL.Width = _fadeR.Width = Math.Max(0, w * EdgeFade / 2);
        _fadeT.Height = _fadeB.Height = Math.Max(0, h * EdgeFade / 2);
    }

    private static PathFigure Line(double x0, double y0, double x1, double y1)
    {
        var f = new PathFigure { StartPoint = new Point(x0, y0), IsClosed = false };
        f.Segments.Add(new LineSegment { Point = new Point(x1, y1) });
        return f;
    }

    // ---- Cells ----
    private static long Key(int c, int r) => ((long)r << 32) | (uint)c;

    private CellState Get(int c, int r)
    {
        var key = Key(c, r);
        if (_cells.TryGetValue(key, out var st)) return st;
        Rectangle rect;
        if (_pool.Count > 0) rect = _pool.Pop();
        else
        {
            rect = new Rectangle
            {
                Width = CellSize,
                Height = CellSize,
                StrokeThickness = LineWidth,
                Fill = new SolidColorBrush(Color.FromArgb(0, Lavender.R, Lavender.G, Lavender.B)),
                Stroke = new SolidColorBrush(Color.FromArgb(0, Lavender.R, Lavender.G, Lavender.B)),
                IsHitTestVisible = false,
            };
        }
        Canvas.SetLeft(rect, _offX + c * CellSize);
        Canvas.SetTop(rect, _offY + r * CellSize);
        _layer.Children.Add(rect);
        st = new CellState { C = c, R = r, Rect = rect };
        _cells[key] = st;
        return st;
    }

    private void Release(CellState st)
    {
        _layer.Children.Remove(st.Rect);
        ((SolidColorBrush)st.Rect.Fill).Color = Color.FromArgb(0, Lavender.R, Lavender.G, Lavender.B);
        ((SolidColorBrush)st.Rect.Stroke).Color = Color.FromArgb(0, Lavender.R, Lavender.G, Lavender.B);
        _pool.Push(st.Rect);
    }

    private static double AmbientCurve(double age)
    {
        if (age < AmbientRiseMs) return age / AmbientRiseMs;
        if (age < AmbientRiseMs + AmbientHoldMs) return 1;
        double t = (age - AmbientRiseMs - AmbientHoldMs) / AmbientFadeMs;
        return t >= 1 ? 0 : 1 - t * t * (3 - 2 * t);   // soft fade-out
    }

    // ---- One frame ----
    private void OnFrame(object? sender, object e)
    {
        long now = _clock.ElapsedTicks;
        double dt = (now - _last) * 1000.0 / Stopwatch.Frequency;
        _last = now;
        if (_cols == 0 || _rows == 0) return;
        if (IsHostVisible != null && !IsHostVisible()) return;
        dt = Math.Clamp(dt, 1, 50);

        // 1) Set targets: the cell under the pointer and the lines within its reach.
        foreach (var st in _cells.Values) st.SpotTarget = 0;
        if (_ptr is Point p)
        {
            int c0 = Math.Max(0, (int)Math.Floor((p.X - _offX - Radius) / CellSize));
            int c1 = Math.Min(_cols - 1, (int)Math.Floor((p.X - _offX + Radius) / CellSize));
            int r0 = Math.Max(0, (int)Math.Floor((p.Y - _offY - Radius) / CellSize));
            int r1 = Math.Min(_rows - 1, (int)Math.Floor((p.Y - _offY + Radius) / CellSize));
            for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++)
                {
                    double cx = _offX + (c + 0.5) * CellSize, cy = _offY + (r + 0.5) * CellSize;
                    double t = Math.Sqrt((cx - p.X) * (cx - p.X) + (cy - p.Y) * (cy - p.Y)) / Radius;
                    if (t >= 1) continue;
                    var st = Get(c, r);
                    st.SpotTarget = Spotlight * (1 - t) * (1 - t);
                }
        }

        // 2) Random cells, only where no card is in front.
        _spawnAcc += dt / 1000.0 * Ambient * AmbientPerSecond;
        if (_spawnAcc >= 1)
        {
            List<Rect>? occ = null;
            while (_spawnAcc >= 1)
            {
                _spawnAcc -= 1;
                occ ??= OccluderRects();
                for (int tries = 0; tries < 24; tries++)
                {
                    int c = _rng.Next(_cols), r = _rng.Next(_rows);
                    if (!CellVisible(c, r, occ)) continue;
                    var st = Get(c, r);
                    if (st.AmbAge < 0) st.AmbAge = 0;
                    break;
                }
            }
        }

        // 3) Carry the state on and draw.
        _buffer.Clear();
        _buffer.AddRange(_cells.Values);
        double spotK = Math.Min(1, dt / SpotSmoothMs);
        foreach (var st in _buffer)
        {
            st.Spot += (st.SpotTarget - st.Spot) * spotK;

            double amb = 0;
            if (st.AmbAge >= 0)
            {
                st.AmbAge += dt;
                amb = AmbientCurve(st.AmbAge);
                if (st.AmbAge >= AmbientRiseMs + AmbientHoldMs + AmbientFadeMs) st.AmbAge = -1;
            }

            if (st.Spot < 0.02 && st.AmbAge < 0)
            {
                Release(st);
                _cells.Remove(Key(st.C, st.R));
                continue;
            }

            // At the pointer only the lines light up (spotlight). Filled cells only exist as ambient.
            double fill = LitFill * AmbientFillFactor * amb;
            double stroke = st.Spot * SpotAlpha + LitStroke * amb * 0.7;
            byte fa = (byte)Math.Round(Math.Clamp(fill, 0, 1) * 255);
            byte sa = (byte)Math.Round(Math.Clamp(stroke, 0, 1) * 255);
            if (fa != st.FillA) { st.FillA = fa; ((SolidColorBrush)st.Rect.Fill).Color = Color.FromArgb(fa, Lavender.R, Lavender.G, Lavender.B); }
            if (sa != st.StrokeA) { st.StrokeA = sa; ((SolidColorBrush)st.Rect.Stroke).Color = Color.FromArgb(sa, Lavender.R, Lavender.G, Lavender.B); }
        }
    }

    private List<Rect> OccluderRects()
    {
        var list = new List<Rect>();
        foreach (var o in Occluders)
        {
            try { list.Add(o.TransformToVisual(this).TransformBounds(new Rect(0, 0, o.ActualWidth, o.ActualHeight))); }
            catch { }
        }
        return list;
    }

    private bool CellVisible(int c, int r, List<Rect> occ)
    {
        double l = _offX + c * CellSize + 2, t = _offY + r * CellSize + 2, rt = l + CellSize - 4, b = t + CellSize - 4;
        foreach (var o in occ)
            if (l < o.Right && rt > o.Left && t < o.Bottom && b > o.Top) return false;
        return true;
    }
}

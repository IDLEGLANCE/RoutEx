namespace RoutEx;

/// <summary>
/// 20 soft shapes for the "on" state. Each shape is a radius function r(angle),
/// normalized to radius 27 (tile 56 x 56). They are handed out to devices at random at startup.
/// </summary>
public static class ShapeCatalog
{
    public const int N = 96;
    public static readonly double[] Theta = Enumerable.Range(0, N)
        .Select(i => 2 * Math.PI * i / N - Math.PI / 2).ToArray();

    private static Func<double, double> Ell(double a, double b, double rot) => t =>
    {
        var u = t - rot;
        return a * b / Math.Sqrt(Math.Pow(b * Math.Cos(u), 2) + Math.Pow(a * Math.Sin(u), 2));
    };

    private static Func<double, double> Rose(int k, double a) =>
        t => 1 + a * Math.Cos(k * (t + Math.PI / 2));

    private static Func<double, double> Sharp(int k, double a, double p) => t =>
    {
        var v = Math.Pow((1 + Math.Cos(k * (t + Math.PI / 2))) / 2, p);
        return 1 - a + a * v;
    };

    private static double G(double t, double c, double w)
    {
        var d = Math.Atan2(Math.Sin(t - c), Math.Cos(t - c));
        return Math.Exp(-d * d / w);
    }

    private static readonly (string Name, Func<double, double> F)[] All =
    {
        ("Circle", _ => 1),
        ("Oval", Ell(1, .78, 0)),
        ("Tilted oval", Ell(1, .78, Math.PI / 6)),
        ("Bean", t => (1 + .1 * Math.Cos(2 * t)) * (1 - .22 * G(t, Math.PI / 2, .35))),
        ("Pillow", Rose(4, -.17)),
        ("Pebble", t => 1 + .065 * Math.Cos(2 * t + .8) + .06 * Math.Cos(3 * t + .2)),
        ("Tuber", t => 1 + .16 * Math.Cos(3 * t + .5) + .1 * Math.Cos(2 * t + 1) + .05 * Math.Cos(5 * t)),
        ("Peanut", t => 1 + .28 * Math.Cos(2 * t) - .12 * Math.Cos(4 * t)),
        ("Cloud", t => 1 + .1 * Math.Cos(3 * t + .4) + .09 * Math.Cos(5 * t + 1.3) + .06 * Math.Cos(7 * t)),
        ("Amoeba", t => 1 + .14 * Math.Cos(2 * t + 1) + .1 * Math.Cos(3 * t + 2) + .07 * Math.Cos(4 * t + .5)),
        ("Clover 3", Rose(3, .2)),
        ("Clover 4", Rose(4, .14)),
        ("Flower 5", Rose(5, .13)),
        ("Propeller 3", Sharp(3, .38, 1.4)),
        ("Cross", Sharp(4, .4, .55)),
        ("Burst 10", Sharp(10, .2, 2.2)),
        ("Stern 5", Sharp(5, .32, 3)),
        ("Swirl", t => 1 + .2 * Math.Cos(3 * t + 1.9 * Math.Sin(t + .5))),
        ("Blob", t => 1 + .10 * Math.Cos(2 * t + .6) + .09 * Math.Cos(3 * t + 1.9) + .06 * Math.Cos(5 * t + .3)),
        ("Spot", t => 1 + .1 * Math.Cos(2 * t + 2.5) + .11 * Math.Cos(4 * t + .5) + .08 * Math.Cos(7 * t + 1)),
    };

    public static int Count => All.Length;

    /// <summary>Fixed shape "Flower 5" (for example for chosen apps in the app picker).</summary>
    public const int Flower5 = 12;

    private static readonly double[][] Cache = new double[All.Length][];

    /// <summary>Normalized radii (max. 27) for shape <paramref name="index"/>.</summary>
    public static double[] Radii(int index)
    {
        index %= All.Length;
        if (Cache[index] != null) return Cache[index];
        var raw = Theta.Select(All[index].F).ToArray();
        var max = raw.Max();
        return Cache[index] = raw.Select(r => r / max * 27).ToArray();
    }

    // Random distribution: shuffled anew on every app start, each device keeps its shape
    // as long as the app runs. Shapes only repeat once all 20 are used.
    private static readonly Random Rng = new();
    private static readonly List<int> Bag = new();
    private static readonly Dictionary<string, int> Assigned = new();

    public static int ShapeFor(string deviceId)
    {
        if (Assigned.TryGetValue(deviceId, out var existing)) return existing;
        if (Bag.Count == 0)
            Bag.AddRange(Enumerable.Range(0, All.Length).OrderBy(_ => Rng.Next()));
        var idx = Bag[0];
        Bag.RemoveAt(0);
        Assigned[deviceId] = idx;
        return idx;
    }
}

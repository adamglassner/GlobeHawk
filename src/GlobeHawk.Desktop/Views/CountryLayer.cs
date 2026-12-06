using System.Windows;
using System.Windows.Media;
using GlobeHawk.Models;

namespace GlobeHawk.Views;

/// <summary>
/// Country borders for the World holidays section, drawn by the globe and the flat map in place of the simplified
/// coastline: every country and territory is its own shape you can hover and click. Places hidden by the filters are
/// faded and can't be clicked, the hovered one lights up and the selected one is filled with the accent color.
/// </summary>
public sealed class CountryLayer
{
    /// <summary>Whether a place passes the current filters (search, recognition, continent).</summary>
    public Func<HolidayCountry, bool> IsShown { get; set; } = _ => true;
    public HolidayCountry? Selected { get; set; }
    public HolidayCountry? Hover { get; set; }

    /// <summary>The shown place under a point, or null.</summary>
    public HolidayCountry? HitTest(GeoPoint p)
    {
        var c = HolidayData.At(p);
        return c != null && IsShown(c) ? c : null;
    }

    // ----- Colors (the holiday map's own palette) -----

    public sealed record Palette(Brush Ocean, Brush Land, Brush Hover, Brush Selected, Color Stroke, Color SelectedStroke, double DimOpacity);

    private static readonly Palette LightPalette = new(GeoPalette.B("#E8EFEC"), GeoPalette.B("#CFE0DA"), GeoPalette.B("#5EEAD4"), GeoPalette.B("#0D9488"),
        GeoPalette.C("#FFFFFF"), GeoPalette.C("#064E47"), 0.18);
    private static readonly Palette DarkPalette = new(GeoPalette.B("#101815"), GeoPalette.B("#33544B"), GeoPalette.B("#5EEAD4"), GeoPalette.B("#2DD4BF"),
        GeoPalette.C("#0C1210"), GeoPalette.C("#E6FFFA"), 0.12);

    public static Palette Colors(bool dark) => dark ? DarkPalette : LightPalette;

    // ----- Flat map: each place's borders in 0…1 Mercator units, built once -----

    private static readonly Dictionary<string, StreamGeometry> MercatorCache = new();

    public static StreamGeometry MercatorGeometry(HolidayCountry c)
    {
        if (MercatorCache.TryGetValue(c.Key, out var g)) return g;
        g = new StreamGeometry { FillRule = FillRule.EvenOdd };
        using (var ctx = g.Open())
            foreach (var ring in c.Shapes)
            {
                int n = ring.Length / 2;
                if (n < 3) continue;
                var pts = new List<Point>(n);
                for (int i = 0; i < n; i++)
                {
                    var (x, y) = Geo.Mercator(new GeoPoint(ring[i * 2], ring[i * 2 + 1]));
                    pts.Add(new Point(x, y));
                }
                ctx.BeginFigure(pts[0], true, true);
                ctx.PolyLineTo(pts.Skip(1).ToList(), true, true);
            }
        g.Freeze();
        MercatorCache[c.Key] = g;
        return g;
    }

    // ----- Globe: each ring as 3D unit vectors, so projecting needs no trigonometry -----

    public sealed class Ring
    {
        public required double[] X { get; init; }
        public required double[] Y { get; init; }
        public required double[] Z { get; init; }
        /// <summary>Unit vector to the ring's middle and the sine of its angular radius, to skip rings behind the globe.</summary>
        public double Cx, Cy, Cz, SinRadius;
    }

    private static readonly Dictionary<string, Ring[]> RingCache = new();

    public static Ring[] Rings(HolidayCountry c)
    {
        if (RingCache.TryGetValue(c.Key, out var rings)) return rings;
        var list = new List<Ring>(c.Shapes.Count);
        foreach (var shape in c.Shapes)
        {
            int n = shape.Length / 2;
            if (n < 3) continue;
            var r = new Ring { X = new double[n], Y = new double[n], Z = new double[n] };
            double sx = 0, sy = 0, sz = 0;
            for (int i = 0; i < n; i++)
            {
                double lon = Geo.Rad(shape[i * 2]), lat = Geo.Rad(shape[i * 2 + 1]);
                double cl = Math.Cos(lat);
                r.X[i] = cl * Math.Cos(lon); r.Y[i] = cl * Math.Sin(lon); r.Z[i] = Math.Sin(lat);
                sx += r.X[i]; sy += r.Y[i]; sz += r.Z[i];
            }
            double len = Math.Sqrt(sx * sx + sy * sy + sz * sz);
            if (len < 1e-9) { r.Cx = 0; r.Cy = 0; r.Cz = 1; r.SinRadius = 1; }
            else
            {
                r.Cx = sx / len; r.Cy = sy / len; r.Cz = sz / len;
                double minDot = 1;
                for (int i = 0; i < n; i++) minDot = Math.Min(minDot, r.X[i] * r.Cx + r.Y[i] * r.Cy + r.Z[i] * r.Cz);
                double angle = Math.Acos(Math.Clamp(minDot, -1, 1));
                r.SinRadius = angle >= Math.PI / 2 ? 1 : Math.Sin(angle);
            }
            list.Add(r);
        }
        rings = list.ToArray();
        RingCache[c.Key] = rings;
        return rings;
    }

    /// <summary>The camera's east, north and view directions for an orthographic view centered on <paramref name="c"/>.</summary>
    public static (double[] East, double[] North, double[] View) Basis(GeoPoint c)
    {
        double lon = Geo.Rad(c.Lon), lat = Geo.Rad(c.Lat);
        double sl = Math.Sin(lon), cl = Math.Cos(lon), sp = Math.Sin(lat), cp = Math.Cos(lat);
        return (new[] { -sl, cl, 0 }, new[] { -sp * cl, -sp * sl, cp }, new[] { cp * cl, cp * sl, sp });
    }
}

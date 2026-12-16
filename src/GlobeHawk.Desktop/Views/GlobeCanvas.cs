using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GlobeHawk.Models;
using GlobeHawk.Services;

namespace GlobeHawk.Views;

/// <summary>
/// The Earth page's 3D globe: an orthographic view of the world from space, with stars, a glowing atmosphere, lit
/// oceans and land, optional latitude/longitude lines, city and sea labels, and place pins. Drag to spin it, use the
/// mouse wheel to zoom at the pointer and double-click to fly in.
/// </summary>
public sealed class GlobeCanvas : GeoCanvas
{
    public GlobeCanvas(Camera camera) : base(camera)
    {
        WorldStyle = MapStyle.Satellite;
        Unloaded += (_, _) => { CompositionTarget.Rendering -= OnSpinFrame; _settle?.Stop(); };
    }

    /// <summary>Slowly turns the globe eastward (degrees a second), for the Home page. Off during the self-test.</summary>
    public double AutoSpin
    {
        get => _spin;
        set
        {
            _spin = value;
            CompositionTarget.Rendering -= OnSpinFrame;
            if (value != 0 && !Services.SelfTest.IsRunning && !Services.Screenshots.IsRunning) CompositionTarget.Rendering += OnSpinFrame;
        }
    }
    private double _spin;
    private DateTime _lastSpin = DateTime.Now;

    private void OnSpinFrame(object? sender, EventArgs e)
    {
        var now = DateTime.Now;
        double dt = Math.Min(0.1, (now - _lastSpin).TotalSeconds);
        _lastSpin = now;
        if (!IsVisible) return;
        Camera.Set(new GeoPoint(Camera.Center.Lon + _spin * dt, Camera.Center.Lat), Camera.Radius);
        InvalidateVisual();
    }

    /// <summary>False draws the globe on a transparent background (no space or stars), for small previews.</summary>
    public bool ShowSpace { get; set; } = true;

    private bool _showGrid;
    public bool ShowGrid { get => _showGrid; set { _showGrid = value; Redraw(); } }

    private Point Mid => new(ActualWidth / 2, ActualHeight / 2);
    private double R => Camera.Radius;

    public override Point? ToScreen(GeoPoint p)
    {
        var (x, y, z) = Geo.Orthographic(p, Camera.Center);
        if (z < 0) return null;
        return new Point(Mid.X + x * R, Mid.Y - y * R);
    }

    /// <summary>Like <see cref="ToScreen"/> but with the depth: z near 1 faces you, near 0 is on the edge.</summary>
    private (Point P, double Z) Project(GeoPoint p)
    {
        var (x, y, z) = Geo.Orthographic(p, Camera.Center);
        return (new Point(Mid.X + x * R, Mid.Y - y * R), z);
    }

    public override GeoPoint? FromScreen(Point p) =>
        Geo.InverseOrthographic((p.X - Mid.X) / R, -(p.Y - Mid.Y) / R, Camera.Center);

    protected override void PanBy(double dx, double dy)
    {
        var c = Camera.Center;
        double cosLat = Math.Max(0.15, Math.Cos(Geo.Rad(c.Lat)));
        double lon = c.Lon - Geo.Deg(dx / R) / cosLat;
        double lat = Math.Clamp(c.Lat + Geo.Deg(dy / R), -85, 85);
        Camera.Set(new GeoPoint(lon, lat), Camera.Radius);
    }

    // ----- Drawing -----

    private static readonly (double X, double Y, double Size, double Alpha)[] Stars = MakeStars();

    private static (double, double, double, double)[] MakeStars()
    {
        var rnd = new Random(7);
        var stars = new (double, double, double, double)[320];
        for (int i = 0; i < stars.Length; i++)
            stars[i] = (rnd.NextDouble(), rnd.NextDouble(), 0.4 + rnd.NextDouble() * rnd.NextDouble() * 1.4, 0.25 + rnd.NextDouble() * 0.75);
        return stars;
    }

    private static readonly Brush Space = MakeSpace();
    private static Brush MakeSpace()
    {
        var b = new RadialGradientBrush(GeoPalette.C("#0F2236"), GeoPalette.C("#03070D")) { Center = new(0.5, 0.55), GradientOrigin = new(0.5, 0.55), RadiusX = 0.8, RadiusY = 0.8 };
        b.Freeze();
        return b;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        PinHits.Clear();
        PinsDrawn = 0;
        OutlinesDrawn = 0;
        LabelsDrawn = 0;
        if (w < 1 || h < 1) return;
        var pal = Palette;
        var mid = Mid;
        var tiles = Tiles;
        TilesMissing = 0;
        TilesDrawn = 0;

        // Space and stars (hidden once the globe fills the view)
        bool globeCovers = R > Math.Sqrt(w * w + h * h) / 2;
        dc.DrawRectangle(ShowSpace ? Space : Brushes.Transparent, null, new Rect(0, 0, w, h));
        if (!globeCovers && ShowSpace)
            foreach (var (sx, sy, size, alpha) in Stars)
            {
                var p = new Point(sx * w, sy * h);
                if ((p - mid).Length < R * 1.02) continue;
                dc.PushOpacity(alpha);
                dc.DrawEllipse(Brushes.White, null, p, size, size);
                dc.Pop();
            }

        // Atmosphere glow
        if (!globeCovers)
        {
            double ar = R * 1.09;
            var glow = new RadialGradientBrush { Center = new(0.5, 0.5), GradientOrigin = new(0.5, 0.5), RadiusX = 0.5, RadiusY = 0.5 };
            glow.GradientStops.Add(new GradientStop(GeoPalette.C("#9055B8FF"), R / ar));
            glow.GradientStops.Add(new GradientStop(GeoPalette.C("#3055B8FF"), (R / ar + 1) / 2));
            glow.GradientStops.Add(new GradientStop(GeoPalette.C("#0055B8FF"), 1));
            glow.Freeze();
            dc.DrawEllipse(glow, null, mid, ar, ar);
        }

        // Ocean
        var sphere = new EllipseGeometry(mid, R, R);
        dc.PushClip(sphere);
        if (Countries != null)
        {
            dc.DrawEllipse(CountryLayer.Colors(App.IsDark).Ocean, null, mid, R, R);
            DrawCountries(dc, Countries);
        }
        else
        {
            dc.DrawEllipse(pal.Water, null, mid, R, R);
            // The built-in world: the whole map offline, and the fallback under imagery that's still loading.
            if (tiles.Base == null || R < 600_000 || TileService.LooksOffline)
            {
                var coast = new Pen(new SolidColorBrush(pal.Coast), R > 3000 ? 1.2 : 0.8);
                coast.Freeze();
                foreach (var o in WorldData.Land) DrawOutline(dc, o, pal.LandFor(o.Name), coast);
                foreach (var o in WorldData.Lakes) DrawOutline(dc, o, pal.Water, coast);
            }
            if (tiles.Base != null || tiles.Overlays.Count > 0) DrawImagery(dc, tiles);
        }

        if (ShowGrid) DrawGrid(dc, pal);

        // Lighting: sun from the upper left, darker toward the edge, a soft highlight.
        if (R < 6000)
        {
            var shade = new RadialGradientBrush { Center = new(0.42, 0.4), GradientOrigin = new(0.3, 0.26), RadiusX = 0.62, RadiusY = 0.62 };
            shade.GradientStops.Add(new GradientStop(GeoPalette.C("#22FFFFFF"), 0));
            shade.GradientStops.Add(new GradientStop(GeoPalette.C("#00FFFFFF"), 0.35));
            shade.GradientStops.Add(new GradientStop(GeoPalette.C("#00000000"), 0.55));
            shade.GradientStops.Add(new GradientStop(GeoPalette.C("#8A000814"), 1));
            shade.Freeze();
            dc.DrawEllipse(shade, null, mid, R, R);
            var rim = new RadialGradientBrush { Center = new(0.5, 0.5), GradientOrigin = new(0.5, 0.5), RadiusX = 0.5, RadiusY = 0.5 };
            rim.GradientStops.Add(new GradientStop(GeoPalette.C("#0080D0FF"), 0.86));
            rim.GradientStops.Add(new GradientStop(GeoPalette.C("#6080D0FF"), 1));
            rim.Freeze();
            dc.DrawEllipse(rim, null, mid, R, R);
        }
        dc.Pop();

        if (ShowLabels && (!tiles.HasLabels || TileService.LooksOffline)) DrawLabels(dc, pal, w, h);
        DrawShapes(dc, w);
        DrawMyLocation(dc);
        foreach (var place in PinsToDraw)
        {
            var (p, z) = Project(place.Point);
            if (z < 0.08 || !Inside(p, w, h, 40)) continue;
            DrawPin(dc, place, p, showLabel: R > 1400 && z > 0.3);
        }
        DrawHoverLabel(dc);
    }

    /// <summary>World holidays: every country as its own shape, faded if filtered out, lit if hovered, filled with
    /// the accent if selected (drawn last so its outline is on top).</summary>
    private void DrawCountries(DrawingContext dc, CountryLayer layer)
    {
        var colors = CountryLayer.Colors(App.IsDark);
        var (east, north, view) = CountryLayer.Basis(Camera.Center);
        var pen = new Pen(new SolidColorBrush(colors.Stroke), R > 3000 ? 1 : 0.6) { LineJoin = PenLineJoin.Round };
        pen.Freeze();
        var selectedPen = new Pen(new SolidColorBrush(colors.SelectedStroke), 1.6) { LineJoin = PenLineJoin.Round };
        selectedPen.Freeze();
        var mid = Mid;
        foreach (var c in HolidayData.Countries.OrderBy(x => x == layer.Selected))
        {
            var g = ProjectCountry(c, east, north, view, mid);
            if (g == null) continue;
            bool shown = layer.IsShown(c);
            var fill = c == layer.Selected ? colors.Selected : c == layer.Hover && shown ? colors.Hover : colors.Land;
            if (!shown) dc.PushOpacity(colors.DimOpacity);
            dc.DrawGeometry(fill, c == layer.Selected ? selectedPen : pen, g);
            if (!shown) dc.Pop();
            OutlinesDrawn++;
        }
    }

    private StreamGeometry? ProjectCountry(HolidayCountry c, double[] e, double[] n, double[] v, Point mid)
    {
        StreamGeometry? g = null;
        StreamGeometryContext? ctx = null;
        double w = ActualWidth, h = ActualHeight;
        foreach (var ring in CountryLayer.Rings(c))
        {
            // Skip rings entirely on the far side.
            if (ring.Cx * v[0] + ring.Cy * v[1] + ring.Cz * v[2] < -ring.SinRadius - 0.01) continue;
            int count = ring.X.Length;
            var pts = new (double X, double Y, double Z)[count];
            int first = -1;
            for (int i = 0; i < count; i++)
            {
                double px = ring.X[i], py = ring.Y[i], pz = ring.Z[i];
                pts[i] = (px * e[0] + py * e[1] + pz * e[2], px * n[0] + py * n[1] + pz * n[2], px * v[0] + py * v[1] + pz * v[2]);
                if (first < 0 && pts[i].Z >= 0) first = i;
            }
            if (first < 0) continue;
            var unit = ClipToFront(pts, first);
            if (unit.Count < 3) continue;
            var screen = new List<Point>(unit.Count);
            double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
            foreach (var (x, y) in unit)
            {
                var p = new Point(mid.X + x * R, mid.Y - y * R);
                screen.Add(p);
                minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
                minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y);
            }
            if (maxX < 0 || maxY < 0 || minX > w || minY > h) continue;
            if (g == null) { g = new StreamGeometry { FillRule = FillRule.EvenOdd }; ctx = g.Open(); }
            ctx!.BeginFigure(screen[0], true, true);
            ctx.PolyLineTo(screen.Skip(1).ToList(), true, true);
        }
        if (g == null) return null;
        ctx!.Close();
        g.Freeze();
        return g;
    }

    // ----- Imagery on the globe -----

    private WriteableBitmap? _imagery;
    private int[] _pixels = [];
    private GeoPoint _lastCenter;
    private double _lastRadius;
    private DispatcherTimer? _settle;

    /// <summary>Draws the map tiles onto the sphere: every screen pixel on the globe is turned back into a latitude
    /// and longitude and colored from the tile that covers it (a lower zoom tile while the sharp one loads). Spread
    /// over every core; half resolution while the globe is moving, full resolution a moment after it stops.</summary>
    private void DrawImagery(DrawingContext dc, TileLayers tiles)
    {
        double w = ActualWidth, h = ActualHeight;
        var mid = Mid;
        double r = R;
        bool moving = Camera.Center != _lastCenter || Math.Abs(Camera.Radius - _lastRadius) > 1e-9;
        _lastCenter = Camera.Center;
        _lastRadius = Camera.Radius;
        if (moving && !SelfTest.IsRunning && !Screenshots.IsRunning)
        {
            _settle ??= new DispatcherTimer(TimeSpan.FromMilliseconds(160), DispatcherPriority.Background, (_, _) => { _settle!.Stop(); InvalidateVisual(); }, Dispatcher);
            _settle.Stop();
            _settle.Start();
        }
        else moving = false;
        int step = moving ? 2 : 1;

        int bx0 = (int)Math.Max(0, Math.Floor(mid.X - r)), by0 = (int)Math.Max(0, Math.Floor(mid.Y - r));
        int bx1 = (int)Math.Min(w, Math.Ceiling(mid.X + r)), by1 = (int)Math.Min(h, Math.Ceiling(mid.Y + r));
        int bw = (bx1 - bx0 + step - 1) / step, bh = (by1 - by0 + step - 1) / step;
        if (bw <= 0 || bh <= 0) return;
        if (_imagery == null || _imagery.PixelWidth != bw || _imagery.PixelHeight != bh)
        {
            _imagery = new WriteableBitmap(bw, bh, 96, 96, PixelFormats.Pbgra32, null);
            _pixels = new int[bw * bh];
        }

        var sources = new List<TileSource>();
        if (tiles.Base != null) sources.Add(tiles.Base);
        sources.AddRange(tiles.Overlays);
        double worldWidth = 2 * Math.PI * r;
        var zooms = sources.Select(src => TileService.ZoomFor(worldWidth, src)).ToArray();
        var (e, n, v) = CountryLayer.Basis(Camera.Center);
        var buffer = _pixels;
        int missing = 0, drawn = 0;
        double cxs = mid.X, cys = mid.Y;

        System.Threading.Tasks.Parallel.For(0, bh, () => new Dictionary<long, int[]?>(), (row, _, cache) =>
        {
            double sy = by0 + (row + 0.5) * step;
            double dy = -(sy - cys) / r;
            int rowMissing = 0, rowDrawn = 0;
            for (int col = 0; col < bw; col++)
            {
                int index = row * bw + col;
                double sx = bx0 + (col + 0.5) * step;
                double dx = (sx - cxs) / r;
                double rr = dx * dx + dy * dy;
                if (rr >= 1) { buffer[index] = 0; continue; }
                double dz = Math.Sqrt(1 - rr);
                double vx = dx * e[0] + dy * n[0] + dz * v[0];
                double vy = dx * e[1] + dy * n[1] + dz * v[1];
                double vz = dx * e[2] + dy * n[2] + dz * v[2];
                double lat = Math.Asin(Math.Clamp(vz, -1, 1));
                double lon = Math.Atan2(vy, vx);
                const double maxLat = 1.4844222297453324; // 85.0511°
                double u = (lon + Math.PI) / (2 * Math.PI);
                double mv = 0.5 - Math.Log(Math.Tan(Math.PI / 4 + Math.Clamp(lat, -maxLat, maxLat) / 2)) / (2 * Math.PI);
                int color = 0;
                for (int si = 0; si < sources.Count; si++)
                {
                    int c = Sample(sources[si], si, zooms[si], u, mv, cache, ref rowMissing);
                    if (si == 0 && tiles.Base != null) { color = c; continue; }
                    if (c == 0) continue;
                    color = Over(c, color);
                }
                if (color != 0) rowDrawn++;
                buffer[index] = color;
            }
            Interlocked.Add(ref missing, rowMissing);
            Interlocked.Add(ref drawn, rowDrawn);
            return cache;
        }, _ => { });

        _imagery.WritePixels(new Int32Rect(0, 0, bw, bh), buffer, bw * 4, 0);
        dc.DrawImage(_imagery, new Rect(bx0, by0, bw * step, bh * step));
        TilesMissing = missing;
        TilesDrawn = drawn > 0 ? 1 : 0;
    }

    /// <summary>The color at Mercator (u, v) from a source, from its tile at zoom z or the nearest lower zoom in memory.</summary>
    private static int Sample(TileSource source, int si, int z, double u, double v, Dictionary<long, int[]?> cache, ref int missing)
    {
        for (int lz = z; lz >= Math.Max(0, z - 7); lz--)
        {
            int n = 1 << lz;
            double gx = u * n, gy = v * n;
            int tx = Math.Min(n - 1, (int)gx), ty = Math.Clamp((int)gy, 0, n - 1);
            long key = ((long)si << 58) | ((long)lz << 52) | ((long)tx << 26) | (uint)ty;
            if (!cache.TryGetValue(key, out var px))
            {
                var tile = lz == z ? TileService.Get(source, lz, tx, ty) : TileService.Peek(source, lz, tx, ty);
                px = tile?.Pixels;
                cache[key] = px;
                if (px == null && lz == z) missing++;
            }
            if (px == null) continue;
            int ix = Math.Clamp((int)((gx - tx) * 256), 0, 255), iy = Math.Clamp((int)((gy - ty) * 256), 0, 255);
            return px[iy * 256 + ix];
        }
        return 0;
    }

    /// <summary>Premultiplied "over": <paramref name="top"/> on <paramref name="bottom"/>.</summary>
    private static int Over(int top, int bottom)
    {
        uint t = (uint)top, b = (uint)bottom;
        uint ta = t >> 24;
        if (ta == 255 || b == 0) return top;
        uint inv = 255 - ta;
        uint ra = ta + (((b >> 24) & 255) * inv + 127) / 255;
        uint rr = ((t >> 16) & 255) + (((b >> 16) & 255) * inv + 127) / 255;
        uint rg = ((t >> 8) & 255) + (((b >> 8) & 255) * inv + 127) / 255;
        uint rb = (t & 255) + ((b & 255) * inv + 127) / 255;
        return (int)((Math.Min(ra, 255) << 24) | (Math.Min(rr, 255) << 16) | (Math.Min(rg, 255) << 8) | Math.Min(rb, 255));
    }

    private static bool Inside(Point p, double w, double h, double margin) =>
        p.X > -margin && p.Y > -margin && p.X < w + margin && p.Y < h + margin;

    /// <summary>Draws one outline clipped to the visible half of the globe. Where the outline goes behind the horizon
    /// it's cut there and joined back along the globe's edge, going the way the hidden part goes. Outlines entirely on
    /// the far side are skipped.</summary>
    private void DrawOutline(DrawingContext dc, Outline o, Brush fill, Pen pen)
    {
        var pts = o.Dense;
        int n = pts.Count;
        var v = new (double X, double Y, double Z)[n];
        int first = -1;
        for (int i = 0; i < n; i++)
        {
            v[i] = Geo.Orthographic(pts[i], Camera.Center);
            if (first < 0 && v[i].Z >= 0) first = i;
        }
        if (first < 0) return;

        var unit = ClipToFront(v, first);
        if (unit.Count < 3) return;
        var mid = Mid;
        var screen = new List<Point>(unit.Count);
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var (x, y) in unit)
        {
            var p = new Point(mid.X + x * R, mid.Y - y * R);
            screen.Add(p);
            minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
            minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y);
        }
        if (maxX < 0 || maxY < 0 || minX > ActualWidth || minY > ActualHeight) return;
        var g = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var c = g.Open())
        {
            c.BeginFigure(screen[0], true, true);
            c.PolyLineTo(screen.Skip(1).ToList(), true, true);
        }
        g.Freeze();
        dc.DrawGeometry(fill, pen, g);
        OutlinesDrawn++;
    }

    /// <summary>The visible part of a projected outline (unit-globe x, y), starting at a visible point.</summary>
    public static List<(double X, double Y)> ClipToFront((double X, double Y, double Z)[] v, int first)
    {
        int n = v.Length;
        var output = new List<(double X, double Y)>(n + 32);
        double exitAngle = 0, hintX = 0, hintY = 0;
        bool hiding = false;
        for (int k = 0; k <= n; k++)
        {
            var cur = v[(first + k) % n];
            var prev = v[(first + k - 1 + n) % n];
            if (k > 0 && prev.Z >= 0 && cur.Z < 0)
            {
                exitAngle = HorizonAngle(prev, cur);
                hiding = true;
                hintX = hintY = 0;
            }
            if (hiding && cur.Z < 0)
            {
                double m = Math.Sqrt(cur.X * cur.X + cur.Y * cur.Y);
                if (m > 1e-9) { hintX += cur.X / m; hintY += cur.Y / m; }
            }
            if (k > 0 && hiding && prev.Z < 0 && cur.Z >= 0)
            {
                double entry = HorizonAngle(prev, cur);
                double hint = Math.Atan2(hintY, hintX);
                double ccw = Mod(entry - exitAngle, 2 * Math.PI);
                double midCcw = exitAngle + ccw / 2, midCw = exitAngle - (2 * Math.PI - ccw) / 2;
                double sweep = AngleDiff(midCcw, hint) <= AngleDiff(midCw, hint) ? ccw : ccw - 2 * Math.PI;
                int steps = Math.Max(1, (int)(Math.Abs(sweep) / Geo.Rad(4)));
                for (int s = 0; s <= steps; s++)
                {
                    double a = exitAngle + sweep * s / steps;
                    output.Add((Math.Cos(a), Math.Sin(a)));
                }
                hiding = false;
            }
            if (cur.Z >= 0 && k < n) output.Add((cur.X, cur.Y));
        }
        return output;
    }

    /// <summary>Angle around the globe's edge where the edge from a (in front) to b (behind) crosses the horizon.</summary>
    private static double HorizonAngle((double X, double Y, double Z) a, (double X, double Y, double Z) b)
    {
        double t = a.Z / (a.Z - b.Z);
        double x = a.X + (b.X - a.X) * t, y = a.Y + (b.Y - a.Y) * t;
        return Math.Atan2(y, x);
    }

    private static double Mod(double a, double m) => ((a % m) + m) % m;
    private static double AngleDiff(double a, double b) => Math.Abs(Mod(a - b + Math.PI, 2 * Math.PI) - Math.PI);

    private void DrawGrid(DrawingContext dc, GeoPalette pal)
    {
        double step = R > 2500 ? 10 : R > 700 ? 15 : 30;
        var pen = new Pen(new SolidColorBrush(pal.Grid), 1);
        pen.Freeze();
        var equator = new Pen(new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xD8, 0x70)), 1.3);
        equator.Freeze();
        for (double lon = -180; lon < 180; lon += step)
            DrawLine(dc, pen, Enumerable.Range(0, 81).Select(i => new GeoPoint(lon, -80 + i * 2)));
        for (double lat = -90 + step; lat < 90; lat += step)
        {
            double l = lat;
            DrawLine(dc, Math.Abs(l) < 1e-6 ? equator : pen, Enumerable.Range(0, 181).Select(i => new GeoPoint(-180 + i * 2, l)));
        }
    }

    /// <summary>A polyline that breaks wherever it goes behind the globe.</summary>
    private void DrawLine(DrawingContext dc, Pen pen, IEnumerable<GeoPoint> points)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            bool open = false;
            foreach (var gp in points)
            {
                var (p, z) = Project(gp);
                if (z < 0) { open = false; continue; }
                if (!open) { c.BeginFigure(p, false, false); open = true; }
                else c.LineTo(p, true, true);
            }
        }
        g.Freeze();
        dc.DrawGeometry(null, pen, g);
    }

    private void DrawLabels(DrawingContext dc, GeoPalette pal, double w, double h)
    {
        // Seas and continents when the whole globe (or most of it) is in view
        if (R < 2400)
            foreach (var l in WorldData.Labels)
            {
                var (p, z) = Project(l.Point);
                if (z < 0.35 || !Inside(p, w, h, 0)) continue;
                if (l.Kind == LabelKind.Continent && R > 1300) continue;
                if (l.Kind == LabelKind.Sea && R < 650) continue;
                bool continent = l.Kind == LabelKind.Continent;
                DrawText(dc, continent ? l.Name.ToUpperInvariant() : l.Name, p, continent ? 12 : l.Kind == LabelKind.Ocean ? 13 : 11,
                    continent ? FontWeights.SemiBold : FontWeights.Normal, continent ? pal.ContinentText : pal.OceanText, pal.Halo,
                    italic: !continent, spacing: continent ? 1 : 0);
            }

        // Cities
        int maxRank = R >= 2200 ? 3 : R >= 900 ? 2 : R >= 380 ? 1 : 0;
        foreach (var c in WorldData.Cities)
        {
            if (c.Rank > maxRank) continue;
            var (p, z) = Project(c.Point);
            if (z < 0.2 || !Inside(p, w, h, 0)) continue;
            dc.DrawEllipse(pal.CityDot, new Pen(pal.Halo, 1.2), p, 2.6, 2.6);
            DrawText(dc, c.Name, new Point(p.X + 6, p.Y), c.Rank == 1 ? 12 : 11, c.Rank == 1 ? FontWeights.SemiBold : FontWeights.Normal,
                pal.CityText, pal.Halo, TextAlignment.Left);
        }
    }
}

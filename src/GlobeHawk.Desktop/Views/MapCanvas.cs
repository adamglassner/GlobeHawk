using System.Windows;
using System.Windows.Media;
using GlobeHawk.Models;
using GlobeHawk.Services;

namespace GlobeHawk.Views;

/// <summary>
/// The Maps page's flat world map in Web Mercator (the projection web maps use). It wraps around east to west, keeps
/// north up, and draws the coastline, seas, cities, place pins and a scale bar in miles and kilometers.
/// </summary>
public sealed class MapCanvas : GeoCanvas
{
    public MapCanvas(Camera camera) : base(camera) { }

    /// <summary>Width of the whole Mercator world in pixels at the current zoom.</summary>
    public double WorldWidth => 2 * Math.PI * Camera.Radius;

    /// <summary>Zoom level the way web maps count it (0 = the world in one 256-pixel tile).</summary>
    public double ZoomLevel => Math.Log2(WorldWidth / 256);

    private (double X, double Y) CenterWorld
    {
        get
        {
            var (x, y) = Geo.Mercator(Camera.Center);
            return (x * WorldWidth, y * WorldWidth);
        }
    }

    public override Point? ToScreen(GeoPoint p)
    {
        var (u, v) = Geo.Mercator(p);
        var (cx, cy) = CenterWorld;
        double W = WorldWidth;
        double x = u * W - cx;
        // Pick the copy of the world closest to the middle of the view.
        x -= Math.Round(x / W) * W;
        return new Point(ActualWidth / 2 + x, ActualHeight / 2 + v * W - cy);
    }

    public override GeoPoint? FromScreen(Point p)
    {
        var (cx, cy) = CenterWorld;
        double W = WorldWidth;
        double y = (cy + p.Y - ActualHeight / 2) / W;
        if (y < 0 || y > 1) return null;
        double x = (cx + p.X - ActualWidth / 2) / W;
        return Geo.InverseMercator(x - Math.Floor(x), y);
    }

    protected override void PanBy(double dx, double dy)
    {
        var (cx, cy) = CenterWorld;
        double W = WorldWidth;
        double x = (cx - dx) / W, y = Math.Clamp((cy - dy) / W, 0.02, 0.98);
        var c = Geo.InverseMercator(x - Math.Floor(x), y);
        Camera.Set(c, Camera.Radius);
    }

    /// <summary>The center and camera radius that fit every point into a <paramref name="width"/> × <paramref name="height"/>
    /// area. Longitudes go the short way around (California to Japan crosses the Pacific, not Europe).</summary>
    public static (GeoPoint Center, double Radius) FitView(IReadOnlyList<GeoPoint> points, double width, double height)
    {
        var lons = points.Select(p => Geo.WrapLon(p.Lon)).OrderBy(l => l).ToList();
        // The biggest empty stretch of longitude is the part of the world to leave out.
        double gap = lons[0] + 360 - lons[^1];
        double start = lons[0];
        for (int i = 1; i < lons.Count; i++)
            if (lons[i] - lons[i - 1] > gap) { gap = lons[i] - lons[i - 1]; start = lons[i]; }
        double spanLon = 360 - gap;
        double centerLon = Geo.WrapLon(start + spanLon / 2);
        double minY = points.Min(p => Geo.Mercator(p).Y), maxY = points.Max(p => Geo.Mercator(p).Y);
        double centerLat = Geo.InverseMercator(0.5, (minY + maxY) / 2).Lat;
        double world = Math.Min(width / Math.Max(1e-6, spanLon / 360), height / Math.Max(1e-6, maxY - minY));
        return (new GeoPoint(centerLon, centerLat), world / (2 * Math.PI));
    }

    /// <summary>Keeps at least the whole map height on screen when zoomed all the way out.</summary>
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        double minRadius = sizeInfo.NewSize.Height / (2 * Math.PI) * 0.9;
        if (Camera.Radius < minRadius) Camera.Set(Camera.Center, minRadius);
    }

    // ----- Geometry in 0…1 Mercator units, built once -----

    private static StreamGeometry? _land, _lakes;
    private static int _landCount, _lakeCount;

    private static StreamGeometry Build(IReadOnlyList<Outline> outlines, out int count)
    {
        var g = new StreamGeometry { FillRule = FillRule.Nonzero };
        count = 0;
        using (var c = g.Open())
            foreach (var o in outlines)
            {
                var pts = o.Points.Select(p => { var (x, y) = Geo.Mercator(p); return new Point(x, y); }).ToList();
                c.BeginFigure(pts[0], true, true);
                c.PolyLineTo(pts.Skip(1).ToList(), true, true);
                count++;
            }
        g.Freeze();
        return g;
    }

    private static StreamGeometry Land => _land ??= Build(WorldData.Land, out _landCount);
    private static StreamGeometry Lakes => _lakes ??= Build(WorldData.Lakes, out _lakeCount);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        PinHits.Clear();
        PinsDrawn = 0;
        OutlinesDrawn = 0;
        LabelsDrawn = 0;
        if (w < 1 || h < 1) return;
        var pal = Palette;
        double W = WorldWidth;
        var (cx, cy) = CenterWorld;
        double top = h / 2 - cy;

        var layer = Countries;
        var countryColors = CountryLayer.Colors(App.IsDark);
        dc.DrawRectangle(layer != null ? countryColors.Ocean : pal.Water, null, new Rect(0, 0, w, h));

        // Copies of the world side by side so it wraps.
        double firstLeft = w / 2 - cx;
        firstLeft -= Math.Ceiling(firstLeft / W) * W;
        var land = Land;
        var lakes = Lakes;
        var landFill = pal.LandByLatitude ?? pal.Land;
        var tiles = Tiles;
        TilesMissing = 0;
        TilesDrawn = 0;
        // The built-in world is the fallback under the tiles; up close (where it's too coarse to help) it's skipped.
        bool drawVector = layer != null || tiles.Base == null || W < 4_000_000 || TileService.LooksOffline;
        for (double left = firstLeft; drawVector && left < w; left += W)
        {
            dc.PushTransform(new MatrixTransform(W, 0, 0, W, left, top));
            if (layer != null) DrawCountries(dc, layer, countryColors, W, left, top, w, h);
            else
            {
                var coast = new Pen(new SolidColorBrush(pal.Coast), 1.0 / W);
                dc.DrawGeometry(landFill, coast, land);
                dc.DrawGeometry(pal.Water, coast, lakes);
                OutlinesDrawn += _landCount + _lakeCount;
            }
            dc.Pop();
        }

        if (layer == null)
        {
            if (tiles.Base != null) DrawTiles(dc, tiles.Base, W, cx, cy, w, h);
            foreach (var overlay in tiles.Overlays) DrawTiles(dc, overlay, W, cx, cy, w, h);
        }

        if (ShowLabels && (!tiles.HasLabels || TileService.LooksOffline)) DrawLabels(dc, pal, w, h);
        DrawShapes(dc, w);
        DrawMyLocation(dc);
        foreach (var place in PinsToDraw)
            if (ToScreen(place.Point) is Point p && p.X > -40 && p.Y > -10 && p.X < w + 40 && p.Y < h + 40)
                DrawPin(dc, place, p, showLabel: ZoomLevel > 5.2);

        if (ShowScaleBar) DrawScaleBar(dc, pal, w, h);
        DrawHoverLabel(dc);
    }

    /// <summary>Draws one tile layer. Tiles that aren't ready yet are filled in from a lower zoom level already in
    /// memory (blurrier, but no holes) and fetched in the background.</summary>
    private void DrawTiles(DrawingContext dc, TileSource source, double W, double cx, double cy, double w, double h)
    {
        int z = TileService.ZoomFor(W, source);
        int n = 1 << z;
        double size = W / n;
        double left = w / 2 - cx, top = h / 2 - cy;
        int x0 = (int)Math.Floor(-left / size), x1 = (int)Math.Floor((w - left) / size);
        int y0 = Math.Max(0, (int)Math.Floor(-top / size)), y1 = Math.Min(n - 1, (int)Math.Floor((h - top) / size));
        if (x1 - x0 > 64 || y1 - y0 > 64) return; // never more than a screenful
        if (source.Opacity < 1) dc.PushOpacity(source.Opacity);
        for (int ty = y0; ty <= y1; ty++)
            for (int tx = x0; tx <= x1; tx++)
            {
                var rect = new Rect(left + tx * size, top + ty * size, size + 0.6, size + 0.6);
                var tile = TileService.Get(source, z, tx, ty);
                if (tile != null)
                {
                    dc.DrawImage(tile.Image, rect);
                    TilesDrawn++;
                    continue;
                }
                TilesMissing++;
                for (int k = 1; k <= 6 && z - k >= 0; k++)
                {
                    int f = 1 << k;
                    int px = (int)Math.Floor((double)tx / f), py = ty / f;
                    var parent = TileService.Peek(source, z - k, px, py);
                    if (parent == null) continue;
                    dc.PushClip(new RectangleGeometry(rect));
                    dc.DrawImage(parent.Image, new Rect(left + px * size * f, top + py * size * f, size * f + 0.6, size * f + 0.6));
                    dc.Pop();
                    break;
                }
            }
        if (source.Opacity < 1) dc.Pop();
    }

    /// <summary>False hides the scale bar (World holidays, where the map is about countries, not distances).</summary>
    public bool ShowScaleBar { get; set; } = true;

    /// <summary>World holidays: every country as its own shape (already in Mercator units under the transform).</summary>
    private void DrawCountries(DrawingContext dc, CountryLayer layer, CountryLayer.Palette colors, double W, double left, double top, double w, double h)
    {
        var pen = new Pen(new SolidColorBrush(colors.Stroke), 0.8 / W) { LineJoin = PenLineJoin.Round };
        var selectedPen = new Pen(new SolidColorBrush(colors.SelectedStroke), 1.6 / W) { LineJoin = PenLineJoin.Round };
        // The part of the 0…1 world that's on screen for this copy, to skip what's off screen.
        double x0 = -left / W, x1 = (w - left) / W, y0 = -top / W, y1 = (h - top) / W;
        foreach (var c in HolidayData.Countries.OrderBy(x => x == layer.Selected))
        {
            var g = CountryLayer.MercatorGeometry(c);
            var b = g.Bounds;
            if (b.IsEmpty || b.Right < x0 || b.Left > x1 || b.Bottom < y0 || b.Top > y1) continue;
            bool shown = layer.IsShown(c);
            var fill = c == layer.Selected ? colors.Selected : c == layer.Hover && shown ? colors.Hover : colors.Land;
            if (!shown) dc.PushOpacity(colors.DimOpacity);
            dc.DrawGeometry(fill, c == layer.Selected ? selectedPen : pen, g);
            if (!shown) dc.Pop();
            OutlinesDrawn++;
        }
    }

    private void DrawLabels(DrawingContext dc, GeoPalette pal, double w, double h)
    {
        double z = ZoomLevel;
        foreach (var l in WorldData.Labels)
        {
            bool show = l.Kind switch
            {
                LabelKind.Ocean => z < 5.5,
                LabelKind.Continent => z < 4,
                _ => z >= 2.6 && z < 6.5,
            };
            if (!show || ToScreen(l.Point) is not Point p || p.X < 0 || p.X > w || p.Y < 0 || p.Y > h) continue;
            bool continent = l.Kind == LabelKind.Continent;
            DrawText(dc, continent ? l.Name.ToUpperInvariant() : l.Name, p, continent ? 12.5 : l.Kind == LabelKind.Ocean ? 14 : 11.5,
                continent ? FontWeights.SemiBold : FontWeights.Normal, continent ? pal.ContinentText : pal.OceanText, pal.Halo,
                italic: !continent, spacing: continent ? 1 : 0);
        }

        int maxRank = z >= 4.6 ? 3 : z >= 3.4 ? 2 : z >= 2.2 ? 1 : 0;
        var dotPen = new Pen(pal.Halo, 1.2);
        foreach (var c in WorldData.Cities)
        {
            if (c.Rank > maxRank || ToScreen(c.Point) is not Point p || p.X < -60 || p.X > w + 60 || p.Y < -20 || p.Y > h + 20) continue;
            dc.DrawEllipse(pal.CityDot, dotPen, p, 3, 3);
            DrawText(dc, c.Name, new Point(p.X + 7, p.Y), c.Rank == 1 ? 12.5 : 11.5, c.Rank == 1 ? FontWeights.SemiBold : FontWeights.Normal,
                pal.CityText, pal.Halo, TextAlignment.Left);
        }
    }

    /// <summary>Scale bar for the middle of the map: miles on top, kilometers under it.</summary>
    private void DrawScaleBar(DrawingContext dc, GeoPalette pal, double w, double h)
    {
        double mpp = Camera.MetersPerPixel;
        if (mpp <= 0) return;
        const double maxPx = 110;
        double miles = Geo.NiceNumber(maxPx * mpp / Geo.MetersPerMile);
        double km = Geo.NiceNumber(maxPx * mpp / 1000);
        double miPx = miles * Geo.MetersPerMile / mpp, kmPx = km * 1000 / mpp;
        double right = w - 76, y = h - 46;
        var pen = new Pen(pal.CityText, 1.6);
        var x0 = right - Math.Max(miPx, kmPx);
        dc.DrawRoundedRectangle(pal.Halo, null, new Rect(x0 - 8, y - 24, Math.Max(miPx, kmPx) + 58, 46), 6, 6);
        dc.DrawLine(pen, new Point(x0, y), new Point(x0 + Math.Max(miPx, kmPx), y));
        dc.DrawLine(pen, new Point(x0, y - 6), new Point(x0, y + 6));
        dc.DrawLine(pen, new Point(x0 + miPx, y - 6), new Point(x0 + miPx, y));
        dc.DrawLine(pen, new Point(x0 + kmPx, y), new Point(x0 + kmPx, y + 6));
        DrawText(dc, $"{miles:#,0.##} mi", new Point(x0 + miPx + 4, y - 9), 11, FontWeights.SemiBold, pal.CityText, pal.Halo, TextAlignment.Left);
        DrawText(dc, $"{km:#,0.##} km", new Point(x0 + kmPx + 4, y + 9), 11, FontWeights.SemiBold, pal.CityText, pal.Halo, TextAlignment.Left);
    }
}

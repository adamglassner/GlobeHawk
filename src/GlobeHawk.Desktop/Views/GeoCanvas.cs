using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using GlobeHawk.Models;
using GlobeHawk.Services;

namespace GlobeHawk.Views;

/// <summary>
/// What the globe (<see cref="GlobeCanvas"/>) and the flat map (<see cref="MapCanvas"/>) share: the camera, dragging to
/// pan, the mouse wheel to zoom at the pointer, double-click to zoom in, smooth fly-to flights, place pins you can click
/// and halo text. Subclasses only project points and draw the world.
/// </summary>
public abstract class GeoCanvas : FrameworkElement
{
    protected GeoCanvas(Camera camera)
    {
        Camera = camera;
        ClipToBounds = true;
        Focusable = true;
        FocusVisualStyle = null;
        Cursor = Cursors.Hand;
        Loaded += (_, _) => { App.ThemeChanged += OnThemeChanged; TileService.TilesArrived += OnTilesArrived; MyLocation.Changed += InvalidateVisual; Library.Changed += InvalidateVisual; };
        Unloaded += (_, _) => { StopFlight(); App.ThemeChanged -= OnThemeChanged; TileService.TilesArrived -= OnTilesArrived; MyLocation.Changed -= InvalidateVisual; Library.Changed -= InvalidateVisual; };
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);
    }

    private void OnTilesArrived() { if (IsVisible && TilesMissing > 0) InvalidateVisual(); }

    /// <summary>The map tiles this canvas draws (none for World holidays, which has its own country map).</summary>
    public TileLayers Tiles => Countries != null ? TileLayers.None : TileLayers.For(WorldStyle);

    /// <summary>Credits for the tiles on screen.</summary>
    public string Attribution => Tiles.Attribution;

    /// <summary>Tiles that weren't ready in the last frame (still downloading or unavailable).</summary>
    public int TilesMissing { get; protected set; }
    /// <summary>Tiles drawn in the last frame.</summary>
    public int TilesDrawn { get; protected set; }

    private void OnThemeChanged(object? sender, EventArgs e) => Redraw();

    public Camera Camera { get; }

    private MapStyle _style = MapStyle.Default;
    public MapStyle WorldStyle { get => _style; set { _style = value; Redraw(); } }

    private bool _showLabels = true;
    public bool ShowLabels { get => _showLabels; set { _showLabels = value; Redraw(); } }

    private CountryLayer? _countries;
    /// <summary>Country borders to draw (World holidays) instead of the simplified coastline, or null.</summary>
    public CountryLayer? Countries { get => _countries; set { _countries = value; Redraw(); } }

    /// <summary>A shown country was clicked (World holidays).</summary>
    public event Action<HolidayCountry>? CountryClicked;
    /// <summary>Where the mouse is, for the hover label.</summary>
    protected Point? HoverPoint;

    /// <summary>The pins to draw this frame: every pin plus the selected place (a search result, for example),
    /// with the selected one last so it's on top.</summary>
    protected IEnumerable<Place> PinsToDraw
    {
        get
        {
            IEnumerable<Place> pins = Pins;
            if (ShowLabeledPlaces && Countries == null)
                pins = Library.LabelPlaces.Where(l => l.Id != Selected?.Id && !Pins.Any(p => p.Id == l.Id)).Concat(pins);
            if (Selected != null && !pins.Contains(Selected)) pins = pins.Append(Selected);
            return pins.OrderBy(x => x == Selected).ToList();
        }
    }

    /// <summary>Also draw your Home, Work and labeled places (off for small preview maps).</summary>
    public bool ShowLabeledPlaces { get; set; } = true;

    /// <summary>Lines and shapes drawn on the world (routes, measurements), under the pins.</summary>
    public List<GeoShape> Shapes { get; } = new();

    /// <summary>When on, a click adds a point (<see cref="MapClicked"/>) instead of selecting a pin.</summary>
    public bool MeasureMode
    {
        get => _measureMode;
        set { _measureMode = value; Cursor = value ? Cursors.Cross : Cursors.Arrow; }
    }
    private bool _measureMode;

    /// <summary>A click (not a drag) on the world while <see cref="MeasureMode"/> is on.</summary>
    public event Action<GeoPoint>? MapClicked;

    /// <summary>Draws <see cref="Shapes"/>: each segment follows the great circle, breaking where it goes behind
    /// the globe or wraps around the map's edge.</summary>
    protected void DrawShapes(DrawingContext dc, double w)
    {
        foreach (var shape in Shapes.ToList())
        {
            var pts = shape.Points;
            if (pts.Count == 0) continue;
            var runs = new List<List<Point>>();
            List<Point>? run = null;
            Point? prev = null;
            void Add(GeoPoint g)
            {
                var sp = ToScreen(g);
                if (sp is not Point p || (prev is Point q && Math.Abs(p.X - q.X) > w / 2)) { run = null; prev = sp; if (sp is Point p2) { run = [p2]; runs.Add(run); } return; }
                if (run == null) { run = []; runs.Add(run); }
                run.Add(p);
                prev = p;
            }
            int count = shape.Closed ? pts.Count + 1 : pts.Count;
            for (int i = 0; i < count; i++)
            {
                var g = pts[i % pts.Count];
                if (i > 0)
                {
                    var a = pts[(i - 1) % pts.Count];
                    int steps = Math.Clamp((int)(Geo.Distance(a, g) / 50_000), 0, 96);
                    for (int k = 1; k < steps; k++) Add(Geo.Interpolate(a, g, k / (double)steps));
                }
                Add(g);
            }
            var color = GeoPalette.C(shape.Color);
            if (shape.Closed && shape.Fill && runs.Count == 1 && runs[0].Count > 2)
            {
                var fill = new StreamGeometry();
                using (var c = fill.Open()) { c.BeginFigure(runs[0][0], true, true); c.PolyLineTo(runs[0].Skip(1).ToList(), true, true); }
                fill.Freeze();
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x40, color.R, color.G, color.B)), null, fill);
            }
            var geo = new StreamGeometry();
            using (var c = geo.Open())
                foreach (var r in runs.Where(r => r.Count > 1)) { c.BeginFigure(r[0], false, false); c.PolyLineTo(r.Skip(1).ToList(), true, true); }
            geo.Freeze();
            var halo = new Pen(new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF)), shape.Width + 3) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var pen = new Pen(new SolidColorBrush(color), shape.Width) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (shape.Dashed) pen.DashStyle = new DashStyle([1.5, 1.5], 0);
            if (shape.Halo) dc.DrawGeometry(null, halo, geo);
            dc.DrawGeometry(null, pen, geo);
            if (shape.Dots)
                foreach (var g in pts)
                    if (ToScreen(g) is Point p)
                        dc.DrawEllipse(Brushes.White, new Pen(new SolidColorBrush(color), 2.5), p, 5, 5);
        }
    }

    /// <summary>The blue "you are here" dot (and how sure it is) after My location.</summary>
    protected void DrawMyLocation(DrawingContext dc)
    {
        if (MyLocation.Last is not { } fix || ToScreen(fix.Point) is not Point p) return;
        double r = fix.AccuracyMeters / Camera.MetersPerPixel;
        var blue = Color.FromRgb(0x1A, 0x73, 0xE8);
        if (r > 10 && r < 4000) dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x30, blue.R, blue.G, blue.B)), new Pen(new SolidColorBrush(Color.FromArgb(0x70, blue.R, blue.G, blue.B)), 1), p, r, r);
        dc.DrawEllipse(Brushes.White, null, p, 10, 10);
        dc.DrawEllipse(new SolidColorBrush(blue), null, p, 7, 7);
    }

    /// <summary>Places drawn as pins.</summary>
    public IReadOnlyList<Place> Pins { get; set; } = SamplePlaces.All;

    private Place? _selected;
    public Place? Selected
    {
        get => _selected;
        set { if (_selected == value) return; _selected = value; SelectionChanged?.Invoke(value); Redraw(); }
    }

    /// <summary>Raised when the selected place changes (clicking a pin, an empty spot or code).</summary>
    public event Action<Place?>? SelectionChanged;
    /// <summary>The point under the mouse, or null off the world.</summary>
    public event Action<GeoPoint?>? PointerMoved;
    /// <summary>The camera moved or zoomed.</summary>
    public event Action? ViewChanged;

    /// <summary>Pins drawn in the last frame (self-test).</summary>
    public int PinsDrawn { get; protected set; }
    /// <summary>Outlines (land and lakes) drawn in the last frame (self-test).</summary>
    public int OutlinesDrawn { get; protected set; }
    public int LabelsDrawn { get; protected set; }

    /// <summary>Screen position of a point, or null if it's hidden (far side of the globe).</summary>
    public abstract Point? ToScreen(GeoPoint p);
    /// <summary>The point at a screen position, or null if that's off the world (space around the globe).</summary>
    public abstract GeoPoint? FromScreen(Point p);
    /// <summary>Moves the view by a drag of (dx, dy) pixels.</summary>
    protected abstract void PanBy(double dx, double dy);

    /// <summary>Moves the view so <paramref name="g"/> is at <paramref name="screen"/>. The flat map gets there in one
    /// step; the globe refines a few times because turning a sphere isn't linear.</summary>
    protected virtual void KeepUnder(GeoPoint g, Point screen)
    {
        for (int i = 0; i < 8; i++)
        {
            if (ToScreen(g) is not Point now) return;
            var d = screen - now;
            if (d.Length < 0.25) return;
            PanBy(d.X, d.Y);
        }
    }

    protected GeoPalette Palette => GeoPalette.For(WorldStyle, App.IsDark);

    /// <summary>Redraws and tells the page the view may have changed (after a layer or style change).</summary>
    public void Refresh() => Redraw();

    protected void Redraw()
    {
        InvalidateVisual();
        ViewChanged?.Invoke();
    }

    // ----- Zooming -----

    public void ZoomBy(double factor, Point? at = null)
    {
        StopFlight();
        var anchor = at ?? new Point(ActualWidth / 2, ActualHeight / 2);
        var before = FromScreen(anchor);
        Camera.Set(Camera.Center, Camera.Radius * factor);
        // Keep the point under the pointer where it was.
        if (before is GeoPoint g) KeepUnder(g, anchor);
        Redraw();
    }

    // ----- Flying -----

    private GeoPoint _flyFrom, _flyTo;
    private double _r0, _r1, _rMid, _flyMs;
    private DateTime _flyStart;
    private Action? _flyDone;
    private bool _flying;

    public bool IsFlying => _flying;

    /// <summary>Flies smoothly to <paramref name="target"/> at camera radius <paramref name="radius"/>, pulling back
    /// mid-flight for long trips. Instant during the self-test and screenshots.</summary>
    public void FlyTo(GeoPoint target, double radius, Action? done = null)
    {
        StopFlight();
        radius = Math.Clamp(radius, Camera.MinRadius, Camera.MaxRadius);
        if (SelfTest.IsRunning || Screenshots.IsRunning || !IsLoaded)
        {
            Camera.Set(target, radius);
            Redraw();
            done?.Invoke();
            return;
        }
        _flyFrom = Camera.Center;
        _flyTo = target;
        _r0 = Camera.Radius;
        _r1 = radius;
        double angle = Geo.Distance(_flyFrom, _flyTo) / Geo.EarthRadiusMeters; // 0…π
        double pullBack = 420 / (angle / Math.PI + 0.15);
        _rMid = Math.Min(Math.Min(_r0, _r1), pullBack);
        if (_rMid >= Math.Min(_r0, _r1)) _rMid = Math.Sqrt(_r0 * _r1);
        _flyMs = 1300 + 1500 * angle / Math.PI + 260 * Math.Abs(Math.Log(_r1 / _r0)) / 3;
        _flyStart = DateTime.Now;
        _flyDone = done;
        _flying = true;
        CompositionTarget.Rendering += OnFlightFrame;
    }

    public void StopFlight()
    {
        if (!_flying) return;
        _flying = false;
        CompositionTarget.Rendering -= OnFlightFrame;
        _flyDone = null;
    }

    private void OnFlightFrame(object? sender, EventArgs e)
    {
        double t = Math.Min(1, (DateTime.Now - _flyStart).TotalMilliseconds / _flyMs);
        double k = t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2; // ease in-out cubic
        var c = Geo.Interpolate(_flyFrom, _flyTo, k);
        double l0 = Math.Log(_r0), lm = Math.Log(_rMid), l1 = Math.Log(_r1);
        double logR = (1 - k) * (1 - k) * l0 + 2 * k * (1 - k) * lm + k * k * l1;
        Camera.Set(c, Math.Exp(logR));
        Redraw();
        if (t >= 1)
        {
            var done = _flyDone;
            StopFlight();
            done?.Invoke();
        }
    }

    /// <summary>Flies to a place and selects it.</summary>
    public void FlyTo(Place place, Action? done = null)
    {
        Selected = place;
        FlyTo(place.Point, place.ViewRadius, done);
    }

    // ----- Mouse -----

    private Point _down, _last;
    private bool _dragging, _pressed;
    private GeoPoint? _grab;

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        if (e.ClickCount == 2)
        {
            if (FromScreen(e.GetPosition(this)) is GeoPoint g) FlyTo(g, Camera.Radius * 2.5);
            e.Handled = true;
            return;
        }
        StopFlight();
        _down = _last = e.GetPosition(this);
        _grab = FromScreen(_down);
        _pressed = true;
        _dragging = false;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.GetPosition(this);
        PointerMoved?.Invoke(FromScreen(p));
        if (!_pressed)
        {
            if (Countries != null)
            {
                var hover = FromScreen(p) is GeoPoint g0 ? Countries.HitTest(g0) : null;
                HoverPoint = p;
                if (hover != Countries.Hover || hover != null) { Countries.Hover = hover; InvalidateVisual(); }
                Cursor = hover != null ? Cursors.Hand : Cursors.Arrow;
                return;
            }
            Cursor = MeasureMode ? Cursors.Cross : HitPin(p) != null ? Cursors.Hand : Cursors.Arrow;
            return;
        }
        if (!_dragging && (p - _down).Length > 4) { _dragging = true; Cursor = Cursors.SizeAll; }
        if (_dragging)
        {
            // The spot you grabbed follows the pointer; off the edge of the globe it falls back to a plain pan.
            var under = FromScreen(p);
            if (under == null) { _grab = null; PanBy(p.X - _last.X, p.Y - _last.Y); }
            else if (_grab is GeoPoint g) KeepUnder(g, p);
            else _grab = under;
            _last = p;
            Redraw();
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_pressed) return;
        _pressed = false;
        ReleaseMouseCapture();
        Cursor = MeasureMode ? Cursors.Cross : Cursors.Arrow;
        if (!_dragging)
        {
            if (Countries != null)
            {
                var at = e.GetPosition(this);
                if (FromScreen(at) is GeoPoint g && Countries.HitTest(g) is HolidayCountry country) CountryClicked?.Invoke(country);
            }
            else if (MeasureMode)
            {
                if (FromScreen(e.GetPosition(this)) is GeoPoint g) MapClicked?.Invoke(g);
            }
            else Selected = HitPin(e.GetPosition(this));
        }
        _dragging = false;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        PointerMoved?.Invoke(null);
        if (Countries?.Hover != null) { Countries.Hover = null; InvalidateVisual(); }
    }

    /// <summary>Right-click: What's here?, copy the coordinates, center or zoom in there.</summary>
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        if (Countries != null || FromScreen(e.GetPosition(this)) is not GeoPoint at) return;
        e.Handled = true;
        var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = this };
        void Add(string header, Action action)
        {
            var item = new System.Windows.Controls.MenuItem { Header = header };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Add("What's here?", async () => await WhatsHereAsync(at));
        var label = new System.Windows.Controls.MenuItem { Header = "Label this spot" };
        void Sub(string header, Action action)
        {
            var item = new System.Windows.Controls.MenuItem { Header = header };
            item.Click += (_, _) => action();
            label.Items.Add(item);
        }
        Sub(Library.Home == null ? "Set as Home" : "Move Home here", async () => await LabelSpotAsync(PlaceLabelKind.Home, "Home", at));
        Sub(Library.Work == null ? "Set as Work" : "Move Work here", async () => await LabelSpotAsync(PlaceLabelKind.Work, "Work", at));
        Sub("Give it a name… (Parents' house, Gym…)", async () =>
        {
            if (ShareUi.Ask("Label this spot", "What do you call this place?", "", "Save") is { Length: > 0 } name)
                await LabelSpotAsync(PlaceLabelKind.Custom, name, at);
        });
        menu.Items.Add(label);
        Add($"Copy {Geo.FormatCoordinates(at, 5)}", () =>
        {
            try { Clipboard.SetText(Geo.FormatCoordinates(at, 5)); Toaster.Show("Coordinates copied."); }
            catch { Toaster.Show("Couldn't copy right now. Try again."); }
        });
        menu.Items.Add(new System.Windows.Controls.Separator());
        Add("Center here", () => FlyTo(at, Camera.Radius));
        Add("Zoom in here", () => FlyTo(at, Camera.Radius * 4));
        MenuBuilding?.Invoke(menu, at);
        menu.IsOpen = true;
    }

    /// <summary>Lets a page add its own items (Directions from/to here…) to the right-click menu.</summary>
    public event Action<System.Windows.Controls.ContextMenu, GeoPoint>? MenuBuilding;

    /// <summary>Labels a point (looking up its address), then selects it.</summary>
    public async Task<LabeledPlace> LabelSpotAsync(PlaceLabelKind kind, string name, GeoPoint at)
    {
        var here = await GeoSearch.WhatsHereAsync(at, 18);
        string address = here == null ? "" : here.Kind is PlaceKind.Address ? here.Name + (here.Area.Length > 0 ? ", " + here.Area : "") : here.Area.Length > 0 ? here.Area : here.Name;
        var l = Library.SetLabel(kind, name, at, address);
        Toaster.Show($"Saved {l.Label}{(address.Length > 0 ? ": " + address : "")}.");
        Selected = l.AsPlace();
        return l;
    }

    /// <summary>Looks up what's at a point and selects it (a pin and its card).</summary>
    public async Task WhatsHereAsync(GeoPoint at)
    {
        int detail = (int)Math.Round(Math.Log2(Math.Max(256, 2 * Math.PI * Camera.Radius) / 256)) + 1;
        Toaster.Show("Looking up what's here…");
        var place = await GeoSearch.WhatsHereAsync(at, detail);
        if (place == null)
        {
            Toaster.Show(GeoSearch.Offline ? "Looking up places needs the internet." : "Couldn't find anything here. Check your internet connection, or try another spot.");
            return;
        }
        Selected = place;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        ZoomBy(Math.Pow(1.25, e.Delta / 120.0), e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        const double step = 80;
        switch (e.Key)
        {
            case Key.Left: PanBy(step, 0); Redraw(); e.Handled = true; break;
            case Key.Right: PanBy(-step, 0); Redraw(); e.Handled = true; break;
            case Key.Up: PanBy(0, step); Redraw(); e.Handled = true; break;
            case Key.Down: PanBy(0, -step); Redraw(); e.Handled = true; break;
            case Key.OemPlus: case Key.Add: ZoomBy(1.5); e.Handled = true; break;
            case Key.OemMinus: case Key.Subtract: ZoomBy(1 / 1.5); e.Handled = true; break;
            case Key.Escape: Selected = null; e.Handled = true; break;
        }
    }

    // ----- Hit testing -----

    /// <summary>Where each pin was drawn last frame (pin tip), for clicks.</summary>
    protected readonly List<(Place Place, Point Tip)> PinHits = [];

    public Place? HitPin(Point p)
    {
        // Topmost first: the selected pin, then later pins (drawn on top).
        foreach (var (place, tip) in PinHits.AsEnumerable().Reverse().OrderByDescending(h => h.Place == Selected))
        {
            var head = new Point(tip.X, tip.Y - 18);
            if ((p - head).Length <= 13 || (Math.Abs(p.X - tip.X) < 6 && p.Y <= tip.Y && p.Y > tip.Y - 18)) return place;
        }
        return null;
    }

    // ----- Drawing helpers -----

    private static readonly Brush PinShadow = GeoPalette.B("#40000000");
    private static readonly Pen PinOutline = new(GeoPalette.B("#FFFFFF"), 1.6);
    private static readonly Pen SelectedRing = new(GeoPalette.B("#FFFFFF"), 3);

    static GeoCanvas()
    {
        PinOutline.Freeze();
        SelectedRing.Freeze();
    }

    /// <summary>A teardrop map pin with its tip on <paramref name="tip"/>.</summary>
    protected void DrawPin(DrawingContext dc, Place place, Point tip, bool showLabel)
    {
        bool sel = place == Selected;
        double s = sel ? 1.3 : 1.0;
        double r = 9 * s;
        var head = new Point(tip.X, tip.Y - 18 * s);
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(tip, true, true);
            c.LineTo(new Point(head.X - r * 0.82, head.Y + r * 0.58), true, true);
            c.ArcTo(new Point(head.X + r * 0.82, head.Y + r * 0.58), new Size(r, r), 0, true, SweepDirection.Clockwise, true, true);
        }
        g.Freeze();
        dc.DrawEllipse(PinShadow, null, new Point(tip.X, tip.Y + 1), 5 * s, 2 * s);
        dc.DrawGeometry(GeoPalette.B(place.Color), PinOutline, g);
        dc.DrawEllipse(Brushes.White, null, head, 3.4 * s, 3.4 * s);
        if (sel) dc.DrawEllipse(null, new Pen(GeoPalette.B(place.Color), 2), tip, 12, 5);
        PinHits.Add((place, tip));
        PinsDrawn++;
        if (showLabel || sel)
            DrawText(dc, place.Name, new Point(head.X + r + 5, head.Y), 12.5, sel ? FontWeights.Bold : FontWeights.SemiBold,
                Palette.CityText, Palette.Halo, TextAlignment.Left);
    }

    protected double Dip => VisualTreeHelper.GetDpi(this).PixelsPerDip;

    /// <summary>The hovered country's name in a small label next to the mouse.</summary>
    protected void DrawHoverLabel(DrawingContext dc)
    {
        if (Countries?.Hover is not HolidayCountry c || HoverPoint is not Point p || _pressed) return;
        var ft = new FormattedText(c.Name, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(BaseFace.FontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 12.5, Brushes.White, Dip);
        double x = Math.Min(p.X + 14, ActualWidth - ft.Width - 18), y = Math.Max(4, p.Y - 34);
        dc.DrawRoundedRectangle(GeoPalette.B("#E6101815"), null, new Rect(x, y, ft.Width + 16, ft.Height + 8), 7, 7);
        dc.DrawText(ft, new Point(x + 8, y + 4));
    }

    private static readonly Typeface BaseFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    /// <summary>Text with a soft halo so it reads on any background. <paramref name="at"/> is the left/center of
    /// the text's vertical middle, depending on <paramref name="align"/>.</summary>
    protected void DrawText(DrawingContext dc, string text, Point at, double size, FontWeight weight, Brush fill, Brush halo,
        TextAlignment align = TextAlignment.Center, bool italic = false, double spacing = 0)
    {
        var face = new Typeface(BaseFace.FontFamily, italic ? FontStyles.Italic : FontStyles.Normal, weight, FontStretches.Normal);
        string shown = spacing > 0 ? string.Join(" ", text.ToCharArray()) : text;
        var ft = new FormattedText(shown, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, fill, Dip);
        double x = align switch
        {
            TextAlignment.Center => at.X - ft.Width / 2,
            TextAlignment.Right => at.X - ft.Width,
            _ => at.X,
        };
        var origin = new Point(x, at.Y - ft.Height / 2);
        var geo = ft.BuildGeometry(origin);
        dc.DrawGeometry(null, new Pen(halo, 3) { LineJoin = PenLineJoin.Round }, geo);
        dc.DrawGeometry(fill, null, geo);
        LabelsDrawn++;
    }
}

/// <summary>A line or shape on the world: a route, a measurement.</summary>
public sealed class GeoShape
{
    public List<GeoPoint> Points { get; init; } = [];
    public string Color { get; init; } = "#1A73E8";
    public double Width { get; init; } = 5;
    public bool Closed { get; init; }
    public bool Fill { get; init; }
    public bool Dashed { get; init; }
    public bool Dots { get; init; }
    public bool Halo { get; init; } = true;
}

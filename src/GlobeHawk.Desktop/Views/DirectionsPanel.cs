using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GlobeHawk.Models;
using GlobeHawk.Services;

namespace GlobeHawk.Views;

/// <summary>
/// Maps' Directions panel: Drive, Walk, Bike, Transit or Fly between a start, a destination and any stops. Shows
/// up to three routes with time, distance and arrival, draws them on the map, lists every turn (click one to go
/// there) and can fly the route on Earth.
/// </summary>
public sealed class DirectionsPanel : UserControl
{
    /// <summary>The route shown in Directions, so Earth can draw it too.</summary>
    public static List<GeoShape> ActiveShapes { get; } = new();

    private sealed class Stop
    {
        public string Name = "";
        public GeoPoint? Point;
        public PlaceUi.SearchField? Field;
    }

    private readonly MapCanvas _map;
    private readonly StackPanel _stopsHost = new();
    private readonly StackPanel _results = new();
    private readonly WrapPanel _quick = new() { Margin = new Thickness(0, -6, 0, 12) };
    private readonly List<Stop> _stops = [new(), new()];
    private readonly Dictionary<TravelMode, RadioButton> _modeButtons = new();
    private List<Route> _routes = [];
    private int _chosen;
    private CancellationTokenSource? _cts;

    public TravelMode Mode { get; private set; } = TravelMode.Drive;
    public IReadOnlyList<Route> Routes => _routes;
    public int Chosen => _chosen;
    public string Message { get; private set; } = "";
    public Task? Pending { get; private set; }

    public DirectionsPanel(MapCanvas map, Action back)
    {
        _map = map;
        if (Enum.TryParse<TravelMode>(App.Settings.TravelMode, out var m)) Mode = m;
        var root = new StackPanel();
        root.Children.Add(BackLink("Maps", back));
        root.Children.Add(new TextBlock { Text = "Directions", FontSize = 19, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 10) }.Also(t => { t.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont"); t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text"); }));

        var modes = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        foreach (var (mode, glyph, label) in new[] { (TravelMode.Drive, Ic.Car, "Drive"), (TravelMode.Walk, Ic.Walk, "Walk"), (TravelMode.Bike, Ic.Bicycle, "Bike"), (TravelMode.Transit, Ic.Bus, "Transit"), (TravelMode.Fly, Ic.Airplane, "Fly") })
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Ui.Icon(glyph, 14).Also(i => i.Margin = new Thickness(0, 0, 6, 0)));
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            var rb = new RadioButton { Style = Ui.S("ChipRadio"), Content = row, GroupName = "TravelMode" + GetHashCode(), IsChecked = mode == Mode, ToolTip = label };
            System.Windows.Automation.AutomationProperties.SetName(rb, label);
            var md = mode;
            rb.Checked += (_, _) => SetMode(md);
            _modeButtons[mode] = rb;
            modes.Children.Add(rb);
        }
        root.Children.Add(modes);
        root.Children.Add(_stopsHost);

        var tools = new WrapPanel { Margin = new Thickness(0, 6, 0, 12) };
        tools.Children.Add(SmallButton(Ic.Add, "Add stop", () => { _stops.Insert(_stops.Count - 1, new Stop()); BuildStops(); _stops[^2].Field?.Focus(); }));
        tools.Children.Add(SmallButton(Ic.Swap, "Reverse", () => { _stops.Reverse(); BuildStops(); _ = Compute(); }));
        tools.Children.Add(SmallButton(Ic.MyLocation, "From my location", async () => await FromMyLocation()));
        root.Children.Add(tools);
        root.Children.Add(_quick);
        root.Children.Add(_results);
        Content = root;
        BuildStops();
        ShowMessage("Choose where you're starting and where you're going: search for a place or an address, or right-click the map.");
        Unloaded += (_, _) => _cts?.Cancel();
    }

    internal static Button BackLink(string text, Action back)
    {
        var b = new Button { Style = Ui.S("LinkButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-8, 0, 0, 8) };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Ui.Icon(Ic.ChevronLeft, 12, "Brush.Accent").Also(i => i.Margin = new Thickness(0, 0, 6, 0)));
        row.Children.Add(new TextBlock { Text = text });
        b.Content = row;
        b.Click += (_, _) => back();
        return b;
    }

    internal static Button SmallButton(string glyph, string label, Action click)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Ui.Icon(glyph, 13, "Brush.Accent").Also(i => i.Margin = new Thickness(0, 0, 6, 0)));
        row.Children.Add(new TextBlock { Text = label, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center });
        var b = new Button { Style = Ui.S("GhostButton"), Content = row, Padding = new Thickness(10, 4, 12, 4), MinHeight = 30, Margin = new Thickness(0, 0, 6, 6) };
        System.Windows.Automation.AutomationProperties.SetName(b, label);
        b.Click += (_, _) => click();
        return b;
    }

    private void BuildQuick()
    {
        _quick.Children.Clear();
        foreach (var l in Library.SortedLabels)
        {
            var label = l;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Ui.Icon(l.Glyph, 12, "Brush.Accent").Also(i => i.Margin = new Thickness(0, 0, 5, 0)));
            row.Children.Add(new TextBlock { Text = l.Label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
            var b = new Button { Style = Ui.S("GhostButton"), Content = row, Padding = new Thickness(9, 3, 10, 3), MinHeight = 26, Margin = new Thickness(0, 0, 6, 6), ToolTip = $"Use {l.Label} as a stop" };
            System.Windows.Automation.AutomationProperties.SetName(b, l.Label);
            b.Click += (_, _) => UseLabel(label);
            _quick.Children.Add(b);
        }
        _quick.Visibility = _quick.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Puts a labeled place in the trip: as the destination if that's empty (or the start is set),
    /// otherwise as the starting point.</summary>
    public Task UseLabel(LabeledPlace l)
    {
        int index = _stops[^1].Point == null || _stops[0].Point != null ? _stops.Count - 1 : 0;
        if (_stops[^1].Point == null && _stops[0].Point == null) index = _stops.Count - 1;
        _stops[index].Name = l.Label;
        _stops[index].Point = l.Point;
        BuildStops();
        return Pending = Compute();
    }

    private void BuildStops()
    {
        BuildQuick();
        _stopsHost.Children.Clear();
        for (int i = 0; i < _stops.Count; i++)
        {
            var stop = _stops[i];
            bool first = i == 0, last = i == _stops.Count - 1;
            string label = first ? "Starting point" : last ? "Destination" : $"Stop {i}";
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var dot = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, Background = GeoPalette.B(last ? "#E0464E" : first ? "#1A73E8" : "#5F6368") };
            dot.Child = new TextBlock { Text = first ? "A" : last ? ((char)('A' + i)).ToString() : ((char)('A' + i)).ToString(), Foreground = Brushes.White, FontSize = 11, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(dot, Dock.Left);
            row.Children.Add(dot);
            if (_stops.Count > 2)
            {
                var remove = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(6), Margin = new Thickness(4, 0, 0, 0), Content = Ui.Icon(Ic.Dismiss, 11), ToolTip = "Remove this stop", VerticalAlignment = VerticalAlignment.Center };
                var s = stop;
                remove.Click += (_, _) => { _stops.Remove(s); BuildStops(); _ = Compute(); };
                DockPanel.SetDock(remove, Dock.Right);
                row.Children.Add(remove);
            }
            var st = stop;
            var field = new PlaceUi.SearchField(label, hit => { st.Name = hit.Name; st.Point = hit.Point; _ = Compute(); }, () => _map.Camera.Center);
            if (stop.Name.Length > 0) field.SetQuietly(stop.Name);
            stop.Field = field;
            row.Children.Add(field);
            _stopsHost.Children.Add(row);
        }
    }

    /// <summary>Sets one end (or both) and works out the route.</summary>
    public Task SetTrip(string? fromName, GeoPoint? from, string? toName, GeoPoint? to)
    {
        if (from is GeoPoint f) { _stops[0].Name = fromName ?? Geo.FormatCoordinates(f); _stops[0].Point = f; }
        if (to is GeoPoint t) { _stops[^1].Name = toName ?? Geo.FormatCoordinates(t); _stops[^1].Point = t; }
        BuildStops();
        return Pending = Compute();
    }

    /// <summary>Sets every stop at once (a saved trip), optionally with how to travel.</summary>
    public Task SetStops(IReadOnlyList<Place> places, string? mode = null)
    {
        if (Enum.TryParse<TravelMode>(mode, out var m) && m != Mode)
        {
            Mode = m;
            if (_modeButtons.TryGetValue(m, out var rb)) rb.IsChecked = true;
            _cts?.Cancel();
        }
        _stops.Clear();
        foreach (var p in places) _stops.Add(new Stop { Name = p.Name, Point = p.Point });
        while (_stops.Count < 2) _stops.Add(new Stop());
        BuildStops();
        return Pending = Compute();
    }

    public void SetMode(TravelMode mode)
    {
        if (Mode == mode && _routes.Count > 0) return;
        Mode = mode;
        App.Settings.TravelMode = mode.ToString();
        App.Settings.Save();
        if (_modeButtons.TryGetValue(mode, out var rb) && rb.IsChecked != true) rb.IsChecked = true;
        Pending = Compute();
    }

    private async Task FromMyLocation()
    {
        try
        {
            ShowMessage("Finding your location…");
            var fix = await MyLocation.LocateAsync();
            _stops[0].Name = "Your location";
            _stops[0].Point = fix.Point;
            BuildStops();
            if (fix.AccuracyMeters > 2000) Toaster.Show(MyLocation.Describe(fix));
            await Compute();
        }
        catch (RoutingException ex) { ShowMessage(ex.Message); }
    }

    private async Task Compute()
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        var points = _stops.Where(s => s.Point != null).Select(s => s.Point!.Value).ToList();
        UpdatePins();
        if (points.Count < 2 || _stops.Any(s => s.Point == null))
        {
            _routes = [];
            Draw();
            ShowMessage(points.Count == 0 ? "Choose where you're starting and where you're going." : "Now choose " + (_stops[0].Point == null ? "a starting point." : _stops[^1].Point == null ? "a destination." : "every stop, or remove the empty one."));
            return;
        }
        ShowMessage("Finding routes…");
        try
        {
            var routes = await Routing.RouteAsync(Mode, points, cts.Token);
            if (cts.IsCancellationRequested) return;
            _routes = routes;
            _chosen = 0;
            Draw();
            ShowRoutes();
            FitRoute();
        }
        catch (OperationCanceledException) { }
        catch (RoutingException ex)
        {
            if (cts.IsCancellationRequested) return;
            _routes = [];
            Draw();
            ShowMessage(ex.Message);
        }
    }

    private void UpdatePins()
    {
        var pins = new List<Place>();
        for (int i = 0; i < _stops.Count; i++)
            if (_stops[i].Point is GeoPoint p)
                pins.Add(new Place { Id = $"stop:{i}", Name = _stops[i].Name, Area = i == 0 ? "Starting point" : i == _stops.Count - 1 ? "Destination" : $"Stop {i}", Lat = p.Lat, Lon = p.Lon, Kind = PlaceKind.Address, ViewRadius = 3_000_000 });
        _map.Pins = pins;
        _map.Selected = null;
        _map.InvalidateVisual();
    }

    private void Draw()
    {
        _map.Shapes.RemoveAll(s => ActiveShapes.Contains(s));
        ActiveShapes.Clear();
        for (int i = 0; i < _routes.Count; i++)
        {
            if (i == _chosen) continue;
            ActiveShapes.Add(new GeoShape { Points = _routes[i].Points, Color = "#9AA0A6", Width = 5 });
        }
        if (_chosen < _routes.Count)
        {
            var r = _routes[_chosen];
            ActiveShapes.Add(new GeoShape { Points = r.Points, Color = r.Mode == TravelMode.Fly ? "#7B1FA2" : "#1A73E8", Width = 6, Dashed = r.Mode is TravelMode.Walk or TravelMode.Fly });
        }
        _map.Shapes.AddRange(ActiveShapes);
        _map.InvalidateVisual();
    }

    private void FitRoute()
    {
        if (_chosen >= _routes.Count) return;
        var pts = _routes[_chosen].Points;
        if (pts.Count == 0) return;
        int step = Math.Max(1, pts.Count / 300);
        var sample = pts.Where((_, i) => i % step == 0).Append(pts[^1]).ToList();
        var (center, radius) = MapCanvas.FitView(sample, Math.Max(120, _map.ActualWidth - 140), Math.Max(120, _map.ActualHeight - 140));
        _map.FlyTo(center, Math.Min(radius, 6_000_000));
    }

    private void ShowMessage(string text)
    {
        Message = text;
        _results.Children.Clear();
        _results.Children.Add(Ui.Wrap(text, muted: true, size: 13));
    }

    public void Choose(int index)
    {
        if (index < 0 || index >= _routes.Count) return;
        _chosen = index;
        Draw();
        ShowRoutes();
    }

    private void ShowRoutes()
    {
        Message = "";
        _results.Children.Clear();
        for (int i = 0; i < _routes.Count; i++)
        {
            var r = _routes[i];
            bool chosen = i == _chosen;
            var sp = new StackPanel();
            var top = new DockPanel();
            var time = new TextBlock { Text = Geo.FormatDuration(r.Seconds), FontSize = 16, FontWeight = FontWeights.Bold };
            time.SetResourceReference(TextBlock.ForegroundProperty, chosen ? "Brush.Accent" : "Brush.Text");
            DockPanel.SetDock(time, Dock.Right);
            top.Children.Add(time);
            top.Children.Add(Ui.Text(i == 0 ? (r.Mode == TravelMode.Fly ? "Flight" : "Fastest route") : $"Another route", size: 13.5, weight: FontWeights.SemiBold));
            sp.Children.Add(top);
            sp.Children.Add(Ui.Text($"{Geo.FormatDistance(r.Meters)}{(r.Via.Length > 0 ? " · " + r.Via : "")}", muted: true, size: 12.5).Also(t => t.TextTrimming = TextTrimming.CharacterEllipsis));
            sp.Children.Add(Ui.Text("Arrive around " + DateTime.Now.AddSeconds(r.Seconds).ToString("h:mm tt", System.Globalization.CultureInfo.GetCultureInfo("en-US")) + (r.Seconds > 86400 ? $" on {DateTime.Now.AddSeconds(r.Seconds):ddd}" : "") + (r.Mode == TravelMode.Drive ? " · usual traffic not included" : ""), muted: true, size: 12));
            var b = new Button { Style = Ui.S("CardButton"), Content = sp, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 8) };
            if (chosen) { b.BorderThickness = new Thickness(2); b.SetResourceReference(Control.BorderBrushProperty, "Brush.Accent"); }
            int idx = i;
            b.Click += (_, _) => Choose(idx);
            _results.Children.Add(b);
        }

        if (_chosen >= _routes.Count) return;
        var route = _routes[_chosen];
        var actions = new WrapPanel { Margin = new Thickness(0, 4, 0, 10) };
        actions.Children.Add(SmallButton(Ic.Save, "Save as a trip", () =>
        {
            string suggested = $"{_stops[0].Name} to {_stops[^1].Name}";
            if (ShareUi.Ask("Save as a trip", "Name the trip", suggested, "Save") is { Length: > 0 } name) SaveTrip(name);
        }));
        actions.Children.Add(SmallButton(Ic.Print, "Print", () => PrintDirections(route)));
        actions.Children.Add(Ui.SoonButton("Send to mobile (sending directions to the GlobeHawk phone app)", Ic.Phone, "Send to mobile", "GhostButton",
            "Send these directions to the GlobeHawk mobile app (coming soon)").Also(b => { b.Padding = new Thickness(10, 4, 12, 4); b.MinHeight = 30; b.Margin = new Thickness(0, 0, 6, 6); }));
        actions.Children.Add(SmallButton(Ic.Globe, "Fly it on Earth", () => FlyOnEarth(route)));
        actions.Children.Add(SmallButton(Ic.Copy, "Copy directions", () =>
        {
            try { Clipboard.SetText(AsText(route)); Toaster.Show("Directions copied."); }
            catch { Toaster.Show("Couldn't copy right now. Try again."); }
        }));
        _results.Children.Add(actions);

        _results.Children.Add(new TextBlock { Text = "STEPS", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 4, 0, 6) });
        foreach (var step in route.Steps)
        {
            var row = new DockPanel();
            row.Children.Add(Ui.Icon(step.Glyph, 16, "Brush.Accent").Also(i => { i.Margin = new Thickness(0, 2, 12, 0); i.VerticalAlignment = VerticalAlignment.Top; DockPanel.SetDock(i, Dock.Left); }));
            var texts = new StackPanel();
            texts.Children.Add(Ui.Wrap(step.Instruction, size: 13));
            if (step.Meters > 0) texts.Children.Add(Ui.Text($"{Geo.FormatDistance(step.Meters)} · {Geo.FormatDuration(step.Seconds)}", muted: true, size: 11.5));
            row.Children.Add(texts);
            var b = new Button { Style = Ui.S("BaseButton"), Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(-8, 0, -8, 0) };
            var at = step.At;
            b.Click += (_, _) => _map.FlyTo(at, route.Mode == TravelMode.Fly ? 4_000 : 3_000_000);
            _results.Children.Add(b);
        }
        string source = route.Mode == TravelMode.Fly
            ? "Flight times are estimates: the shortest path at about 500 mph, plus time for takeoff and landing."
            : "Routes by OSRM on OpenStreetMap data (FOSSGIS). Check road signs and conditions; live traffic isn't included in times.";
        _results.Children.Add(Ui.Wrap(source, muted: true, size: 11.5).Also(t => t.Margin = new Thickness(0, 10, 0, 0)));
    }

    /// <summary>Saves the stops (and how you're traveling) as a trip in Saved; Get directions on it brings this
    /// route back.</summary>
    public SavedList SaveTrip(string name)
    {
        var l = Library.NewList(name, isTrip: true);
        l.Mode = Mode.ToString();
        if (_chosen < _routes.Count) l.Note = $"{Mode} · {_routes[_chosen].Summary}";
        for (int i = 0; i < _stops.Count; i++)
            if (_stops[i].Point is GeoPoint p)
                l.Places.Add(new Place
                {
                    Id = $"trip:{l.Id}:{i}", Name = _stops[i].Name.Length > 0 ? _stops[i].Name : Geo.FormatCoordinates(p),
                    Area = i == 0 ? "Start" : i == _stops.Count - 1 ? "Destination" : $"Stop {i}", Lat = p.Lat, Lon = p.Lon, Kind = PlaceKind.Address, ViewRadius = 3_000_000,
                });
        Library.Save();
        Toaster.Show($"Saved the trip {l.Name}. Find it in Saved.");
        return l;
    }

    /// <summary>A printable page: the trip, the map of the route and every turn.</summary>
    public System.Windows.Documents.FlowDocument DirectionsDocument(Route r)
    {
        var doc = new System.Windows.Documents.FlowDocument { FontFamily = new FontFamily("Segoe UI"), FontSize = 12, PagePadding = new Thickness(56), ColumnWidth = double.PositiveInfinity, Background = Brushes.White, Foreground = Brushes.Black };
        string from = _stops[0].Name, to = _stops[^1].Name;
        doc.Blocks.Add(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run($"{from} to {to}")) { FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        var us = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        string stops = _stops.Count > 2 ? $" · via {string.Join(", ", _stops.Skip(1).Take(_stops.Count - 2).Select(s => s.Name))}" : "";
        doc.Blocks.Add(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run(
            $"{r.Mode} · {r.Summary}{(r.Via.Length > 0 ? " · " + r.Via : "")}{stops}\nLeave {DateTime.Now.ToString("h:mm tt", us)}, arrive around {DateTime.Now.AddSeconds(r.Seconds).ToString("h:mm tt", us)} · printed {DateTime.Now.ToString("MMMM d, yyyy", us)}"))
            { Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 12) });
        if (_map.ActualWidth > 10)
        {
            var shot = ShareUi.Snapshot(_map, 1.5);
            double w = 500, h = w * _map.ActualHeight / _map.ActualWidth;
            doc.Blocks.Add(new System.Windows.Documents.BlockUIContainer(new System.Windows.Controls.Image { Source = shot, Width = w, Height = Math.Min(h, 340), Stretch = Stretch.UniformToFill }) { Margin = new Thickness(0, 0, 0, 14) });
        }
        var list = new System.Windows.Documents.List { MarkerStyle = TextMarkerStyle.Decimal, Margin = new Thickness(0), Padding = new Thickness(24, 0, 0, 0) };
        foreach (var s in r.Steps)
        {
            var para = new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run(s.Instruction)) { Margin = new Thickness(0, 0, 0, 5) };
            if (s.Meters > 0) para.Inlines.Add(new System.Windows.Documents.Run($"   {Geo.FormatDistance(s.Meters)}") { Foreground = Brushes.DimGray });
            list.ListItems.Add(new System.Windows.Documents.ListItem(para));
        }
        doc.Blocks.Add(list);
        doc.Blocks.Add(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run(
            r.Mode == TravelMode.Fly ? "Flight time is an estimate." : "Directions by OSRM on OpenStreetMap data (© OpenStreetMap contributors). Check road signs and conditions; live traffic isn't included."))
            { FontSize = 9.5, Foreground = Brushes.Gray, Margin = new Thickness(0, 12, 0, 0) });
        return doc;
    }

    private void PrintDirections(Route r)
    {
        var dlg = new PrintDialog();
        if (dlg.ShowDialog() != true) return;
        try
        {
            var doc = DirectionsDocument(r);
            doc.PageWidth = dlg.PrintableAreaWidth;
            doc.PageHeight = dlg.PrintableAreaHeight;
            dlg.PrintDocument(((System.Windows.Documents.IDocumentPaginatorSource)doc).DocumentPaginator, $"Directions to {_stops[^1].Name}");
            Toaster.Show("Sent the directions to the printer.");
        }
        catch (Exception ex) { Toaster.Show("Couldn't print: " + ex.Message); }
    }

    public static string AsText(Route r)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"{r.Mode} · {r.Summary} {r.Via}".Trim());
        int n = 1;
        foreach (var s in r.Steps) sb.AppendLine($"{n++}. {s.Instruction}{(s.Meters > 0 ? $" ({Geo.FormatDistance(s.Meters)})" : "")}");
        return sb.ToString();
    }

    private static void FlyOnEarth(Route r)
    {
        var stops = Elevation.Sample(r.Points, Math.Clamp((int)(r.Meters / 20_000) + 2, 3, 8));
        double radius = r.Meters > 1_500_000 ? 900 : r.Meters > 200_000 ? 20_000 : 250_000;
        var tour = new Tour
        {
            Title = $"{r.Mode} route", Summary = r.Summary, Glyph = Ic.Route, Color = "#1A73E8",
            Stops = stops.Select((p, i) => new Place
            {
                Id = $"route:{i}", Name = i == 0 ? "Start" : i == stops.Count - 1 ? "Destination" : $"Along the way ({i}/{stops.Count - 1})",
                Area = Geo.FormatCoordinates(p), Lat = p.Lat, Lon = p.Lon, Kind = PlaceKind.Address, ViewRadius = radius,
            }).ToList(),
        };
        MainWindow.Instance?.PlayOnEarth(tour);
    }
}

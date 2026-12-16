using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using GlobeHawk.Models;
using GlobeHawk.Services;

namespace GlobeHawk.Views;

/// <summary>
/// Timeline: a private diary of places you've been, kept only on this PC. Bring in your Google Maps Timeline
/// export or GPX tracks, check in where you are, then browse by day with the places and trips on the map.
/// </summary>
public sealed class TimelineView : UserControl
{
    public MapCanvas Map { get; }
    private readonly ContentControl _panel = new() { Focusable = false };
    public DateTime? Day { get; private set; }

    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    public TimelineView(Camera camera)
    {
        Map = new MapCanvas(camera) { Pins = [] };
        if (Enum.TryParse<MapStyle>(App.Settings.MapStyle, out var style)) Map.WorldStyle = style;
        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(392) });
        root.ColumnDefinitions.Add(new ColumnDefinition());
        var host = new Border { BorderThickness = new Thickness(0, 0, 1, 0), Child = new ScrollViewer { Content = _panel, Padding = new Thickness(18), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false } };
        host.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        host.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        root.Children.Add(host.At(0));
        root.Children.Add(Map.At(1));
        Content = root;
        Loaded += (_, _) => Library.Changed += Rebuild;
        Unloaded += (_, _) => Library.Changed -= Rebuild;
        Day = Library.Visits.Count + Library.Trips.Count > 0 ? Days().FirstOrDefault() : null;
        Rebuild();
    }

    /// <summary>Days with anything on them, newest first.</summary>
    public List<DateTime> Days() =>
        Library.Visits.Select(v => v.Start.Date).Concat(Library.Trips.Select(t => t.Start.Date)).Distinct().OrderByDescending(d => d).ToList();

    public IEnumerable<Visit> VisitsOn(DateTime day) => Library.Visits.Where(v => v.Start.Date == day.Date).OrderBy(v => v.Start);
    public IEnumerable<TimelineTrip> TripsOn(DateTime day) => Library.Trips.Where(t => t.Start.Date == day.Date).OrderBy(t => t.Start);

    public void ShowDay(DateTime? day)
    {
        Day = day?.Date;
        Rebuild();
        FitDay();
    }

    private void Rebuild()
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = "Timeline", Style = Ui.S("PageTitle") });
        sp.Children.Add(Ui.Wrap("A private diary of where you've been. It stays on this PC; nothing is uploaded.", muted: true, size: 13).Also(t => t.Margin = new Thickness(0, 4, 0, 12)));
        var tools = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        tools.Children.Add(DirectionsPanel.SmallButton(Ic.MyLocation, "I'm here now", async () => await CheckIn()));
        tools.Children.Add(DirectionsPanel.SmallButton(Ic.Import, "Import history…", () =>
        {
            if (ShareUi.OpenFile("Google Timeline or GPX|*.json;*.gpx|All files|*.*", "Import location history") is string path) Import(path);
        }));
        sp.Children.Add(tools);

        var days = Days();
        if (days.Count == 0)
        {
            sp.Children.Add(Ui.Card(Ui.Wrap(
                "Nothing here yet.\n\n• To bring in your Google Maps Timeline: on your phone, open Google Maps › your picture › Settings › Location & privacy (or Personal content) › Export Timeline data, copy Timeline.json to this PC and choose Import history. Older Google Takeout \"Semantic Location History\" files work too.\n\n• GPX tracks from a GPS or fitness app show up as trips.\n\n• Press I'm here now to add where you are.",
                size: 12.5)));
            _panel.Content = sp;
            Draw();
            return;
        }

        var picker = new ComboBox { Margin = new Thickness(0, 0, 0, 12), MinWidth = 240, HorizontalAlignment = HorizontalAlignment.Left };
        System.Windows.Automation.AutomationProperties.SetName(picker, "Day");
        foreach (var d in days) picker.Items.Add(new ComboBoxItem { Content = d.ToString("dddd, MMMM d, yyyy", Us), Tag = d });
        picker.SelectedIndex = Math.Max(0, Day is DateTime cur ? days.IndexOf(cur.Date) : 0);
        picker.SelectionChanged += (_, _) => { if (picker.SelectedItem is ComboBoxItem { Tag: DateTime d } && d != Day) ShowDay(d); };
        var nav = new DockPanel();
        var older = new Button { Style = Ui.S("GhostButton"), Content = "‹ Older", Margin = new Thickness(8, 0, 0, 12), IsEnabled = picker.SelectedIndex < days.Count - 1 };
        older.Click += (_, _) => ShowDay(days[Math.Min(days.Count - 1, picker.SelectedIndex + 1)]);
        var newer = new Button { Style = Ui.S("GhostButton"), Content = "Newer ›", Margin = new Thickness(6, 0, 0, 12), IsEnabled = picker.SelectedIndex > 0 };
        newer.Click += (_, _) => ShowDay(days[Math.Max(0, picker.SelectedIndex - 1)]);
        DockPanel.SetDock(newer, Dock.Right); DockPanel.SetDock(older, Dock.Right);
        nav.Children.Add(newer); nav.Children.Add(older); nav.Children.Add(picker);
        sp.Children.Add(nav);
        Day ??= days[0];

        var visits = VisitsOn(Day.Value).ToList();
        var trips = TripsOn(Day.Value).ToList();
        double meters = trips.Sum(t => t.Meters);
        sp.Children.Add(Ui.Text($"{visits.Count} {(visits.Count == 1 ? "place" : "places")} · {trips.Count} {(trips.Count == 1 ? "trip" : "trips")} · {Geo.FormatDistance(meters)}", size: 13, weight: FontWeights.SemiBold).Also(t => t.Margin = new Thickness(0, 0, 0, 8)));

        var items = visits.Select(v => (v.Start, (object)v)).Concat(trips.Select(t => (t.Start, (object)t))).OrderBy(x => x.Start);
        foreach (var (_, obj) in items)
        {
            if (obj is Visit v)
            {
                var row = new DockPanel();
                var del = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(6), Content = Ui.Icon(Ic.Dismiss, 10), ToolTip = "Delete this visit", VerticalAlignment = VerticalAlignment.Center };
                var target = v;
                del.Click += (_, _) => Library.Delete(target);
                DockPanel.SetDock(del, Dock.Right);
                row.Children.Add(del);
                row.Children.Add(Ui.Icon(Ic.Location, 16, "Brush.Accent").Also(i => { i.Margin = new Thickness(0, 2, 12, 0); i.VerticalAlignment = VerticalAlignment.Top; DockPanel.SetDock(i, Dock.Left); }));
                var texts = new StackPanel();
                texts.Children.Add(Ui.Text(NameOf(v), size: 13, weight: FontWeights.SemiBold));
                string when = v.Start.ToString("h:mm tt", Us) + (v.End is DateTime e ? " – " + e.ToString(e.Date == v.Start.Date ? "h:mm tt" : "MMM d h:mm tt", Us) : "");
                texts.Children.Add(Ui.Text(when + (v.Address.Length > 0 ? " · " + v.Address : ""), muted: true, size: 11.5).Also(t => t.TextTrimming = TextTrimming.CharacterEllipsis));
                row.Children.Add(texts);
                var b = new Button { Style = Ui.S("BaseButton"), Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8, 6, 4, 6), Margin = new Thickness(-8, 0, -8, 0) };
                b.Click += (_, _) => Map.FlyTo(target.Point, Math.Max(Map.Camera.Radius, 1_500_000));
                sp.Children.Add(b);
            }
            else if (obj is TimelineTrip t)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(26, 0, 0, 4) };
                row.Children.Add(Ui.Icon(t.Mode switch { "Driving" => Ic.Car, "Walking" or "Running" => Ic.Walk, "Cycling" => Ic.Bicycle, "Bus" => Ic.Bus, "Train" => Ic.Train, "Flying" => Ic.Airplane, _ => Ic.Route }, 13, "Brush.TextMuted").Also(i => i.Margin = new Thickness(0, 0, 8, 0)));
                row.Children.Add(Ui.Text($"{t.Mode} · {Geo.FormatDistance(t.Meters)} · {Geo.FormatDuration((t.End - t.Start).TotalSeconds)}", muted: true, size: 12));
                sp.Children.Add(row);
            }
        }

        sp.Children.Add(new TextBlock { Text = "MANAGE", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 16, 0, 6) });
        var manage = new WrapPanel();
        manage.Children.Add(DirectionsPanel.SmallButton(Ic.Export, "Save this day as GPX or KML…", () => ShareUi.ExportItems($"Timeline {Day:yyyy-MM-dd}", DayItems(Day.Value))));
        manage.Children.Add(DirectionsPanel.SmallButton(Ic.Delete, "Delete all history…", () =>
        {
            if (ShareUi.Confirm($"Delete your whole Timeline ({Library.Visits.Count} visits and {Library.Trips.Count} trips) from this PC? This can't be undone.")) { Day = null; Library.ClearTimeline(); }
        }));
        sp.Children.Add(manage);
        sp.Children.Add(Ui.Wrap($"{Library.Visits.Count:N0} visits and {Library.Trips.Count:N0} trips over {days.Count:N0} days, from {days[^1]:MMM d, yyyy} to {days[0]:MMM d, yyyy}.", muted: true, size: 11.5).Also(t => t.Margin = new Thickness(0, 8, 0, 0)));
        _panel.Content = sp;
        Draw();
    }

    /// <summary>A visit's name: your label for the place if you have one there (Home, Parents' house…).</summary>
    public static string NameOf(Visit v) =>
        Library.LabelAt(v.Point, 150)?.Label ?? (v.Name.Length > 0 ? v.Name : "A place you visited");

    public IEnumerable<ProjectItem> DayItems(DateTime day) =>
        VisitsOn(day).Select(v => new ProjectItem { Kind = ItemKind.Placemark, Name = NameOf(v), Description = v.Start.ToString("h:mm tt", Us), Points = [v.Point] })
        .Concat(TripsOn(day).Where(t => t.Points.Count > 1).Select(t => new ProjectItem { Kind = ItemKind.Path, Name = $"{t.Mode} {t.Start:h:mm tt}", Color = "#1A73E8", Points = t.Points }));

    private void Draw()
    {
        Map.Shapes.Clear();
        if (Day is not DateTime day) { Map.Pins = []; Map.InvalidateVisual(); return; }
        foreach (var t in TripsOn(day).Where(t => t.Points.Count > 1))
            Map.Shapes.Add(new GeoShape { Points = t.Points, Color = t.Mode == "Walking" ? "#1E8E5A" : t.Mode == "Flying" ? "#7B1FA2" : "#1A73E8", Width = 4, Dashed = t.Mode is "Walking" or "Flying" });
        Map.Pins = VisitsOn(day).Select(v => new Place
        {
            Id = "visit:" + v.Id, Name = NameOf(v), Area = v.Start.ToString("h:mm tt", Us) + (v.Address.Length > 0 ? " · " + v.Address : ""),
            Lat = v.Lat, Lon = v.Lon, Kind = PlaceKind.Address, ViewRadius = 2_000_000, Description = $"You were here on {v.Start.ToString("dddd, MMMM d, yyyy", Us)}.",
        }).ToList();
        Map.InvalidateVisual();
    }

    private void FitDay()
    {
        if (Day is not DateTime day) return;
        var pts = VisitsOn(day).Select(v => v.Point).Concat(TripsOn(day).SelectMany(t => t.Points)).ToList();
        if (pts.Count == 0) return;
        if (pts.Count > 400) pts = pts.Where((_, i) => i % (pts.Count / 400 + 1) == 0).ToList();
        var (center, radius) = MapCanvas.FitView(pts, Math.Max(120, Map.ActualWidth - 140), Math.Max(120, Map.ActualHeight - 140));
        Map.FlyTo(center, Math.Min(radius, 3_000_000));
    }

    /// <summary>Imports a history file and shows the newest day from it.</summary>
    public int Import(string path)
    {
        try
        {
            var r = TimelineFiles.Import(path);
            int added = Library.AddTimeline(r.Visits, r.Trips);
            Toaster.Show($"Added {added:N0} visits and {r.Trips.Count:N0} trips to your Timeline.");
            var newest = r.Visits.Select(v => v.Start).Concat(r.Trips.Select(t => t.Start)).DefaultIfEmpty(DateTime.Today).Max();
            ShowDay(newest);
            return added;
        }
        catch (Exception ex)
        {
            Toaster.Show("Couldn't read that file: " + ex.Message);
            return 0;
        }
    }

    /// <summary>Adds a visit where you are now (My location, then What's here? for a name).</summary>
    public async Task CheckIn()
    {
        try
        {
            var fix = await MyLocation.LocateAsync();
            var here = await GeoSearch.WhatsHereAsync(fix.Point, 18);
            Library.AddTimeline([new Visit { Name = here?.Name ?? "Checked in", Address = here?.Area ?? "", Lat = fix.Point.Lat, Lon = fix.Point.Lon, Start = DateTime.Now, Source = "Check-in" }], []);
            Toaster.Show($"Added {here?.Name ?? "this place"} to today.");
            ShowDay(DateTime.Today);
        }
        catch (RoutingException ex) { Toaster.Show(ex.Message); }
    }
}

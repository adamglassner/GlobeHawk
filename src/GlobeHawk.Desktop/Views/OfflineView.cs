using System.Windows;
using System.Windows.Controls;
using GlobeHawk.Models;
using GlobeHawk.Services;

namespace GlobeHawk.Views;

/// <summary>
/// Offline maps: everything you look at is kept on this PC, "Work offline" uses only those saved maps, and
/// satellite imagery (NASA, which allows it) can be saved for a whole area ahead of time. Street, terrain, transit
/// and biking maps can't be downloaded in bulk under their providers' rules, so those are kept as you view them.
/// </summary>
public sealed class OfflineView : UserControl
{
    private readonly StackPanel _root = new();
    private CancellationTokenSource? _cts;
    private ProgressBar? _bar;
    private TextBlock? _status;

    /// <summary>The most images one download may fetch (about 300 MB at most).</summary>
    public const int MaxImages = 15_000;

    public static readonly TileSource[] Downloadable = [TileSources.BlueMarble, TileSources.NightLights, TileSources.Borders, TileSources.Labels];

    public OfflineView()
    {
        Content = _root;
        Unloaded += (_, _) => _cts?.Cancel();
        Build();
    }

    public string StatusText => _status?.Text ?? "";

    private void Build()
    {
        _root.Children.Clear();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 20) };
        var tile = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 16, 0) };
        tile.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        tile.Child = Ui.Icon(Ic.Offline, 24, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center);
        header.Children.Add(tile);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "Offline maps", Style = Ui.S("PageTitle") });
        titles.Children.Add(new TextBlock { Text = "Use GlobeHawk without the internet: maps you've viewed, and satellite imagery saved ahead of time.", Style = Ui.S("Muted"), FontSize = 14, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
        header.Children.Add(titles);
        _root.Children.Add(header);

        // Work offline
        var off = new DockPanel();
        var box = new CheckBox { IsChecked = App.Settings.WorkOffline, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(box, "Work offline");
        box.Click += (_, _) => SetWorkOffline(box.IsChecked == true);
        DockPanel.SetDock(box, Dock.Right);
        off.Children.Add(box);
        var offTexts = new StackPanel();
        offTexts.Children.Add(Ui.Text("Work offline", size: 14, weight: FontWeights.SemiBold));
        offTexts.Children.Add(Ui.Wrap("Never download maps; show only what's saved on this PC (handy on a plane or a metered connection). Where nothing is saved, GlobeHawk's built-in world shows instead. Search, directions and nearby need the internet.", muted: true, size: 12.5));
        off.Children.Add(offTexts);
        _root.Children.Add(Ui.Card(off).Also(c => c.Margin = new Thickness(0, 0, 0, 18)));

        // Download a named area
        _root.Children.Add(new TextBlock { Text = "DOWNLOAD A CITY, STATE OR COUNTRY", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 0, 0, 8) });
        var named = new StackPanel();
        named.Children.Add(Ui.Wrap("Search for a town, city, county, state, province or country, then download its satellite imagery, night lights, borders and place names. Smaller areas get more detail.", size: 13).Also(t => t.Margin = new Thickness(0, 0, 0, 10)));
        named.Children.Add(new PlaceUi.SearchField("Search a place to download (Grand Rapids, Iowa, Japan…)", hit => _ = PickAsync(hit), () => MainWindow.Instance?.Camera.Center));
        var examples = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var name in new[] { "Grand Rapids, Michigan", "Michigan", "Florida", "United States", "Canada", "Japan" })
        {
            var n = name;
            examples.Children.Add(DirectionsPanel.SmallButton(Ic.Location, n.Split(',')[0], async () => await PickByNameAsync(n)));
        }
        named.Children.Add(examples);
        (_planHost.Parent as Panel)?.Children.Remove(_planHost);
        named.Children.Add(_planHost);
        _root.Children.Add(Ui.Card(named).Also(c => c.Margin = new Thickness(0, 0, 0, 18)));

        if (Library.OfflineAreas.Count > 0)
        {
            _root.Children.Add(new TextBlock { Text = "YOUR DOWNLOADED AREAS", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 0, 0, 8) });
            var areas = new StackPanel();
            foreach (var a in Library.OfflineAreas.OrderByDescending(a => a.Saved).ToList())
            {
                var area = a;
                var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
                var buttons2 = new StackPanel { Orientation = Orientation.Horizontal };
                buttons2.Children.Add(DirectionsPanel.SmallButton(Ic.Map, "Show", () =>
                {
                    MainWindow.Instance?.ShowPointOnMap(new GeoPoint((area.West + area.East) / 2, (area.South + area.North) / 2));
                }).Also(b => b.Margin = new Thickness(6, 0, 0, 0)));
                buttons2.Children.Add(DirectionsPanel.SmallButton(Ic.Download, "Update", async () => await DownloadAreaAsync(area.Name, [area.West, area.South, area.East, area.North])).Also(b => b.Margin = new Thickness(6, 0, 0, 0)));
                buttons2.Children.Add(DirectionsPanel.SmallButton(Ic.Dismiss, "Remove", () => { Library.OfflineAreas.Remove(area); Library.Save(); Build(); }).Also(b => b.Margin = new Thickness(6, 0, 0, 0)));
                DockPanel.SetDock(buttons2, Dock.Right);
                row.Children.Add(buttons2);
                var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                texts.Children.Add(Ui.Text(a.Name, size: 13.5, weight: FontWeights.SemiBold));
                texts.Children.Add(Ui.Text($"{a.Images:N0} images · down to {DetailName(a.MaxZoom)} · saved {a.Saved:MMM d, yyyy}", muted: true, size: 12));
                row.Children.Add(texts);
                areas.Children.Add(row);
            }
            areas.Children.Add(Ui.Wrap("Remove takes an area off this list; the maps stay saved until you delete saved maps below (areas can share them).", muted: true, size: 11.5).Also(t => t.Margin = new Thickness(0, 6, 0, 0)));
            _root.Children.Add(Ui.Card(areas).Also(c => c.Margin = new Thickness(0, 0, 0, 18)));
        }

        // Save an area
        _root.Children.Add(new TextBlock { Text = "SAVE AN AREA AHEAD OF TIME", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 0, 0, 8) });
        var save = new StackPanel();
        save.Children.Add(Ui.Wrap("Saves NASA satellite imagery, night lights, borders and place names for what's on screen in Earth or Maps right now (down to city detail). Move the map to where you're going first.", size: 13));
        var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(DirectionsPanel.SmallButton(Ic.Download, "Save what's on screen", async () => await SaveViewAsync()));
        buttons.Children.Add(DirectionsPanel.SmallButton(Ic.Globe, "Save the whole world (low detail)", async () => await SaveWorldAsync()));
        buttons.Children.Add(DirectionsPanel.SmallButton(Ic.Dismiss, "Stop", () => _cts?.Cancel()));
        save.Children.Add(buttons);
        _bar = new ProgressBar { Height = 6, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
        save.Children.Add(_bar);
        _status = Ui.Wrap("", muted: true, size: 12.5).Also(t => t.Margin = new Thickness(0, 6, 0, 0));
        save.Children.Add(_status);
        save.Children.Add(Ui.Wrap("Street, terrain, transit and biking maps can't be downloaded in bulk: OpenStreetMap and the other free map servers don't allow it. Those are kept as you look at them, so browse an area once (zooming in where you'll need detail) while you're online.", muted: true, size: 12).Also(t => t.Margin = new Thickness(0, 10, 0, 0)));
        _root.Children.Add(Ui.Card(save).Also(c => c.Margin = new Thickness(0, 0, 0, 18)));

        // What's saved
        _root.Children.Add(new TextBlock { Text = "SAVED ON THIS PC", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 0, 0, 8) });
        var saved = new StackPanel();
        var sizes = TileService.CacheBySource();
        if (sizes.Count == 0) saved.Children.Add(Ui.Wrap("No maps saved yet. They're saved automatically as you look around.", muted: true, size: 12.5));
        foreach (var (name, bytes) in sizes.OrderByDescending(kv => kv.Value))
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            row.Children.Add(Ui.Text(Size(bytes), muted: true, size: 12.5).Also(t => DockPanel.SetDock(t, Dock.Right)));
            row.Children.Add(Ui.Text(name, size: 13));
            saved.Children.Add(row);
        }
        var clear = DirectionsPanel.SmallButton(Ic.Delete, "Delete saved maps…", () =>
        {
            if (!ShareUi.Confirm("Delete all saved maps from this PC? They'll download again as you look around (unless you're working offline).")) return;
            TileService.ClearDisk();
            Build();
        }).Also(b => { b.HorizontalAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(0, 10, 0, 0); });
        saved.Children.Add(Ui.Text($"Total {Size(sizes.Values.Sum())}", size: 13, weight: FontWeights.SemiBold).Also(t => t.Margin = new Thickness(0, 6, 0, 0)));
        saved.Children.Add(clear);
        _root.Children.Add(Ui.Card(saved));
    }

    private readonly ContentControl _planHost = new() { Focusable = false, Margin = new Thickness(0, 12, 0, 0) };

    /// <summary>The area on offer after a search (name and west, south, east, north).</summary>
    public (string Name, double[] Bounds)? Picked { get; private set; }
    public List<(TileSource Source, int Z, int X, int Y)> PickedPlan { get; private set; } = [];

    /// <summary>"street level", "neighborhood", "city"… for a zoom level.</summary>
    public static string DetailName(int z) => z switch { >= 13 => "neighborhood detail", >= 11 => "town detail", >= 9 => "city detail", >= 7 => "region detail", >= 5 => "state detail", _ => "country detail" };

    /// <summary>The area a search result covers: its own limits, or a box around it sized for what it is.</summary>
    public static double[] BoundsFor(Place p)
    {
        if (p.Bounds is { Length: 4 } b && (b[2] - b[0] > 0.002 || b[3] - b[1] > 0.002)) return b;
        double km = p.Kind switch { PlaceKind.City => 15, PlaceKind.Park or PlaceKind.Nature => 25, _ => 5 };
        double dLat = km / 111.32, dLon = dLat / Math.Max(0.1, Math.Cos(Geo.Rad(p.Lat)));
        return [p.Lon - dLon, p.Lat - dLat, p.Lon + dLon, p.Lat + dLat];
    }

    /// <summary>The most detailed plan for an area that stays under <see cref="MaxImages"/>.</summary>
    public static (List<(TileSource Source, int Z, int X, int Y)> Plan, int Zoom) AutoPlan(double[] b)
    {
        double west = b[0], east = b[2];
        if (east < west && west - east < 60) (west, east) = (-180, 179.999); // odd boxes: take the whole width
        for (int z = 13; z >= 2; z--)
        {
            var plan = PlanArea(west, Math.Max(-85, b[1]), east, Math.Min(85, b[3]), z);
            if (plan.Count <= MaxImages) return (plan, z);
        }
        return (PlanArea(-180, -85, 179.999, 85, 2), 2);
    }

    private async Task PickByNameAsync(string name)
    {
        _planHost.Content = Ui.Text($"Looking up {name}…", muted: true, size: 12.5);
        var found = await GeoSearch.SearchAsync(name, null);
        if (found.FirstOrDefault() is Place p) await PickAsync(new SearchHit(p.Name, p.Area, p.Point, p.ViewRadius, p));
        else _planHost.Content = Ui.Wrap($"Couldn't look up {name}. Check your internet connection.", muted: true, size: 12.5);
    }

    /// <summary>Shows what downloading a search result would save, with a Download button.</summary>
    public Task PickAsync(SearchHit hit)
    {
        var place = hit.Place ?? new Place { Id = "pick", Name = hit.Name, Area = hit.Detail, Lat = hit.Point.Lat, Lon = hit.Point.Lon, Kind = PlaceKind.City };
        var bounds = BoundsFor(place);
        string name = place.Area.Length > 0 && place.Kind is not PlaceKind.Address ? $"{place.Name}, {place.Area.Split(',')[0]}" : place.Name;
        if (place.Area.Length == 0 || place.Area == place.Name) name = place.Name;
        Picked = (name, bounds);
        var (plan, zoom) = AutoPlan(bounds);
        PickedPlan = plan;
        var sp = new StackPanel();
        sp.Children.Add(Ui.Text(name, size: 15, weight: FontWeights.SemiBold));
        sp.Children.Add(Ui.Wrap($"{plan.Count:N0} images, about {Size((long)plan.Count * 22_000)} · satellite down to {DetailName(Math.Min(8, zoom))}, borders and place names down to {DetailName(zoom)}", muted: true, size: 12.5));
        var go = new Button { Style = Ui.S("PrimaryButton"), Content = "Download", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
        go.Click += async (_, _) => await DownloadAreaAsync(name, bounds);
        sp.Children.Add(go);
        sp.Children.Add(Ui.Wrap("Street maps can't be downloaded in bulk under OpenStreetMap's rules. To have street detail offline, browse the area once while online (zooming in where you'll need it); everything you look at is kept.", muted: true, size: 11.5).Also(t => t.Margin = new Thickness(0, 10, 0, 0)));
        _planHost.Content = sp;
        return Task.CompletedTask;
    }

    /// <summary>Downloads an area and adds (or refreshes) it in Your downloaded areas.</summary>
    public async Task<int> DownloadAreaAsync(string name, double[] bounds)
    {
        var (plan, zoom) = AutoPlan(bounds);
        int saved = await RunAsync(plan, name);
        if (_cts?.IsCancellationRequested == true) return saved;
        var existing = Library.OfflineAreas.FirstOrDefault(a => a.Name == name);
        var area = existing ?? new OfflineArea { Name = name };
        (area.West, area.South, area.East, area.North) = (bounds[0], bounds[1], bounds[2], bounds[3]);
        area.MaxZoom = zoom;
        area.Images = plan.Count;
        area.Saved = DateTime.Now;
        if (existing == null) Library.OfflineAreas.Add(area);
        Library.Save();
        string status = StatusText;
        Build();
        if (_status != null) _status.Text = status;
        return saved;
    }

    private static string Size(long bytes) => bytes < 1024 * 1024 ? $"{bytes / 1024.0:N0} KB" : bytes < 1024L * 1024 * 1024 ? $"{bytes / 1048576.0:N1} MB" : $"{bytes / 1073741824.0:N2} GB";

    public void SetWorkOffline(bool on)
    {
        App.Settings.WorkOffline = on;
        App.Settings.Save();
        TileService.ClearMemory();
        Toaster.Show(on ? "Working offline: only maps saved on this PC are shown." : "Back online: maps download again.");
    }

    /// <summary>The tiles that would be saved for an area (all four layers), up to zoom 8.</summary>
    public static List<(TileSource Source, int Z, int X, int Y)> PlanArea(double west, double south, double east, double north, int maxZoom = 8)
    {
        var list = new List<(TileSource, int, int, int)>();
        foreach (var src in Downloadable)
            foreach (var t in TileService.TilesFor(west, south, east, north, 0, Math.Min(maxZoom, src.MaxZoom)))
                list.Add((src, t.Z, t.X, t.Y));
        return list;
    }

    private Task SaveViewAsync()
    {
        var cam = MainWindow.Instance?.Camera;
        if (cam == null) return Task.CompletedTask;
        // About the visible area of a 1,400 × 900 window around the camera.
        double mpp = cam.MetersPerPixel, halfW = 700 * mpp, halfH = 450 * mpp;
        double dLat = halfH / 111_320, dLon = halfW / (111_320 * Math.Max(0.05, Math.Cos(Geo.Rad(cam.Center.Lat))));
        if (dLon > 180) return SaveWorldAsync();
        return RunAsync(PlanArea(cam.Center.Lon - dLon, Math.Max(-85, cam.Center.Lat - dLat), cam.Center.Lon + dLon, Math.Min(85, cam.Center.Lat + dLat)), "this area");
    }

    private Task SaveWorldAsync() => RunAsync(PlanArea(-180, -85, 179.999, 85, 4), "the whole world");

    /// <summary>Downloads the planned tiles with a progress bar. Returns how many were saved.</summary>
    public async Task<int> RunAsync(List<(TileSource Source, int Z, int X, int Y)> plan, string what)
    {
        if (App.Settings.WorkOffline) { _status!.Text = "Turn off Work offline to save maps."; return 0; }
        if (plan.Count > MaxImages) { _status!.Text = $"That's {plan.Count:N0} images, too many at once. Zoom in to a smaller area first."; return 0; }
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        _bar!.Visibility = Visibility.Visible;
        _bar.Maximum = plan.Count;
        _bar.Value = 0;
        int saved = 0, done = 0;
        try
        {
            foreach (var group in plan.GroupBy(p => p.Source))
            {
                var tiles = group.Select(p => (p.Z, p.X, p.Y)).ToList();
                int before = done;
                saved += await TileService.SaveAreaAsync(group.Key, tiles, new Progress<int>(n => { _bar.Value = before + n; _status!.Text = $"Saving {what}: {before + n:N0} of {plan.Count:N0}…"; }), cts.Token);
                done += tiles.Count;
            }
            _status!.Text = $"Saved {what}: {saved:N0} new images ({plan.Count - saved:N0} were already saved or unavailable).";
        }
        catch (OperationCanceledException) { _status!.Text = $"Stopped. {saved:N0} images were saved."; }
        _bar.Visibility = Visibility.Collapsed;
        return saved;
    }
}

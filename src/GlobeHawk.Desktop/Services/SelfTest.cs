using System.IO;
using System.Windows;
using System.Windows.Threading;
using GlobeHawk.Models;
using GlobeHawk.Views;

namespace GlobeHawk.Services;

/// <summary>
/// <c>GlobeHawk.exe --self-test &lt;file&gt;</c>: checks the geography math (distances, both projections and their
/// inverses, the horizon clipping), the world data and sample places, then opens every page in light and dark mode,
/// spins and zooms the globe and map, flies to every place, plays a tour, tries search, the map styles and the Saved
/// filters. Writes PASS/FAIL lines to the file and exits with the number of failures. Used by CI.
/// </summary>
public static class SelfTest
{
    public static string? OutputFile { get; set; }
    public static bool IsRunning => OutputFile != null;

    private static readonly List<string> Lines = [];
    private static int _failures;

    public static void RecordUnhandled(Exception ex) => Fail("unhandled", new Exception(ex.ToString().Replace(Environment.NewLine, " | ")));

    private static void Write(string line)
    {
        Lines.Add(line);
        try { File.AppendAllText(OutputFile!, line + Environment.NewLine); } catch { /* best effort */ }
    }

    private static void Pass(string what) => Write($"PASS  {what}");

    private static void Fail(string what, Exception ex)
    {
        _failures++;
        Write($"FAIL  {what}: {ex.GetType().Name}: {ex.Message}");
    }

    public static void StartWatchdog()
    {
        try { File.WriteAllText(OutputFile!, ""); } catch { /* best effort */ }
        _watchdog = new System.Threading.Timer(_ =>
        {
            try { File.AppendAllText(OutputFile!, $"FAIL  watchdog: still running after 4 minutes (last step: {_current})" + Environment.NewLine); } catch { }
            Environment.Exit(99);
        }, null, TimeSpan.FromMinutes(4), Timeout.InfiniteTimeSpan);
    }

    private static System.Threading.Timer? _watchdog;
    private static volatile string _current = "starting up";

    private static async Task Check(string what, Func<Task> action)
    {
        _current = what;
        try { await action(); Pass(what); }
        catch (Exception ex) { Fail(what, ex); }
    }

    private static Task Check(string what, Action action) => Check(what, () => { action(); return Task.CompletedTask; });

    private static void Expect(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static bool Near(double a, double b, double tolerance) => Math.Abs(a - b) <= tolerance;

    public static Task Idle() => Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;

    private static async Task<T> Open<T>(MainWindow window, string key) where T : class
    {
        window.GoTo(key, force: true);
        await Idle();
        return window.CurrentPage as T ?? throw new InvalidOperationException($"{key} page not shown");
    }

    public static async Task<int> RunAsync(MainWindow window)
    {
        Write($"GlobeHawk {App.VersionText} self-test, {DateTime.Now:yyyy-MM-dd h:mm tt}");

        // ----- Math -----

        await Check("distances", () =>
        {
            double nyLa = Geo.Distance(new GeoPoint(-74.0060, 40.7128), new GeoPoint(-118.2437, 34.0522)) / Geo.MetersPerMile;
            Expect(Near(nyLa, 2445, 15), $"New York to Los Angeles is {nyLa:N0} mi");
            double lonPar = Geo.Distance(new GeoPoint(-0.1278, 51.5074), new GeoPoint(2.3522, 48.8566)) / 1000;
            Expect(Near(lonPar, 344, 5), $"London to Paris is {lonPar:N0} km");
            Expect(Geo.Distance(new GeoPoint(10, 10), new GeoPoint(10, 10)) == 0, "a point is 0 from itself");
            Expect(Geo.FormatDistance(5 * Geo.MetersPerMile) == "5.0 mi" && Geo.FormatDistance(1234 * Geo.MetersPerMile) == "1,234 mi", Geo.FormatDistance(5 * Geo.MetersPerMile));
            Expect(Geo.FormatCoordinates(new GeoPoint(-77.0369, 38.9072)) == "38.9072° N, 77.0369° W", Geo.FormatCoordinates(new GeoPoint(-77.0369, 38.9072)));
            Expect(Geo.WrapLon(190) == -170 && Geo.WrapLon(-190) == 170 && Geo.WrapLon(180) == -180, "longitude wrapping");
            Expect(Geo.NiceNumber(73) == 50 && Geo.NiceNumber(260) == 200 && Geo.NiceNumber(9.9) == 5, "nice numbers");
        });

        await Check("great-circle interpolation", () =>
        {
            var a = new GeoPoint(-74, 40.7); var b = new GeoPoint(139.7, 35.7);
            var start = Geo.Interpolate(a, b, 0); var end = Geo.Interpolate(a, b, 1); var mid = Geo.Interpolate(a, b, 0.5);
            Expect(Geo.Distance(start, a) < 1 && Geo.Distance(end, b) < 1, "ends of the flight");
            double total = Geo.Distance(a, b);
            Expect(Near(Geo.Distance(a, mid), total / 2, 1000), "the midpoint is halfway");
            Expect(mid.Lat > 60, $"New York to Tokyo should pass over the far north (midpoint {mid.Lat:F1}°)");
        });

        await Check("orthographic projection round trip", () =>
        {
            var center = new GeoPoint(-40, 28);
            var (x0, y0, z0) = Geo.Orthographic(center, center);
            Expect(Near(x0, 0, 1e-9) && Near(y0, 0, 1e-9) && Near(z0, 1, 1e-9), "the center faces the viewer");
            var rnd = new Random(3);
            for (int i = 0; i < 500; i++)
            {
                var p = new GeoPoint(rnd.NextDouble() * 360 - 180, rnd.NextDouble() * 170 - 85);
                var (x, y, z) = Geo.Orthographic(p, center);
                Expect(Near(x * x + y * y + z * z, 1, 1e-9), "projected points are on the unit sphere");
                if (z < 0.01) continue;
                var back = Geo.InverseOrthographic(x, y, center) ?? throw new InvalidOperationException("inverse missed the globe");
                Expect(Geo.Distance(back, p) < 5, $"round trip of {p} came back as {back}");
            }
            Expect(Geo.InverseOrthographic(0.8, 0.8, center) == null, "space isn't on the globe");
        });

        await Check("Mercator round trip", () =>
        {
            var (x, y) = Geo.Mercator(new GeoPoint(0, 0));
            Expect(Near(x, 0.5, 1e-12) && Near(y, 0.5, 1e-12), "0°, 0° is the middle of the map");
            Expect(Near(Geo.Mercator(new GeoPoint(-180, Geo.MaxMercatorLat)).Y, 0, 1e-6), "the top of the map is 85.05° N");
            var rnd = new Random(5);
            for (int i = 0; i < 500; i++)
            {
                var p = new GeoPoint(rnd.NextDouble() * 359.9 - 179.95, rnd.NextDouble() * 168 - 84);
                var (u, v) = Geo.Mercator(p);
                var back = Geo.InverseMercator(u, v);
                Expect(Near(back.Lon, p.Lon, 1e-7) && Near(back.Lat, p.Lat, 1e-7), $"round trip of {p}");
            }
        });

        await Check("horizon clipping", () =>
        {
            // A ring around the antipode (all behind) is dropped by the caller; a ring straddling the horizon is cut
            // and every output point stays on or inside the globe.
            var center = new GeoPoint(0, 0);
            var ring = Enumerable.Range(0, 72).Select(i => new GeoPoint(80 + 30 * Math.Cos(i * Math.PI / 36), 30 * Math.Sin(i * Math.PI / 36)))
                .Select(p => Geo.Orthographic(p, center)).ToArray();
            int first = Array.FindIndex(ring, v => v.Z >= 0);
            Expect(first >= 0 && ring.Any(v => v.Z < 0), "test ring should straddle the horizon");
            var clipped = GlobeCanvas.ClipToFront(ring, first);
            Expect(clipped.Count > 10, "clipped outline is empty");
            Expect(clipped.All(p => p.X * p.X + p.Y * p.Y <= 1 + 1e-9), "a clipped point is outside the globe");
            Expect(clipped.Max(p => p.X) > 0.99, "the cut should follow the globe's edge");
        });

        // ----- Data -----

        await Check("world outlines", () =>
        {
            Expect(WorldData.Land.Count >= 40, $"{WorldData.Land.Count} land outlines");
            foreach (var o in WorldData.Land.Concat(WorldData.Lakes))
            {
                Expect(o.Points.Count >= 4, $"{o.Name} has too few points");
                Expect(o.Points.All(p => p.Lon >= -180 && p.Lon <= 180 && p.Lat >= -90 && p.Lat <= 90), $"{o.Name} has a point off the Earth");
                Expect(o.Dense.Count >= o.Points.Count, $"{o.Name} densify lost points");
            }
            Expect(WorldData.Land.Select(o => o.Name).Distinct().Count() == WorldData.Land.Count, "two outlines share a name");
        });

        await Check("cities and labels", () =>
        {
            Expect(WorldData.Cities.Count >= 60, "need at least 60 cities");
            Expect(WorldData.Cities.All(c => c.Rank is >= 1 and <= 3 && Math.Abs(c.Lat) <= 85 && Math.Abs(c.Lon) <= 180), "a city has a bad rank or position");
            Expect(WorldData.Cities.Select(c => c.Name).Distinct().Count() == WorldData.Cities.Count, "two cities share a name");
            Expect(WorldData.Labels.Count(l => l.Kind == LabelKind.Continent) == 7, "seven continents");
        });

        await Check("sample places, lists and tours", () =>
        {
            Expect(SamplePlaces.All.Count >= 20, "need at least 20 sample places");
            Expect(SamplePlaces.All.Select(p => p.Id).Distinct().Count() == SamplePlaces.All.Count, "two places share an id");
            foreach (var p in SamplePlaces.All)
            {
                Expect(Math.Abs(p.Lat) <= 85 && Math.Abs(p.Lon) <= 180, $"{p.Name} is off the map");
                Expect(p.Description.Length > 20 && p.Area.Length > 0, $"{p.Name} needs an area and a description");
                Expect(p.ViewRadius >= Camera.MinRadius && p.ViewRadius <= Camera.MaxRadius, $"{p.Name} flies to an impossible zoom");
                Expect(p.Facts.All(f => f.Contains('|')), $"{p.Name} has a fact without a label");
            }
            Expect(SamplePlaces.Lists.All(l => l.Places.Count >= 3 && l.Places.All(SamplePlaces.All.Contains)), "a list has an unknown or too few places");
            Expect(SamplePlaces.Tours.All(t => t.Stops.Count >= 4 && t.Stops.Distinct().Count() == t.Stops.Count), "a tour repeats a stop or is too short");
            double ny = Geo.Distance(SamplePlaces.Liberty.Point, SamplePlaces.TimesSquare.Point) / Geo.MetersPerMile;
            Expect(ny > 2 && ny < 8, $"Statue of Liberty to Times Square is {ny:N1} mi");
        });

        await Check("search", () =>
        {
            Expect(SamplePlaces.Search("eiffel").First().Place == SamplePlaces.Eiffel, "eiffel");
            Expect(SamplePlaces.Search("TOKYO").Any(h => h.Name == "Tokyo"), "case-insensitive city search");
            Expect(SamplePlaces.Search("japan").Count() >= 3, "search by country");
            Expect(!SamplePlaces.Search("   ").Any(), "blank search");
            Expect(!SamplePlaces.Search("zzzz").Any(), "nonsense search");
        });

        await Check("every module has a unique key and coming-soon details", () =>
        {
            Expect(ModuleCatalog.All.Select(m => m.Key).Distinct().Count() == ModuleCatalog.All.Count(), "duplicate keys");
            foreach (var m in ModuleCatalog.All.Where(m => m.IsComingSoon))
                Expect(m.Features.Length >= 4 && m.Description.Length > 40, $"{m.Title} needs a description and features");
        });

        // ----- Pages -----

        foreach (var mode in new[] { AppTheme.Light, AppTheme.Dark })
        {
            App.ApplyTheme(mode);
            foreach (var module in ModuleCatalog.All)
                await Check($"{mode}: open {module.Title}", async () =>
                {
                    window.GoTo(module.Key, force: true);
                    await Idle();
                    Expect(window.CurrentPage != null, "no page");
                });

            await Check($"{mode}: Earth draws the world", async () =>
            {
                window.Camera.Set(new GeoPoint(-40, 28), 300);
                var earth = await Open<EarthView>(window, "earth");
                await Idle();
                Expect(earth.Globe.ActualWidth > 200, "globe wasn't laid out");
                Expect(earth.Globe.OutlinesDrawn >= 10, $"only {earth.Globe.OutlinesDrawn} outlines drawn facing the Atlantic");
                Expect(earth.Globe.PinsDrawn >= 5, $"only {earth.Globe.PinsDrawn} pins drawn");
                Expect(earth.Globe.LabelsDrawn > 0, "no labels drawn");
            });

            await Check($"{mode}: Maps draws the world", async () =>
            {
                window.Camera.Set(new GeoPoint(-40, 28), 300);
                var maps = await Open<MapsView>(window, "maps");
                await Idle();
                Expect(maps.Map.ActualWidth > 200, "map wasn't laid out");
                Expect(maps.Map.OutlinesDrawn >= WorldData.Land.Count, $"{maps.Map.OutlinesDrawn} outlines drawn");
                Expect(maps.Map.PinsDrawn >= 4, $"only {maps.Map.PinsDrawn} pins drawn");
            });
        }

        await Check("Earth: screen and globe agree", async () =>
        {
            var earth = await Open<EarthView>(window, "earth");
            var g = earth.Globe;
            foreach (var p in SamplePlaces.All)
            {
                g.FlyTo(p);
                await Idle();
                var at = g.ToScreen(p.Point) ?? throw new InvalidOperationException($"{p.Name} is hidden after flying to it");
                Expect(Near(at.X, g.ActualWidth / 2, 1) && Near(at.Y, g.ActualHeight / 2, 1), $"{p.Name} isn't in the middle after flying to it");
                var back = g.FromScreen(at) ?? throw new InvalidOperationException("nothing under the middle");
                Expect(Geo.Distance(back, p.Point) < 50, $"{p.Name}: the middle of the screen is {Geo.Distance(back, p.Point):N0} m away");
                Expect(g.Selected == p && earth.CardShown, $"{p.Name}: card not shown");
                Expect(g.HitPin(new Point(at.X, at.Y - 18)) == p, $"{p.Name}: clicking its pin doesn't pick it");
            }
        });

        await Check("Earth: zoom keeps the point under the mouse", async () =>
        {
            var earth = await Open<EarthView>(window, "earth");
            var g = earth.Globe;
            window.Camera.Set(new GeoPoint(-40, 28), 320);
            g.InvalidateVisual();
            var at = new Point(g.ActualWidth / 2 + 120, g.ActualHeight / 2 - 60);
            var before = g.FromScreen(at) ?? throw new InvalidOperationException("nothing under the test point");
            g.ZoomBy(2, at);
            var after = g.FromScreen(at) ?? throw new InvalidOperationException("nothing under the test point after zooming");
            Expect(Geo.Distance(before, after) < 60_000, $"moved {Geo.Distance(before, after) / 1000:N0} km while zooming");
            Expect(Near(window.Camera.Radius, 640, 1), "zoom factor");
            g.ZoomBy(1e-6);
            Expect(window.Camera.Radius == Camera.MinRadius, "zoom out stops at the minimum");
            await Idle();
        });

        await Check("Earth: tabs, search, tours, grid", async () =>
        {
            var earth = await Open<EarthView>(window, "earth");
            earth.ShowTab("Places");
            Expect(earth.Tab == "Places", "Places tab");
            earth.ShowTab("Tours");
            earth.SearchBox.Text = "fuji";
            Expect(earth.SearchBox.ResultCount == 1, "search for fuji");
            earth.SearchBox.Text = "";
            var tour = SamplePlaces.Tours[0];
            earth.PlayTour(tour);
            await Idle();
            Expect(earth.PlayingTour == tour && earth.TourStop == 0 && earth.Globe.Selected == tour.Stops[0], "tour didn't start at stop 1");
            earth.Step(1);
            await Idle();
            Expect(earth.TourStop == 1 && earth.Globe.Selected == tour.Stops[1], "next stop");
            earth.Step(-5);
            Expect(earth.TourStop == 0, "previous stops past the start");
            for (int i = 0; i < tour.Stops.Count; i++) earth.Step(1);
            Expect(earth.PlayingTour == null, "the tour should end after the last stop");
            earth.Globe.ShowGrid = true;
            await Idle();
            earth.Globe.ShowGrid = false;
            foreach (var style in Enum.GetValues<MapStyle>()) { earth.Globe.WorldStyle = style; await Idle(); }
            earth.Globe.WorldStyle = MapStyle.Satellite;
        });

        await Check("Earth: up close and at the poles", async () =>
        {
            var earth = await Open<EarthView>(window, "earth");
            foreach (var (c, r) in new[] { (new GeoPoint(0, 89.9), 300.0), (new GeoPoint(0, -89.9), 300.0), (new GeoPoint(179.9, 0), 300.0), (new GeoPoint(-112, 36), Camera.MaxRadius) })
            {
                window.Camera.Set(c, r);
                earth.Globe.InvalidateVisual();
                await Idle();
            }
            window.Camera.Set(new GeoPoint(0, -89.9), 300);
            earth.Globe.InvalidateVisual();
            await Idle();
            Expect(earth.Globe.OutlinesDrawn >= 1, "Antarctica should show from above the South Pole");
        });

        await Check("Maps: screen and map agree, wrapping and zoom", async () =>
        {
            var maps = await Open<MapsView>(window, "maps");
            var m = maps.Map;
            foreach (var p in SamplePlaces.All)
            {
                m.FlyTo(p);
                await Idle();
                var at = m.ToScreen(p.Point) ?? throw new InvalidOperationException($"{p.Name} not on the map");
                Expect(Near(at.X, m.ActualWidth / 2, 1) && Near(at.Y, m.ActualHeight / 2, 1), $"{p.Name} isn't in the middle");
                var back = m.FromScreen(at) ?? throw new InvalidOperationException("nothing under the middle");
                Expect(Geo.Distance(back, p.Point) < 50, $"{p.Name}: middle is {Geo.Distance(back, p.Point):N0} m away");
                Expect(maps.CardShown, $"{p.Name}: card not shown");
            }
            window.Camera.Set(new GeoPoint(179, 20), 400);
            m.InvalidateVisual();
            await Idle();
            var east = m.ToScreen(new GeoPoint(-179, 20)) ?? throw new InvalidOperationException("no wrap");
            Expect(Near(east.X - m.ActualWidth / 2, 2 * 400 * 2 * Math.PI / 360, 1), "the map doesn't wrap across 180°");
            window.Camera.Set(new GeoPoint(-98, 39), 2000);
            var at2 = new Point(m.ActualWidth / 2 - 150, m.ActualHeight / 2 + 80);
            var before = m.FromScreen(at2)!.Value;
            m.ZoomBy(2, at2);
            var after = m.FromScreen(at2)!.Value;
            Expect(Geo.Distance(before, after) < 100, $"zooming moved the map {Geo.Distance(before, after):N0} m under the mouse");
            Expect(m.ZoomLevel > 5, $"zoom level {m.ZoomLevel:F1}");
            await Idle();
        });

        await Check("fitting places takes the short way around", () =>
        {
            var pts = SamplePlaces.Favorites.Places.Select(p => p.Point).ToList();
            var (center, _) = MapCanvas.FitView(pts, 600, 400);
            Expect(Math.Abs(center.Lon) > 140, $"Favorites (California to Japan and Sydney) should center on the Pacific, not {center.Lon:F0}°");
            var (one, r) = MapCanvas.FitView([SamplePlaces.Eiffel.Point], 600, 400);
            Expect(Geo.Distance(one, SamplePlaces.Eiffel.Point) < 1 && r > 60_000, "a single place");
        });

        await Check("Maps: styles, lists and search", async () =>
        {
            var maps = await Open<MapsView>(window, "maps");
            foreach (var style in Enum.GetValues<MapStyle>()) { maps.SetStyle(style); await Idle(); Expect(maps.Map.WorldStyle == style, $"{style} style"); }
            maps.SetStyle(MapStyle.Default);
            foreach (var l in SamplePlaces.Lists)
            {
                maps.ShowList(l);
                await Idle();
                foreach (var p in l.Places)
                {
                    var at = maps.Map.ToScreen(p.Point) ?? throw new InvalidOperationException("off the map");
                    Expect(at.X > 0 && at.Y > 0 && at.X < maps.Map.ActualWidth && at.Y < maps.Map.ActualHeight, $"{l.Name}: {p.Name} isn't in view after fitting the list");
                }
            }
            maps.SearchBox.Text = "grand canyon";
            Expect(maps.SearchBox.ResultCount == 1, "search for grand canyon");
            maps.SearchBox.Text = "";
        });

        await Check("Saved: filters and mini maps", async () =>
        {
            var saved = await Open<SavedView>(window, "saved");
            Expect(saved.Shown.Count() == SamplePlaces.Lists.Count, "All shows every list");
            saved.SetFilter("Want to go");
            Expect(saved.Shown.Single() == SamplePlaces.WantToGo, "Want to go filter");
            saved.SetFilter("All");
            await Idle();
        });

        await Check("Switching pages keeps the camera", async () =>
        {
            window.Camera.Set(SamplePlaces.TajMahal.Point, 5000);
            var earth = await Open<EarthView>(window, "earth");
            var maps = await Open<MapsView>(window, "maps");
            Expect(Geo.Distance(window.Camera.Center, SamplePlaces.TajMahal.Point) < 10, "camera moved when switching pages");
            Expect(maps.Map.ToScreen(SamplePlaces.TajMahal.Point) is Point p && Near(p.X, maps.Map.ActualWidth / 2, 1), "Maps isn't looking at the same place");
            window.ShowOnEarth(SamplePlaces.Fuji);
            await Idle();
            Expect(window.CurrentPage is EarthView e2 && e2.Globe.Selected == SamplePlaces.Fuji, "Show on Earth");
            window.ShowOnMap(SamplePlaces.Petra);
            await Idle();
            Expect(window.CurrentPage is MapsView m2 && m2.Map.Selected == SamplePlaces.Petra, "Show on Maps");
        });

        Write(_failures == 0 ? "All checks passed." : $"{_failures} check(s) failed.");
        _watchdog?.Dispose();
        return _failures;
    }
}

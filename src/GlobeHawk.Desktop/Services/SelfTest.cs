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

    /// <summary>A solid 256 × 256 PNG, standing in for a downloaded map tile.</summary>
    private static byte[] FakeTile(System.Windows.Media.Color color)
    {
        var pixels = new int[256 * 256];
        Array.Fill(pixels, (color.A << 24) | (color.R << 16) | (color.G << 8) | color.B);
        var bmp = System.Windows.Media.Imaging.BitmapSource.Create(256, 256, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, 256 * 4);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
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

        await Check("holiday data", () =>
        {
            var all = HolidayData.Countries;
            Expect(all.Count == 242, $"{all.Count} places");
            Expect(HolidayData.Faiths.Count >= 17, $"{HolidayData.Faiths.Count} faiths");
            int days = all.Sum(c => c.HolidayCount);
            Expect(days > 5000, $"only {days} holidays");
            Expect(all.Count(c => c.FlagUri != null) >= 238, $"only {all.Count(c => c.FlagUri != null)} flags");
            Expect(all.Select(c => c.Key).Distinct().Count() == all.Count, "two places share a key");
            foreach (var c in all)
            {
                Expect(c.Name.Length > 0 && c.Continent.Length > 0 && c.Status.Length > 0, $"{c.Key} is missing facts");
                Expect(c.Group is "recognized" or "unrecognized", $"{c.Name}: group {c.Group}");
                foreach (var list in new[] { c.Public, c.Religious, c.Observances })
                    Expect(list.Zip(list.Skip(1)).All(p => p.First.Date <= p.Second.Date), $"{c.Name}: holidays out of order");
                foreach (var h in c.All)
                {
                    Expect(h.Date.Year == HolidayData.Year, $"{c.Name}: {h} isn't in {HolidayData.Year}");
                    Expect(h.Explainer.Type.Length > 0 && h.Explainer.About.Length > 20, $"{c.Name}: {h.Name} has no explainer");
                }
                Expect(c.Religious.All(h => h.Kind == HolidayKind.Religious) && c.Observances.All(h => h.IsObservance), $"{c.Name}: wrong section");
            }
            var us = HolidayData.Find("US")!;
            Expect(us.Zones.Count == 7 && us.Public.Any(h => h.Name.Contains("Independence")) && us.Religious.Any(h => h.Name == "Christmas Day"), "United States");
            Expect(us.Religious.First(h => h.Name == "Christmas Day").Faith?.Key == "christian", "Christmas is Christian");
            var jp = HolidayData.Find("JP")!;
            Expect(jp.Observances.Any(h => h.Name == "Hatsumode" && h.Faith?.Key == "shinto"), "Hatsumode is a Shinto observance in Japan");
            foreach (var key in new[] { "FR", "NO" })
            {
                var c = HolidayData.Find(key)!;
                Expect(c.IsRecognized && c.Continent == "Europe" && c.Capital != null && c.Currency != null && c.Languages.Count > 0, $"{c.Name}'s facts");
                Expect(c.Observances.Any(h => h.Name == "Christmas Eve"), $"{c.Name} should have Europe's observances");
            }
            Expect(HolidayData.Find("IN")!.All.Any(h => h.Faith?.Key == "sikh") && HolidayData.Find("GB")!.All.Any(h => h.Faith?.Key == "wicca"), "Sikh and Pagan observances");
            Expect(us.NextOfficial(new DateOnly(2026, 12, 5))?.Name == "Christmas Day", $"next US holiday after Dec 5 is {us.NextOfficial(new DateOnly(2026, 12, 5))?.Name}");
            Expect(us.NextOfficial(new DateOnly(2027, 1, 2)) == null, "no next holiday outside 2026");
        });

        await Check("holiday formatting and time zones", () =>
        {
            Expect(HolidayData.FormatPopulation(14645468) == "15 million" && HolidayData.FormatPopulation(5096159) == "5.1 million" && HolidayData.FormatPopulation(328239523) == "328 million", HolidayData.FormatPopulation(5096159));
            Expect(HolidayData.FormatPopulation(33400) == "33k" && HolidayData.FormatPopulation(null) == "—" && HolidayData.FormatPopulation(50) == "50", "small populations");
            Expect(HolidaysView.OffsetLabel(TimeSpan.FromHours(-5)) == "GMT-5" && HolidaysView.OffsetLabel(new TimeSpan(5, 30, 0)) == "GMT+5:30" && HolidaysView.OffsetLabel(TimeSpan.Zero) == "GMT", "offset labels");
            Expect(HolidaysView.ZoneLabel("America/Argentina/Buenos_Aires") == "Argentina / Buenos Aires", HolidaysView.ZoneLabel("America/Argentina/Buenos_Aires"));
            Expect(HolidaysView.FindZone("America/New_York") != null && HolidaysView.FindZone("Asia/Kolkata") != null, "common zones");
            var zones = HolidayData.Countries.SelectMany(c => c.Zones).Distinct().ToList();
            int found = zones.Count(z => HolidaysView.FindZone(z) != null);
            Write($"INFO  {found} of {zones.Count} time zones found on this PC");
            Expect(found >= zones.Count * 0.9, $"only {found} of {zones.Count} time zones found");
        });

        await Check("country borders", () =>
        {
            Expect(HolidayData.At(new GeoPoint(2.35, 48.86))?.Key == "FR", "Paris is in France");
            Expect(HolidayData.At(new GeoPoint(-75.16, 39.95))?.Key == "US", "Philadelphia is in the United States");
            Expect(HolidayData.At(new GeoPoint(139.69, 35.69))?.Key == "JP", "Tokyo is in Japan");
            Expect(HolidayData.At(new GeoPoint(-77.04, -12.05))?.Key == "PE", "Lima is in Peru");
            Expect(HolidayData.At(new GeoPoint(-30, 0)) == null, "the middle of the Atlantic isn't a country");
            foreach (var c in HolidayData.Countries.Where(c => c.Shapes.Count > 0))
                Expect(c.ViewRadius >= 260 && Math.Abs(c.Center.Lat) <= 80, $"{c.Name}: center or zoom");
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

        // ----- Tiles, imagery and online search (with a fake internet) -----

        await Check("tile addresses", () =>
        {
            Expect(TileSources.Streets.UrlFor(3, 4, 5, null) == "https://tile.openstreetmap.org/3/4/5.png", TileSources.Streets.UrlFor(3, 4, 5, null));
            Expect(TileSources.Terrain.UrlFor(2, 1, 1, null) == "https://c.tile.opentopomap.org/2/1/1.png", TileSources.Terrain.UrlFor(2, 1, 1, null));
            Expect(TileSources.BlueMarble.UrlFor(2, 3, 1, null).EndsWith("/2/1/3.jpeg"), "GIBS tiles are z/y/x");
            Expect(TileSources.Clouds.UrlFor(1, 0, 0, null).Contains("/" + TileSource.ImageryDate + "/"), "clouds use yesterday's date");
            Expect(TileSources.SatelliteHd.UrlFor(1, 0, 0, "a b").EndsWith("?key=a%20b"), "keys are escaped");
            string fires = TileSources.Fires.UrlFor(0, 0, 0, "K");
            Expect(fires.Contains("BBOX=-20037508.343,-20037508.343,20037508.343,20037508.343"), fires);
            string fires2 = TileSources.Fires.UrlFor(1, 1, 0, "K");
            Expect(fires2.Contains("BBOX=0,0,20037508.343,20037508.343"), fires2);
            Expect(TileService.ZoomFor(256, TileSources.Streets) == 0 && TileService.ZoomFor(256 * 1024, TileSources.Streets) == 10, "zoom for world width");
            Expect(TileService.ZoomFor(256 * 1e6, TileSources.BlueMarble) == 8, "zoom is limited by the source");
        });

        await Check("layers pick the right sources", () =>
        {
            var st = App.Settings;
            var keys = new Dictionary<string, string>(st.ApiKeys);
            bool borders = st.ShowBorders, names = st.ShowPlaceNames, traffic = st.ShowTraffic, fires = st.ShowFires;
            try
            {
                st.ApiKeys.Clear();
                st.ShowBorders = st.ShowPlaceNames = st.ShowTraffic = st.ShowFires = true;
                Expect(TileLayers.BaseFor(MapStyle.Satellite) == TileSources.BlueMarble, "free satellite without a key");
                var sat = TileLayers.For(MapStyle.Satellite);
                Expect(sat.Overlays.Contains(TileSources.Borders) && sat.Overlays.Contains(TileSources.Labels) && sat.HasLabels, "borders and names over satellite");
                Expect(!sat.Overlays.Contains(TileSources.Traffic) && !sat.Overlays.Contains(TileSources.Fires), "traffic and fires need keys");
                Expect(TileLayers.For(MapStyle.Default).Base == TileSources.Streets && TileLayers.For(MapStyle.Default).Overlays.Count == 0, "streets has no extra overlays");
                Expect(TileLayers.For(MapStyle.Simple) == TileLayers.None, "the built-in style uses no tiles");
                st.ApiKeys["MapTiler"] = "k1"; st.ApiKeys["TomTom"] = "k2"; st.ApiKeys["FIRMS"] = " ";
                Expect(TileLayers.BaseFor(MapStyle.Satellite) == TileSources.SatelliteHd && TileLayers.Name(MapStyle.Satellite) == "Satellite HD", "HD with a key");
                var withKeys = TileLayers.For(MapStyle.Default);
                Expect(withKeys.Overlays.Contains(TileSources.Traffic) && !withKeys.Overlays.Contains(TileSources.Fires), "traffic with a key; a blank key doesn't count");
                Expect(withKeys.Attribution.Contains("OpenStreetMap") && withKeys.Attribution.Contains("TomTom"), withKeys.Attribution);
            }
            finally
            {
                st.ApiKeys.Clear();
                foreach (var kv in keys) st.ApiKeys[kv.Key] = kv.Value;
                st.ShowBorders = borders; st.ShowPlaceNames = names; st.ShowTraffic = traffic; st.ShowFires = fires;
            }
        });

        var requested = new System.Collections.Concurrent.ConcurrentBag<string>();
        TileService.FakeDownloader = url => { requested.Add(url); return FakeTile(url.Contains("openstreetmap") ? System.Windows.Media.Colors.Orange : System.Windows.Media.Colors.SeaGreen); };
        try
        {
            async Task WaitFor(Func<bool> done, GeoCanvas canvas)
            {
                for (int i = 0; i < 60 && !done(); i++) { await Task.Delay(100); canvas.InvalidateVisual(); await Idle(); }
            }

            await Check("Maps draws street map tiles", async () =>
            {
                var maps = await Open<MapsView>(window, "maps");
                maps.SetStyle(MapStyle.Default);
                window.Camera.Set(SamplePlaces.GoldenGate.Point, 300_000);
                maps.Map.InvalidateVisual();
                await Idle();
                await WaitFor(() => maps.Map.TilesDrawn > 0 && maps.Map.TilesMissing == 0, maps.Map);
                Expect(maps.Map.TilesDrawn >= 4, $"{maps.Map.TilesDrawn} tiles drawn, {maps.Map.TilesMissing} missing");
                Expect(maps.Map.TilesMissing == 0, $"{maps.Map.TilesMissing} tiles still missing");
                Expect(requested.Any(u => u.StartsWith("https://tile.openstreetmap.org/")), "asked OpenStreetMap for tiles");
                Expect(maps.Map.Attribution.Contains("OpenStreetMap"), $"credits say {maps.Map.Attribution}");
                maps.SetStyle(MapStyle.Simple);
                await Idle();
                Expect(maps.Map.Attribution.Length == 0, "the built-in style needs no credits");
                maps.SetStyle(MapStyle.Default);
            });

            await Check("Earth draws satellite imagery", async () =>
            {
                var earth = await Open<EarthView>(window, "earth");
                earth.SetStyle(MapStyle.Satellite);
                window.Camera.Set(SamplePlaces.Fuji.Point, 2_000);
                earth.Globe.InvalidateVisual();
                await Idle();
                await WaitFor(() => earth.Globe.TilesDrawn > 0 && earth.Globe.TilesMissing == 0, earth.Globe);
                Expect(earth.Globe.TilesDrawn > 0, $"no imagery drawn ({earth.Globe.TilesMissing} missing)");
                Expect(requested.Any(u => u.Contains("BlueMarble_ShadedRelief")), "asked NASA for imagery");
                Expect(earth.Globe.Attribution.Contains("NASA"), $"credits say {earth.Globe.Attribution}");
                foreach (var style in new[] { MapStyle.Clouds, MapStyle.NightLights, MapStyle.Default, MapStyle.Terrain, MapStyle.Simple, MapStyle.Satellite })
                {
                    earth.SetStyle(style);
                    await Idle();
                }
            });
        }
        finally
        {
            TileService.FakeDownloader = null;
            TileService.ClearMemory();
        }

        await Check("search results from OpenStreetMap", async () =>
        {
            const string photon = """
                {"features":[
                 {"geometry":{"coordinates":[-122.4194,37.7793]},"properties":{"osm_type":"N","osm_id":123,"osm_key":"amenity","osm_value":"restaurant","name":"Zuni Cafe","housenumber":"1658","street":"Market Street","city":"San Francisco","state":"California","country":"United States","postcode":"94102","type":"house"}},
                 {"geometry":{"coordinates":[-0.1276,51.5072]},"properties":{"osm_type":"R","osm_id":65606,"osm_key":"place","osm_value":"city","name":"London","country":"United Kingdom","extent":[-0.51,51.69,0.33,51.28],"type":"city"}},
                 {"geometry":{"coordinates":[2.35,48.85]},"properties":{"street":"Rue de Rivoli","housenumber":"10","city":"Paris","country":"France","osm_key":"building","osm_value":"house"}}
                ]}
                """;
            var found = GeoSearch.ParsePhoton(photon);
            Expect(found.Count == 3, $"{found.Count} results");
            Expect(found[0].Name == "Zuni Cafe" && found[0].Kind == PlaceKind.Business && found[0].Area.StartsWith("1658 Market Street, San Francisco"), $"{found[0].Name} / {found[0].Kind} / {found[0].Area}");
            Expect(found[0].OsmUrl == "https://www.openstreetmap.org/node/123", found[0].OsmUrl ?? "no link");
            Expect(found[0].ViewRadius > found[1].ViewRadius, "a restaurant zooms in closer than a city");
            Expect(found[1].Kind == PlaceKind.City, $"London is a {found[1].Kind}");
            Expect(found[2].Name == "10 Rue de Rivoli" && found[2].Kind == PlaceKind.Address, $"{found[2].Name} / {found[2].Kind}");
            Expect(GeoSearch.ParsePhoton("{}").Count == 0 && GeoSearch.ParsePhoton(null).Count == 0, "empty responses");

            GeoSearch.FakeWeb = url => url.StartsWith("https://photon.komoot.io/api/?q=zuni") ? photon : null;
            try
            {
                var maps = await Open<MapsView>(window, "maps");
                maps.SearchBox.Text = "zuni";
                await maps.SearchBox.SearchOnlineAsync();
                Expect(maps.SearchBox.ResultCount == 3, $"{maps.SearchBox.ResultCount} results in the search box");
                maps.SearchBox.Text = "";
            }
            finally { GeoSearch.FakeWeb = null; }
        });

        await Check("What's here?", async () =>
        {
            const string nominatim = """
                {"osm_type":"way","osm_id":42,"category":"tourism","type":"attraction","name":"Pier 39","display_name":"Pier 39, The Embarcadero, San Francisco, California, United States",
                 "address":{"road":"The Embarcadero","city":"San Francisco","state":"California","country":"United States","postcode":"94133"},
                 "boundingbox":["37.8077","37.8102","-122.4113","-122.4087"]}
                """;
            var spot = new GeoPoint(-122.41, 37.809);
            var here = GeoSearch.ParseNominatim(nominatim, spot) ?? throw new InvalidOperationException("nothing parsed");
            Expect(here.Name == "Pier 39" && here.Area.StartsWith("The Embarcadero, San Francisco"), $"{here.Name} / {here.Area}");
            Expect(here.Point.Lat == spot.Lat && here.OsmUrl == "https://www.openstreetmap.org/way/42", "pinned where you clicked");
            Expect(GeoSearch.ParseNominatim("""{"error":"Unable to geocode"}""", spot) == null, "nothing here");

            GeoSearch.FakeWeb = url => url.StartsWith("https://nominatim.openstreetmap.org/reverse?") ? nominatim : null;
            try
            {
                var maps = await Open<MapsView>(window, "maps");
                await maps.Map.WhatsHereAsync(spot);
                Expect(maps.Map.Selected?.Name == "Pier 39", $"selected {maps.Map.Selected?.Name}");
                Expect(!maps.Map.Pins.Contains(maps.Map.Selected!), "a looked-up place is drawn without being a saved pin");
                await Idle();
                maps.Map.Selected = null;
            }
            finally { GeoSearch.FakeWeb = null; }
        });

        foreach (var mode in new[] { AppTheme.Light, AppTheme.Dark })
        {
            App.ApplyTheme(mode);
            await Check($"{mode}: Layers & imagery page", async () =>
            {
                var layers = await Open<LayersView>(window, "layers");
                await Idle();
                Expect(layers.CacheText.Contains("of maps on this PC"), $"cache line says {layers.CacheText}");
            });
        }
        App.ApplyTheme(AppTheme.Light);

        await Check("Saved: filters and mini maps", async () =>
        {
            var saved = await Open<SavedView>(window, "saved");
            Expect(saved.Shown.Count() == SamplePlaces.Lists.Count, "All shows every list");
            saved.SetFilter("Want to go");
            Expect(saved.Shown.Single() == SamplePlaces.WantToGo, "Want to go filter");
            saved.SetFilter("All");
            await Idle();
        });

        foreach (var mode in new[] { AppTheme.Light, AppTheme.Dark })
        {
            App.ApplyTheme(mode);
            await Check($"{mode}: World holidays page", async () =>
            {
                var hv = await Open<HolidaysView>(window, "holidays");
                hv.ShowGlobe(false);
                await Idle();
                Expect(hv.Selected?.Key == "US", "starts on the United States");
                Expect(hv.ClockCount == 7, $"{hv.ClockCount} clocks for the United States");
                Expect(hv.FirstClockText is string t && t.EndsWith("M"), $"clock shows {hv.FirstClockText}");
                Expect(hv.Map.OutlinesDrawn >= 30, $"only {hv.Map.OutlinesDrawn} countries drawn on the map");
                Expect(hv.HolidayRows == hv.Selected!.HolidayCount, $"{hv.HolidayRows} rows for {hv.Selected.HolidayCount} holidays");
                hv.ShowGlobe(true);
                await Idle();
                Expect(hv.Globe.OutlinesDrawn >= 30, $"only {hv.Globe.OutlinesDrawn} countries drawn on the globe");
                hv.ShowGlobe(false);
            });
        }

        await Check("World holidays: filters, search and selecting", async () =>
        {
            var hv = await Open<HolidaysView>(window, "holidays");
            int total = HolidayData.Countries.Count;
            hv.SetFilters("all", "All", "");
            Expect(hv.ShownCount == total, $"all shows {hv.ShownCount}");
            hv.SetFilters("recognized", "Europe", "");
            Expect(hv.ShownCount == HolidayData.Countries.Count(c => c.IsRecognized && c.Continent == "Europe"), "recognized in Europe");
            Expect(hv.Map.Countries!.HitTest(new GeoPoint(2.35, 48.86))?.Key == "FR", "France can be clicked");
            Expect(hv.Map.Countries!.HitTest(new GeoPoint(139.69, 35.69)) == null, "Japan is filtered out and can't be clicked");
            hv.SetFilters("unrecognized", "All", "");
            Expect(hv.ShownCount == HolidayData.Countries.Count(c => !c.IsRecognized) && hv.ShownCount > 0, "unrecognized");
            hv.SetFilters("all", "All", "zzzz");
            Expect(hv.ShownCount == 0, "nonsense search");
            hv.SetFilters("all", "All", "japan");
            Expect(hv.ShownCount == 1, $"search for japan shows {hv.ShownCount}");
            hv.SetFilters("all", "All", "");

            var jp = HolidayData.Find("JP")!;
            hv.Select(jp, fly: true);
            await Idle();
            Expect(hv.Selected == jp && hv.Map.Countries!.Selected == jp, "select Japan");
            var at = hv.Map.ToScreen(jp.Center)!.Value;
            Expect(Near(at.X, hv.Map.ActualWidth / 2, 1) && Near(at.Y, hv.Map.ActualHeight / 2, 1), "the map flew to Japan");
            Expect(hv.ToggleHoliday("Hatsumode") && hv.HolidayOpen, "open Hatsumode");
            Expect(hv.ToggleHoliday("Hatsumode") && !hv.HolidayOpen, "clicking it again closes it");
            Expect(!hv.ToggleHoliday("Not a holiday"), "missing holiday");
        });

        await Check("World holidays: every place opens", async () =>
        {
            var hv = await Open<HolidaysView>(window, "holidays");
            foreach (var c in HolidayData.Countries)
            {
                hv.Select(c, fly: false);
                Expect(hv.HolidayRows == c.HolidayCount, $"{c.Name}: {hv.HolidayRows} rows for {c.HolidayCount} holidays");
                var first = c.All.FirstOrDefault();
                if (first != null) Expect(hv.ToggleHoliday(first.Name) && hv.HolidayOpen, $"{c.Name}: couldn't open {first.Name}");
            }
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

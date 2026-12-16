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

        // ----- Directions, Explore nearby, My location, Measure (with a fake internet) -----

        await Check("distance, area and time formatting", () =>
        {
            var square = new List<GeoPoint> { new(0, 0), new(1, 0), new(1, 1), new(0, 1) };
            double km2 = Geo.Area(square) / 1e6;
            Expect(Near(km2, 12_364, 150), $"a 1° square at the equator is {km2:N0} km²");
            Expect(Near(Geo.Area(square.AsEnumerable().Reverse().ToList()), Geo.Area(square), 1), "either winding gives the same area");
            var dateLine = new List<GeoPoint> { new(179.5, 0), new(-179.5, 0), new(-179.5, 1), new(179.5, 1) };
            Expect(Near(Geo.Area(dateLine) / 1e6, km2, 150), "area across the date line");
            Expect(Near(Geo.PathLength(square), Geo.Distance(square[0], square[1]) * 3, 2000), "path length");
            Expect(Geo.FormatDuration(3900) == "1 hr 5 min" && Geo.FormatDuration(600) == "10 min" && Geo.FormatDuration(7200) == "2 hr", Geo.FormatDuration(3900));
            Expect(Geo.FormatArea(4046.86 * 10).StartsWith("10.0 acres"), Geo.FormatArea(4046.86 * 10));
            var samples = Elevation.Sample(new List<GeoPoint> { new(0, 0), new(1, 0), new(2, 0) }, 5);
            Expect(samples.Count == 5 && Near(samples[2].Lon, 1, 0.01) && Near(samples[4].Lon, 2, 0.01), "evenly spaced samples");
        });

        const string osrm = """
            {"code":"Ok","routes":[
             {"distance":1000,"duration":150,"geometry":{"coordinates":[[-122.42,37.77],[-122.415,37.775],[-122.41,37.78]]},"legs":[{"steps":[
              {"maneuver":{"type":"depart","location":[-122.42,37.77]},"name":"Market Street","distance":600,"duration":90},
              {"maneuver":{"type":"turn","modifier":"left","location":[-122.415,37.775]},"name":"5th Street","ref":"","distance":400,"duration":60},
              {"maneuver":{"type":"arrive","modifier":"right","location":[-122.41,37.78]},"name":"5th Street","distance":0,"duration":0}]}]},
             {"distance":1300,"duration":200,"geometry":{"coordinates":[[-122.42,37.77],[-122.42,37.78],[-122.41,37.78]]},"legs":[{"steps":[
              {"maneuver":{"type":"depart","location":[-122.42,37.77]},"name":"Van Ness Avenue","ref":"US 101","distance":1300,"duration":200},
              {"maneuver":{"type":"arrive","location":[-122.41,37.78]},"name":"","distance":0,"duration":0}]}]}]}
            """;

        await Check("directions: routes, turns and flights", () =>
        {
            var routes = Routing.Parse(osrm, TravelMode.Drive);
            Expect(routes.Count == 2 && routes[0].Points.Count == 3 && routes[0].Steps.Count == 3, $"{routes.Count} routes");
            Expect(routes[0].Steps[0].Instruction == "Head out on Market Street", routes[0].Steps[0].Instruction);
            Expect(routes[0].Steps[1].Instruction == "Turn left onto 5th Street", routes[0].Steps[1].Instruction);
            Expect(routes[0].Steps[2].Instruction.StartsWith("Arrive at your destination (on the right)"), routes[0].Steps[2].Instruction);
            Expect(routes[0].Via == "via Market Street and 5th Street", routes[0].Via);
            Expect(routes[1].Via == "via Van Ness Avenue (US 101)", routes[1].Via);
            Expect(Routing.Instruction("roundabout", "", "Main St", 2, TravelMode.Drive) == "At the roundabout, take exit 2 onto Main St", "roundabout");
            Expect(Routing.Instruction("off ramp", "slight right", "Exit 4", 0, TravelMode.Drive) == "Take the exit on the right onto Exit 4", "off ramp");
            Expect(Routing.UrlFor(TravelMode.Bike, [new(1, 2), new(3, 4)]) == "https://routing.openstreetmap.de/routed-bike/route/v1/bike/1,2;3,4?overview=full&geometries=geojson&steps=true&alternatives=true", Routing.UrlFor(TravelMode.Bike, [new(1, 2), new(3, 4)]));
            bool threw = false;
            try { Routing.Parse("""{"code":"NoRoute","routes":[]}""", TravelMode.Drive); } catch (RoutingException ex) { threw = ex.Message.Contains("Fly"); }
            Expect(threw, "no route suggests flying");
            var flight = Routing.Flight([new GeoPoint(-73.78, 40.64), new GeoPoint(-0.45, 51.47)]);
            Expect(Near(flight.Meters / 1000, 5540, 60) && flight.Seconds > 7 * 3600 && flight.Seconds < 9 * 3600, $"JFK to Heathrow {flight.Meters / 1000:N0} km in {Geo.FormatDuration(flight.Seconds)}");
        });

        Routing.FakeWeb = url => url.StartsWith("https://routing.openstreetmap.de/routed-car/") ? osrm : null;
        try
        {
            await Check("Directions page", async () =>
            {
                window.GoTo("directions", force: true);
                await Idle();
                var maps = window.CurrentPage as MapsView ?? throw new InvalidOperationException("directions page not shown");
                var d = maps.Directions ?? throw new InvalidOperationException("no directions panel");
                d.SetMode(TravelMode.Drive);
                await d.SetTrip("Ferry Building", new GeoPoint(-122.42, 37.77), "Civic Center", new GeoPoint(-122.41, 37.78));
                await Idle();
                Expect(d.Routes.Count == 2, $"{d.Routes.Count} routes ({d.Message})");
                Expect(maps.Map.Shapes.Count == 2 && maps.Map.Pins.Count == 2, $"{maps.Map.Shapes.Count} lines and {maps.Map.Pins.Count} pins on the map");
                d.Choose(1);
                Expect(d.Chosen == 1 && maps.Map.Shapes.Last().Points == d.Routes[1].Points, "the chosen route is drawn on top");
                d.SetMode(TravelMode.Transit);
                await d.Pending!;
                Expect(d.Routes.Count == 0 && d.Message.Contains("Transit style"), $"transit says: {d.Message}");
                d.SetMode(TravelMode.Fly);
                await d.Pending!;
                Expect(d.Routes.Count == 1 && d.Routes[0].Mode == TravelMode.Fly, "a flight");
                d.SetMode(TravelMode.Walk);
                await d.Pending!;
                Expect(d.Routes.Count == 0 && d.Message.Contains("internet"), $"walking with no service says: {d.Message}");
                d.SetMode(TravelMode.Drive);
                await d.Pending!;
                maps.ShowHome();
                Expect(maps.Map.Shapes.Count == 0 && maps.Map.Pins == SamplePlaces.All && maps.Directions == null, "closing Directions clears the map");

                window.ShowListOnMap(SamplePlaces.RoadTrip);
                await Idle();
                if (window.CurrentPage is MapsView m2)
                {
                    await m2.ShowDirections().SetStops(SamplePlaces.RoadTrip.Places);
                    Expect(m2.Map.Pins.Count == SamplePlaces.RoadTrip.Places.Count, "every stop of the trip is pinned");
                    m2.ShowHome();
                }
            });
        }
        finally { Routing.FakeWeb = null; App.Settings.TravelMode = "Drive"; }

        await Check("Explore nearby", async () =>
        {
            const string overpass = """
                {"elements":[
                 {"type":"node","id":1,"lat":37.7760,"lon":-122.4170,"tags":{"amenity":"cafe","name":"Blue Bottle","opening_hours":"Mo-Fr 07:00-17:00","website":"https://example.com","addr:housenumber":"66","addr:street":"Mint Plaza"}},
                 {"type":"way","id":2,"center":{"lat":37.7700,"lon":-122.4300},"tags":{"amenity":"cafe","name":"Far Cafe"}},
                 {"type":"node","id":3,"lat":37.7750,"lon":-122.4180,"tags":{"amenity":"cafe"}},
                 {"type":"node","id":4,"lat":37.7751,"lon":-122.4181,"tags":{"shop":"coffee","brand":"Peet's"}}
                ]}
                """;
            var coffee = Nearby.Find("coffee")!;
            var center = new GeoPoint(-122.418, 37.775);
            Expect(Nearby.QueryFor(coffee, center, 1000).Contains("node[amenity=cafe](around:1000,37.775,-122.418);"), Nearby.QueryFor(coffee, center, 1000));
            var found = Nearby.Parse(overpass, center, coffee);
            Expect(found.Count == 3, $"{found.Count} places (unnamed ones are skipped)");
            Expect(found[0].Name == "Peet's" && found[^1].Name == "Far Cafe", "nearest first");
            var bb = found.Single(p => p.Name == "Blue Bottle");
            Expect(bb.Facts.Contains("Hours|Mo-Fr 07:00-17:00") && bb.Facts.Contains("Address|66 Mint Plaza") && bb.OsmUrl == "https://www.openstreetmap.org/node/1", string.Join(" / ", bb.Facts));

            Nearby.FakeWeb = url => url.StartsWith("https://overpass-api.de/api/interpreter?data=") ? overpass : null;
            try
            {
                window.Camera.Set(center, 400_000);
                window.GoTo("nearby", force: true);
                await Idle();
                var maps = window.CurrentPage as MapsView ?? throw new InvalidOperationException("nearby page not shown");
                var n = maps.NearbyBox ?? throw new InvalidOperationException("no nearby panel");
                await n.Search(coffee);
                Expect(n.Found.Count == 3 && maps.Map.Pins.Count == 3, $"{n.Found.Count} found ({n.Message})");
                maps.Map.Selected = n.Found[0];
                await Idle();
                maps.Map.Selected = null;
                Expect(maps.NearbyBox == n, "closing a result's card goes back to the results");
                window.Camera.Set(center, 2_000);
                await n.Search(coffee);
                Expect(n.Message.Contains("Zoom in"), $"zoomed out says: {n.Message}");
                maps.ShowHome();
                Expect(maps.Map.Pins == SamplePlaces.All, "closing Explore nearby restores the pins");
            }
            finally { Nearby.FakeWeb = null; }
        });

        await Check("Measure on the map and the globe", async () =>
        {
            window.GoTo("measure", force: true);
            await Idle();
            var maps = window.CurrentPage as MapsView ?? throw new InvalidOperationException("measure page not shown");
            var m = maps.MeasureBox ?? throw new InvalidOperationException("no measure panel");
            Expect(maps.Map.MeasureMode, "clicks add points");
            m.Add(new GeoPoint(0, 0)); m.Add(new GeoPoint(1, 0)); m.Add(new GeoPoint(1, 1));
            Expect(Near(m.Length, Geo.Distance(new(0, 0), new(1, 0)) + Geo.Distance(new(1, 0), new(1, 1)), 1), "path length");
            Expect(m.Summary.EndsWith(" mi"), $"summary {m.Summary}");
            m.SetArea(true);
            Expect(Near(m.AreaSqMeters / 1e6, 6_182, 100) && m.Summary.Contains("sq mi"), $"triangle area {m.AreaSqMeters / 1e6:N0} km²: {m.Summary}");
            m.ShowElevation([10, 20, 30], [10, 40, 25, 30]);
            Expect(m.AsText().Contains("Area:"), "copy text");
            m.Undo();
            Expect(m.Points.Count == 2, "undo");
            maps.ShowHome();
            Expect(!maps.Map.MeasureMode && maps.Map.Shapes.Count == 0, "closing Measure stops measuring");

            var earth = await Open<EarthView>(window, "earth");
            earth.ToggleMeasure();
            Expect(earth.Globe.MeasureMode && earth.MeasureBox != null, "measuring on Earth");
            earth.MeasureBox!.Add(new GeoPoint(-74, 40.7)); earth.MeasureBox.Add(new GeoPoint(-0.13, 51.5));
            earth.Globe.InvalidateVisual();
            await Idle();
            Expect(Near(earth.MeasureBox.Length / Geo.MetersPerMile, 3460, 40), $"New York to London {earth.MeasureBox.Summary}");
            earth.ToggleMeasure();
            Expect(!earth.Globe.MeasureMode && earth.Globe.Shapes.Count == 0, "closed");
        });

        await Check("My location", async () =>
        {
            MyLocation.Fake = new MyLocation.Fix(new GeoPoint(-77.0365, 38.8977), 30, "a test");
            try
            {
                var maps = await Open<MapsView>(window, "maps");
                await EarthView.ShowMyLocation(maps.Map, 4_000_000);
                await Idle();
                Expect(MyLocation.Last?.Point.Lat == 38.8977, "location found");
                Expect(Geo.Distance(window.Camera.Center, MyLocation.Last!.Point) < 50, "the map went there");
                Expect(MyLocation.Describe(MyLocation.Last).Contains("accurate"), MyLocation.Describe(MyLocation.Last));
                Expect(MyLocation.Describe(new MyLocation.Fix(new GeoPoint(0, 0), 15_000, "x")).Contains("Approximate"), "approximate wording");
            }
            finally { MyLocation.Fake = null; MyLocation.Clear(); }
        });

        // ----- Your data: lists, projects, files, tours, Timeline, photos, offline, settings -----

        Library.Reset();

        await Check("your lists", () =>
        {
            Expect(Library.Lists.Count == SamplePlaces.Lists.Count, $"{Library.Lists.Count} starting lists");
            var l = Library.NewList("  Weekend  ");
            Expect(l.Name == "Weekend" && Library.Lists.Contains(l), "new list");
            Expect(Library.Toggle(l, SamplePlaces.Eiffel) && Library.Contains(l, SamplePlaces.Eiffel), "saved");
            Expect(Library.ListsWith(SamplePlaces.Eiffel).Contains(l), "lists with a place");
            Expect(!Library.Toggle(l, SamplePlaces.Eiffel) && l.Places.Count == 0, "removed again");
            Library.Toggle(l, SamplePlaces.Fuji);
            Expect(SavedView.AsText(l).Contains("Mount Fuji") && SavedView.AsText(l).Contains("openstreetmap.org"), SavedView.AsText(l));
            Library.Delete(l);
            Expect(!Library.Lists.Contains(l), "deleted");
        });

        string tmp = Path.Combine(Path.GetTempPath(), "GlobeHawkSelfTest");
        Directory.CreateDirectory(tmp);

        await Check("KML, KMZ and GPX files", () =>
        {
            var items = new List<ProjectItem>
            {
                new() { Kind = ItemKind.Placemark, Name = "Café & bar", Description = "Line one", Color = "#E0464E", Points = [new(2.35, 48.86)] },
                new() { Kind = ItemKind.Path, Name = "Walk", Color = "#1A73E8", Points = [new(2.35, 48.86), new(2.36, 48.87), new(2.37, 48.865)] },
                new() { Kind = ItemKind.Shape, Name = "Park", Color = "#1E8E5A", Points = [new(2.3, 48.8), new(2.31, 48.8), new(2.31, 48.81), new(2.3, 48.81)] },
            };
            string kml = GeoFiles.ToKml("Paris", items, "A test");
            var back = GeoFiles.ReadKml(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(kml)), "x");
            Expect(back.Name == "Paris" && back.Items.Count == 3, $"KML round trip: {back.Items.Count} items");
            Expect(back.Items[0].Name == "Café & bar" && back.Items[0].Kind == ItemKind.Placemark && back.Items[0].Color == "#E0464E", $"{back.Items[0].Name} {back.Items[0].Color}");
            Expect(back.Items[1].Kind == ItemKind.Path && back.Items[1].Points.Count == 3, "path");
            Expect(back.Items[2].Kind == ItemKind.Shape && back.Items[2].Points.Count == 4 && Near(Geo.Area(back.Items[2].Points), Geo.Area(items[2].Points), 1), "shape (the closing point is dropped)");
            foreach (var ext in new[] { ".kmz", ".gpx", ".kml" })
            {
                string path = Path.Combine(tmp, "test" + ext);
                GeoFiles.Export(path, "Paris", items);
                var p = GeoFiles.Import(path);
                Expect(p.Items.Count == 3 && p.Items.Count(i => i.Kind == ItemKind.Placemark) == 1, $"{ext}: {p.Items.Count} items");
            }
            const string googleEarth = """
                <?xml version="1.0" encoding="UTF-8"?>
                <kml xmlns="http://www.opengis.net/kml/2.2" xmlns:gx="http://www.google.com/kml/ext/2.2"><Document><name>Trip</name>
                <Style id="s1"><LineStyle><color>ff0000ff</color></LineStyle></Style>
                <StyleMap id="m1"><Pair><key>normal</key><styleUrl>#s1</styleUrl></Pair></StyleMap>
                <Folder><name>Day 1</name>
                 <Placemark><name>Start</name><description><![CDATA[<b>Hotel</b><br>Front door]]></description><Point><coordinates>-122.4,37.8,0</coordinates></Point></Placemark>
                 <Placemark><name>Drive</name><styleUrl>#m1</styleUrl><MultiGeometry><LineString><coordinates>-122.4,37.8 -122.3,37.7</coordinates></LineString><LineString><coordinates>-122.3,37.7 -122.2,37.6</coordinates></LineString></MultiGeometry></Placemark>
                 <Placemark><name>Lake</name><Polygon><outerBoundaryIs><LinearRing><coordinates>-122.1,37.5 -122.0,37.5 -122.0,37.6 -122.1,37.5</coordinates></LinearRing></outerBoundaryIs><innerBoundaryIs><LinearRing><coordinates>-122.05,37.52 -122.04,37.52 -122.04,37.53 -122.05,37.52</coordinates></LinearRing></innerBoundaryIs></Polygon></Placemark>
                 <Placemark><name>Track</name><gx:Track><gx:coord>-122 37 10</gx:coord><gx:coord>-121.9 37.1 10</gx:coord></gx:Track></Placemark>
                </Folder></Document></kml>
                """;
            var ge = GeoFiles.ReadKml(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(googleEarth)), "x");
            Expect(ge.Name == "Trip" && ge.Items.Count == 5, $"Google Earth KML: {ge.Items.Count} items");
            Expect(ge.Items[0].Description == "Hotel\nFront door", $"description: {ge.Items[0].Description}");
            Expect(ge.Items[1].Color == "#FF0000" && ge.Items[2].Color == "#FF0000", $"style map color {ge.Items[1].Color}");
            Expect(ge.Items[3].Kind == ItemKind.Shape && ge.Items[3].Points.Count == 3, "polygon (holes ignored)");
            Expect(ge.Items[4].Kind == ItemKind.Path && ge.Items[4].Points.Count == 2, "gx:Track");
            const string gpx = """
                <gpx version="1.0" creator="x"><wpt lat="45.5" lon="-122.6"><name>Summit</name></wpt>
                <trk><name>Hike</name><trkseg><trkpt lat="45.5" lon="-122.6"/><trkpt lat="45.51" lon="-122.61"/></trkseg></trk></gpx>
                """;
            var g = GeoFiles.ReadGpx(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(gpx)), "x");
            Expect(g.Items.Count == 2 && g.Items[0].Name == "Summit" && g.Items[1].Name == "Hike", $"GPX 1.0: {g.Items.Count}");
            Expect(GeoFiles.KmlColor("7f00ff00") == "#00FF00", "KML color order");
            bool threw = false;
            try { GeoFiles.ReadKml(new MemoryStream(System.Text.Encoding.UTF8.GetBytes("<kml><Document/></kml>")), "x"); } catch (InvalidDataException) { threw = true; }
            Expect(threw, "an empty file says so");
        });

        await Check("Projects page: open a file, draw, edit", async () =>
        {
            string path = Path.Combine(tmp, "test.kml");
            var pv = await Open<ProjectsView>(window, "projects");
            var project = pv.ImportFile(path) ?? throw new InvalidOperationException("import failed");
            await Idle();
            Expect(pv.Current == project && Library.Projects[0] == project, "opened as a project");
            Expect(pv.Map.Shapes.Count == 2 && pv.Map.Pins.Count == 1, $"{pv.Map.Shapes.Count} lines/shapes and {pv.Map.Pins.Count} pins");
            pv.StartTool(ItemKind.Path);
            Expect(pv.Map.MeasureMode, "clicks draw");
            pv.ClickAt(new GeoPoint(0, 0)); pv.ClickAt(new GeoPoint(1, 0)); pv.ClickAt(new GeoPoint(1, 1));
            pv.FinishTool();
            Expect(project.Items.Count == 4 && project.Items[3].Kind == ItemKind.Path && project.Items[3].Points.Count == 3 && pv.SelectedItem == project.Items[3], "drew a path");
            pv.StartTool(ItemKind.Shape);
            pv.ClickAt(new GeoPoint(0, 0)); pv.ClickAt(new GeoPoint(1, 0));
            pv.FinishTool();
            Expect(project.Items.Count == 4, "a two-corner shape isn't kept");
            pv.StartTool(ItemKind.Placemark);
            pv.ClickAt(new GeoPoint(5, 5));
            Expect(project.Items.Count == 5 && project.Items[4].Kind == ItemKind.Placemark && pv.Tool == null && !pv.Map.MeasureMode, "placed a placemark");
            pv.Select(project.Items[1], fly: true);
            await Idle();
            Expect(pv.SelectedItem == project.Items[1], "select an item");
            pv.ShowList();
            Expect(pv.Current == null && pv.Map.Shapes.Count == 0, "back to all projects");
            Library.Delete(project);
        });

        await Check("Tours page: make and edit a tour", async () =>
        {
            var tv = await Open<ToursView>(window, "tours");
            var tour = Library.NewTour("Test tour", Library.Lists[0].Places);
            tv.Edit(tour);
            await Idle();
            Expect(tv.Editing == tour && tour.Stops.Count == Library.Lists[0].Places.Count, "editing");
            var first = tour.Stops[0];
            (tour.Stops[0], tour.Stops[1]) = (tour.Stops[1], tour.Stops[0]);
            Expect(tour.Stops[1] == first, "reorder");
            var earth = await Open<EarthView>(window, "earth");
            earth.ShowTab("Tours");
            Library.Delete(tour);
            Expect(!Library.Tours.Contains(tour), "deleted");
        });

        await Check("Timeline: import Google and GPX history", async () =>
        {
            const string onDevice = """
                {"semanticSegments":[
                 {"startTime":"2025-06-01T08:00:00.000-04:00","endTime":"2025-06-01T09:00:00.000-04:00","visit":{"topCandidate":{"semanticType":"HOME","placeLocation":{"latLng":"40.7128°, -74.0060°"}}}},
                 {"startTime":"2025-06-01T09:00:00.000-04:00","endTime":"2025-06-01T09:30:00.000-04:00","activity":{"start":{"latLng":"40.7128°, -74.0060°"},"end":{"latLng":"40.7580°, -73.9855°"},"distanceMeters":5800.5,"topCandidate":{"type":"IN_PASSENGER_VEHICLE"}}},
                 {"startTime":"2025-06-01T09:00:00.000-04:00","endTime":"2025-06-01T09:30:00.000-04:00","timelinePath":[{"point":"40.72°, -74.00°","time":"2025-06-01T09:10:00.000-04:00"},{"point":"40.74°, -73.99°","time":"2025-06-01T09:20:00.000-04:00"}]},
                 {"startTime":"2025-06-01T09:30:00.000-04:00","endTime":"2025-06-01T12:00:00.000-04:00","visit":{"topCandidate":{"semanticType":"UNKNOWN","placeLocation":{"latLng":"40.7580°, -73.9855°"}}}}
                ]}
                """;
            var r = TimelineFiles.ReadJson(onDevice);
            Expect(r.Visits.Count == 2 && r.Trips.Count == 1, $"{r.Visits.Count} visits, {r.Trips.Count} trips");
            Expect(r.Visits[0].Name == "Home" && Near(r.Visits[0].Lat, 40.7128, 1e-6) && Near(r.Visits[0].Lon, -74.006, 1e-6), "home");
            Expect(r.Trips[0].Mode == "Driving" && r.Trips[0].Points.Count == 4 && Near(r.Trips[0].Meters, 5800.5, 0.1), $"trip {r.Trips[0].Mode} {r.Trips[0].Points.Count}");
            const string iphone = """[{"startTime":"2025-06-02T10:00:00-04:00","endTime":"2025-06-02T11:00:00-04:00","visit":{"topCandidate":{"placeLocation":"geo:40.689247,-74.044502","semanticType":"Unknown"}}}]""";
            Expect(TimelineFiles.ReadJson(iphone).Visits.Single().Lon == -74.044502, "iPhone geo: format");
            const string takeout = """
                {"timelineObjects":[
                 {"placeVisit":{"location":{"latitudeE7":407484405,"longitudeE7":-739856644,"name":"Empire State Building","address":"20 W 34th St\nNew York"},"duration":{"startTimestamp":"2019-05-04T14:00:00Z","endTimestamp":"2019-05-04T15:00:00Z"}}},
                 {"activitySegment":{"startLocation":{"latitudeE7":407484405,"longitudeE7":-739856644},"endLocation":{"latitudeE7":407127753,"longitudeE7":-740059728},"duration":{"startTimestamp":"2019-05-04T15:00:00Z","endTimestamp":"2019-05-04T15:40:00Z"},"distance":4500,"activityType":"WALKING","waypointPath":{"waypoints":[{"latE7":407300000,"lngE7":-739950000}]}}}
                ]}
                """;
            var t = TimelineFiles.ReadJson(takeout);
            Expect(t.Visits.Single().Name == "Empire State Building" && t.Visits[0].Address == "20 W 34th St, New York", t.Visits[0].Address);
            Expect(t.Trips.Single().Mode == "Walking" && t.Trips[0].Points.Count == 3, "takeout trip");
            bool threw = false;
            try { TimelineFiles.ReadJson("""{"locations":[]}"""); } catch (InvalidDataException ex) { threw = ex.Message.Contains("Records.json"); }
            Expect(threw, "Records.json explains what to use instead");

            Library.ClearTimeline();
            string file = Path.Combine(tmp, "Timeline.json");
            File.WriteAllText(file, onDevice);
            var tl = await Open<TimelineView>(window, "timeline");
            Expect(tl.Import(file) == 2, "imported 2 visits");
            Expect(tl.Import(file) == 0, "importing again adds nothing");
            Expect(tl.Day == new DateTime(2025, 6, 1) || tl.Day == DateTimeOffset.Parse("2025-06-01T09:30:00-04:00").LocalDateTime.Date, $"shows {tl.Day}");
            Expect(tl.Map.Pins.Count == 2 && tl.Map.Shapes.Count == 1, $"{tl.Map.Pins.Count} pins, {tl.Map.Shapes.Count} paths");
            Expect(tl.DayItems(tl.Day!.Value).Count() == 3, "export items");
            const string gpxTrack = """<gpx><trk><type>cycling</type><trkseg><trkpt lat="45.5" lon="-122.6"><time>2025-07-04T10:00:00Z</time></trkpt><trkpt lat="45.52" lon="-122.62"><time>2025-07-04T10:30:00Z</time></trkpt></trkseg></trk></gpx>""";
            var gr = TimelineFiles.ReadGpx(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(gpxTrack)));
            Expect(gr.Trips.Single().Mode == "Cycling" && (gr.Trips[0].End - gr.Trips[0].Start).TotalMinutes == 30, "GPX ride");
            Library.ClearTimeline();
        });

        const string commons = """
            {"query":{"pages":{
             "-1":{"title":"File:Eiffel Tower at night.jpg","coordinates":[{"lat":48.8583,"lon":2.2945}],"imageinfo":[{"thumburl":"https://upload.wikimedia.org/thumb/480px-a.jpg","url":"https://upload.wikimedia.org/a.jpg","descriptionurl":"https://commons.wikimedia.org/wiki/File:a.jpg","extmetadata":{"Artist":{"value":"<a href='x'>Jane Doe</a>"},"LicenseShortName":{"value":"CC BY-SA 4.0"}}}]},
             "-2":{"title":"File:Map.svg","imageinfo":[{"thumburl":"https://upload.wikimedia.org/thumb/480px-b.png","url":"https://upload.wikimedia.org/b.svg","descriptionurl":"x"}]},
             "-3":{"title":"File:Far_away.jpg","coordinates":[{"lat":48.87,"lon":2.30}],"imageinfo":[{"thumburl":"https://upload.wikimedia.org/thumb/480px-c.jpg","url":"https://upload.wikimedia.org/c.jpg","descriptionurl":"y"}]}
            }}}
            """;
        const string mapillary = """
            {"data":[
             {"id":"111","thumb_1024_url":"https://x/1.jpg","thumb_2048_url":"https://x/1b.jpg","computed_geometry":{"type":"Point","coordinates":[2.2946,48.8584]},"captured_at":1690000000000,"computed_compass_angle":92.5,"sequence":"s1","creator":{"username":"walker"}},
             {"id":"222","thumb_1024_url":"https://x/2.jpg","geometry":{"type":"Point","coordinates":[2.2950,48.8585]},"captured_at":1690000005000,"compass_angle":95,"sequence":"s1"}
            ]}
            """;

        await Check("place photos and Street View", async () =>
        {
            var near = new GeoPoint(2.2945, 48.8583);
            var photos = Photos.ParseCommons(commons, near);
            Expect(photos.Count == 2 && photos[0].Credit == "Jane Doe" && photos[0].License == "CC BY-SA 4.0" && photos[0].Title == "Eiffel Tower at night", $"{photos.Count} photos, {photos.FirstOrDefault()?.Credit}");
            Expect(photos[1].Title == "Far away", "titles from file names");
            var street = Photos.ParseMapillary(mapillary, near);
            Expect(street.Count == 2 && street[0].Id == "111" && street[0].Heading == 92.5 && street[0].Credit == "walker" && street[1].Heading == 95, "Mapillary parsing");
            Expect(Photos.Compass(92.5) == "E" && Photos.Compass(359) == "N" && Photos.Compass(225) == "SW", "compass");
            Expect(Photos.MapillaryUrl(near, 100, "MLY|1").Contains("access_token=MLY%7C1"), "token is escaped");

            Photos.FakeWeb = url => url.StartsWith("https://commons.wikimedia.org/w/api.php") ? commons : url.StartsWith("https://graph.mapillary.com/images") ? mapillary : null;
            var keys = new Dictionary<string, string>(App.Settings.ApiKeys);
            try
            {
                App.Settings.ApiKeys.Remove("Mapillary");
                window.StreetViewAt(near);
                await Idle();
                var sv = window.CurrentPage as StreetViewView ?? throw new InvalidOperationException("Street View not shown");
                if (sv.Pending != null) await sv.Pending;
                Expect(!sv.Street && sv.Shown.Count == 2 && sv.Message.Contains("Mapillary key"), $"without a key: {sv.Shown.Count} photos, {sv.Message}");
                App.Settings.ApiKeys["Mapillary"] = "test";
                await sv.LoadAsync(near);
                Expect(sv.Street && sv.Shown.Count == 2 && sv.Index == 0, $"with a key: street {sv.Street}, {sv.Shown.Count}");
                sv.Step(1);
                Expect(sv.Index == 1, "forward along the sequence");
                sv.Step(-1);
                Expect(sv.Index == 0, "and back");
                var maps = await Open<MapsView>(window, "maps");
                maps.Map.Selected = SamplePlaces.Eiffel;
                await Idle();
            }
            finally
            {
                Photos.FakeWeb = null;
                App.Settings.ApiKeys.Clear();
                foreach (var kv in keys) App.Settings.ApiKeys[kv.Key] = kv.Value;
            }
        });

        await Check("Offline maps", async () =>
        {
            Expect(TileService.TilesFor(-180, -85, 179.99, 85, 0, 0).Count == 1, "one tile for the world at zoom 0");
            Expect(TileService.TilesFor(-180, -85, 179.99, 85, 0, 2).Count == 21, "1 + 4 + 16");
            var across = TileService.TilesFor(170, -10, -170, 10, 3, 3);
            Expect(across.Count == 4 && across.All(t => t.X is 7 or 0), $"across the date line: {string.Join(" ", across)}");
            var ov = await Open<OfflineView>(window, "offline");
            var plan = OfflineView.PlanArea(-123, 37, -122, 38, 6);
            Expect(plan.Count > 0 && plan.All(p => OfflineView.Downloadable.Contains(p.Source)), $"{plan.Count} images planned");
            TileService.FakeDownloader = _ => [1, 2, 3];
            try { Expect(await ov.RunAsync(plan, "the test area") == plan.Count, ov.StatusText); }
            finally { TileService.FakeDownloader = null; }
            ov.SetWorkOffline(true);
            Expect(TileService.LooksOffline, "working offline");
            ov.SetWorkOffline(false);
            Expect(!App.Settings.WorkOffline, "back online");
        });

        await Check("Settings, units and sharing", async () =>
        {
            await Open<SettingsView>(window, "settings");
            SettingsView.SetMetric(true);
            Expect(Geo.FormatDistance(1500) == "1.5 km" && Geo.FormatDistance(250) == "250 m" && Geo.FormatArea(2e6) == "2.0 km²" && Geo.FormatHeight(100) == "100 m", Geo.FormatDistance(1500));
            SettingsView.SetMetric(false);
            Expect(Geo.FormatDistance(1609.344 * 5) == "5.0 mi", "back to miles");
            Expect(ShareUi.Link(new GeoPoint(-74.0445, 40.6892), 15) == "https://www.openstreetmap.org/?mlat=40.68920&mlon=-74.04450#map=15/40.68920/-74.04450", ShareUi.Link(new GeoPoint(-74.0445, 40.6892), 15));
            var maps = await Open<MapsView>(window, "maps");
            await Idle();
            var shot = ShareUi.Snapshot(maps.Map);
            Expect(shot.PixelWidth == (int)(maps.Map.ActualWidth * 2), "picture of the map");
            string png = Path.Combine(tmp, "map.png");
            ShareUi.SavePng(maps.Map, png);
            Expect(new FileInfo(png).Length > 1000, "saved the picture");
        });

        try { Directory.Delete(tmp, true); } catch { }

        await Check("Home, Work and labeled places", async () =>
        {
            Library.Reset();
            var home = Library.SetLabel(PlaceLabelKind.Home, "ignored", new GeoPoint(-73.99, 40.73), "1 Main St, New York");
            Expect(home.Label == "Home" && Library.Home == home, "home set");
            var moved = Library.SetLabel(PlaceLabelKind.Home, "Home", new GeoPoint(-73.98, 40.74), "2 Main St");
            Expect(moved == home && Library.Labels.Count(l => l.Kind == PlaceLabelKind.Home) == 1 && home.Address == "2 Main St", "setting Home again moves it");
            var work = Library.SetLabel(PlaceLabelKind.Work, "Work", new GeoPoint(-74.01, 40.71), "Office");
            var parents = Library.SetLabel(PlaceLabelKind.Custom, "Parents' house", new GeoPoint(-75.16, 39.95), "Philadelphia");
            Expect(Library.SetLabel(PlaceLabelKind.Custom, "parents' HOUSE", new GeoPoint(-75.17, 39.96), "") == parents && Library.Labels.Count == 3, "same name moves, doesn't repeat");
            parents.Address = "Philadelphia";
            Library.SetLabel(PlaceLabelKind.Custom, "Gym", new GeoPoint(-73.97, 40.75), "");
            Expect(string.Join(",", Library.SortedLabels.Select(l => l.Label)) == "Home,Work,Gym,Parents' house", string.Join(",", Library.SortedLabels.Select(l => l.Label)));
            Expect(Library.FindLabels("hom").Single() == home && Library.FindLabels("par").Single() == parents && Library.FindLabels("phila").Single() == parents && !Library.FindLabels("x").Any(), "find labels");
            Expect(Library.LabelAt(new GeoPoint(-73.9801, 40.7401)) == home && Library.LabelAt(new GeoPoint(0, 0)) == null, "label at a point");
            Library.Rename(parents, "Mom and Dad's");
            Library.Rename(home, "Castle");
            Expect(parents.Label == "Mom and Dad's" && home.Label == "Home", "rename (Home keeps its name)");
            Expect(Library.LabelPlaces.Count == 4 && Library.LabelPlaces[0].Kind == PlaceKind.Home && Library.LabelPlaces[1].Glyph == Ic.Briefcase, "as places");

            var maps = await Open<MapsView>(window, "maps");
            window.Camera.Set(home.Point, 2_000_000);
            maps.Map.InvalidateVisual();
            await Idle();
            Expect(maps.Map.Pins == SamplePlaces.All, "labels are drawn without changing the pins");
            maps.SearchBox.Text = "mom";
            Expect(maps.SearchBox.ResultCount == 1, $"search finds a label ({maps.SearchBox.ResultCount})");
            maps.SearchBox.Text = "";
            Expect(maps.SearchBox.ResultCount == 4, "an empty search box offers every label");
            maps.Map.Selected = Library.LabelPlaces[0];
            await Idle();
            maps.Map.Selected = SamplePlaces.Liberty;
            await Idle();
            Expect(PlaceUi.LabelItems(SamplePlaces.Liberty).Count() == 3, "label menu for an unlabeled place");
            Expect(PlaceUi.LabelItems(Library.LabelPlaces[3]).Count() == 5, "label menu for a labeled place (with rename and remove)");

            var d = maps.ShowDirections();
            Routing.FakeWeb = _ => """{"code":"Ok","routes":[{"distance":5000,"duration":600,"geometry":{"coordinates":[[-73.98,40.74],[-74.01,40.71]]},"legs":[]}]}""";
            try
            {
                await d.UseLabel(home);
                await d.UseLabel(work);
                await d.UseLabel(work);
                Expect(d.Routes.Count == 1, $"home to work: {d.Message}");
            }
            finally { Routing.FakeWeb = null; }
            maps.ShowHome();

            GeoSearch.FakeWeb = url => url.Contains("photon") ? """{"features":[{"geometry":{"coordinates":[-71.06,42.36]},"properties":{"housenumber":"5","street":"Elm St","city":"Boston","country":"United States","osm_key":"building","osm_value":"house"}}]}""" : null;
            try
            {
                var school = await SavedView.AddLabelAsync(PlaceLabelKind.Custom, "School", "5 Elm St Boston");
                Expect(school != null && school.Address.StartsWith("5 Elm St, Boston") && Near(school.Lat, 42.36, 1e-6), $"label by address: {school?.Address}");
            }
            finally { GeoSearch.FakeWeb = null; }

            var saved = await Open<SavedView>(window, "saved");
            await Idle();
            Library.Delete(work);
            Expect(Library.Work == null && Library.Labels.Count == 4, "removed Work");
            Expect(TimelineView.NameOf(new Visit { Name = "A place you visited", Lat = 40.7401, Lon = -73.9801 }) == "Home", "Timeline uses your labels");
            await Open<HomeView>(window, "home");
            Library.Reset();
            Expect(Library.Labels.Count == 0, "start over clears labels");
        });

        await Check("Directions: save as a trip, print, send to mobile", async () =>
        {
            Library.Reset();
            Routing.FakeWeb = url => url.Contains("routed-bike") ? osrm : null;
            try
            {
                window.GoTo("directions", force: true);
                await Idle();
                var maps = (MapsView)window.CurrentPage!;
                var d = maps.Directions!;
                d.SetMode(TravelMode.Bike);
                await d.SetTrip("Ferry Building", new GeoPoint(-122.42, 37.77), "Civic Center", new GeoPoint(-122.41, 37.78));
                await Idle();
                Expect(d.Routes.Count == 2, $"routes: {d.Message}");
                var trip = d.SaveTrip("Ride to Civic Center");
                Expect(trip.IsTrip && trip.Mode == "Bike" && trip.Places.Count == 2 && trip.Places[1].Name == "Civic Center" && trip.Note.StartsWith("Bike · ") && Library.Lists.Contains(trip), $"trip {trip.Mode} {trip.Places.Count} {trip.Note}");
                var doc = d.DirectionsDocument(d.Routes[0]);
                var text = new System.Windows.Documents.TextRange(doc.ContentStart, doc.ContentEnd).Text;
                Expect(text.Contains("Ferry Building to Civic Center") && text.Contains("Turn left onto 5th Street") && text.Contains("Arrive at your destination"), text);
                Expect(doc.Blocks.OfType<System.Windows.Documents.BlockUIContainer>().Any(), "the map is on the page");
                bool soon = false;
                void Find(DependencyObject o)
                {
                    if (o is System.Windows.Controls.Button { Tag: string tag } && tag.StartsWith("Send to mobile")) soon = true;
                    foreach (var c in LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>()) Find(c);
                }
                Find(d);
                Expect(soon, "Send to mobile is there (coming soon)");
                maps.ShowHome();

                App.Settings.TravelMode = "Drive";
                window.DirectionsForTrip(trip);
                await Idle();
                var d2 = ((MapsView)window.CurrentPage!).Directions!;
                if (d2.Pending != null) await d2.Pending;
                Expect(d2.Mode == TravelMode.Bike && d2.Routes.Count == 2, $"opening the trip brings back the ride: {d2.Mode} {d2.Routes.Count} {d2.Message}");
                ((MapsView)window.CurrentPage!).ShowHome();
            }
            finally { Routing.FakeWeb = null; App.Settings.TravelMode = "Drive"; Library.Reset(); }
        });

        await Check("Offline: download a city, state or country", async () =>
        {
            var city = OfflineView.AutoPlan([-85.75, 42.88, -85.56, 43.03]);
            Expect(city.Zoom == 13 && city.Plan.Count <= OfflineView.MaxImages && city.Plan.Any(p => p.Source == TileSources.Labels && p.Z == 13) && city.Plan.All(p => p.Z <= p.Source.MaxZoom), $"city: zoom {city.Zoom}, {city.Plan.Count}");
            var usa = OfflineView.AutoPlan([-125, 24, -66, 49.5]);
            Expect(usa.Zoom < 13 && usa.Zoom >= 7 && usa.Plan.Count <= OfflineView.MaxImages, $"USA: zoom {usa.Zoom}, {usa.Plan.Count}");
            var wide = OfflineView.AutoPlan([-179.2, 18.9, 179.8, 71.4]);
            Expect(wide.Plan.Count <= OfflineView.MaxImages && wide.Zoom >= 4, $"Alaska-to-Hawaii box: zoom {wide.Zoom}, {wide.Plan.Count}");
            var found = GeoSearch.ParsePhoton("""{"features":[{"geometry":{"coordinates":[-85.07,42.98]},"properties":{"name":"Ionia","osm_key":"place","osm_value":"city","state":"Michigan","country":"United States","extent":[-85.1,43.0,-85.03,42.95]}}]}""");
            Expect(found.Single().Bounds is [-85.1, 42.95, -85.03, 43.0], $"bounds from search: {string.Join(",", found.Single().Bounds ?? [])}");
            var noBounds = OfflineView.BoundsFor(SamplePlaces.Liberty);
            Expect(noBounds[0] < SamplePlaces.Liberty.Lon && noBounds[2] > SamplePlaces.Liberty.Lon, "a box around places without limits");

            Library.Reset();
            var ov = await Open<OfflineView>(window, "offline");
            await ov.PickAsync(new SearchHit("Ionia", "Michigan, United States", found[0].Point, found[0].ViewRadius, found[0]));
            Expect(ov.Picked?.Name == "Ionia, Michigan" && ov.PickedPlan.Count > 0, $"picked {ov.Picked?.Name}");
            TileService.FakeDownloader = _ => [1, 2, 3];
            try
            {
                int saved = await ov.DownloadAreaAsync(ov.Picked!.Value.Name, ov.Picked.Value.Bounds);
                Expect(saved == ov.PickedPlan.Count && Library.OfflineAreas.Single().Name == "Ionia, Michigan" && Library.OfflineAreas[0].MaxZoom == 13, $"saved {saved}");
                await ov.DownloadAreaAsync("Ionia, Michigan", Library.OfflineAreas[0].Bounds());
                Expect(Library.OfflineAreas.Count == 1, "updating doesn't add it twice");
            }
            finally { TileService.FakeDownloader = null; Library.Reset(); }
        });

        await Check("Saved: filters and mini maps", async () =>
        {
            var saved = await Open<SavedView>(window, "saved");
            Expect(saved.Shown.Count() == SamplePlaces.Lists.Count, "All shows every list");
            saved.SetFilter("Want to go");
            Expect(saved.Shown.Single().Name == SamplePlaces.WantToGo.Name && saved.Shown.Single().Places.Count == SamplePlaces.WantToGo.Places.Count, "Want to go filter");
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

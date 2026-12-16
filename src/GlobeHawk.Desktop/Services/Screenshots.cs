using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GlobeHawk.Models;
using GlobeHawk.Views;

namespace GlobeHawk.Services;

/// <summary>
/// <c>GlobeHawk.exe --screenshots &lt;folder&gt;</c>: captures every page in light and dark mode, plus Earth and Maps
/// looking at a few places and styles, as PNGs, then exits. Used by CI to publish screenshots.
/// </summary>
public static class Screenshots
{
    public static string? OutputFolder { get; set; }
    public static bool IsRunning => OutputFolder != null;

    private const double Width = 1440, Height = 920, Scale = 1.25;
    private static int _failures;

    public static async Task<int> RunAsync(MainWindow window)
    {
        Directory.CreateDirectory(OutputFolder!);
        window.WindowState = WindowState.Normal;
        window.Left = 0; window.Top = 0;
        window.Width = Width; window.Height = Height;
        await SelfTest.Idle();

        int n = 1;
        foreach (var mode in new[] { AppTheme.Light, AppTheme.Dark })
        {
            App.ApplyTheme(mode);
            string m = mode.ToLowerInvariant();
            foreach (var module in ModuleCatalog.All)
            {
                window.Camera.Set(new GeoPoint(-40, 28), 330);
                window.GoTo(module.Key, force: true);
                await Capture(window, $"{n++:00}-{module.Key}-{m}");
            }

            window.ShowOnEarth(SamplePlaces.GrandCanyon);
            await Capture(window, $"{n++:00}-earth-grand-canyon-{m}");
            window.Camera.Set(new GeoPoint(100, 25), 520);
            window.GoTo("earth", force: true);
            if (window.CurrentPage is EarthView earth) { earth.Globe.ShowGrid = true; earth.Globe.InvalidateVisual(); }
            await Capture(window, $"{n++:00}-earth-asia-grid-{m}");
            if (window.CurrentPage is EarthView e2) e2.Globe.ShowGrid = false;

            window.GoTo("holidays", force: true);
            if (window.CurrentPage is HolidaysView hv)
            {
                hv.ShowGlobe(false);
                hv.Select(HolidayData.Find("US")!, fly: false);
                hv.ToggleHoliday("Independence Day");
                await Capture(window, $"{n++:00}-holidays-us-{m}");
                hv.Select(HolidayData.Find("JP")!, fly: true);
                hv.ShowGlobe(true);
                hv.Select(HolidayData.Find("JP")!, fly: true);
                hv.ToggleHoliday("Hatsumode");
                await Capture(window, $"{n++:00}-holidays-japan-globe-{m}");
                hv.ShowGlobe(false);
                hv.SetFilters("all", "Asia", "");
                hv.Select(HolidayData.Find("IN")!, fly: true);
                await Capture(window, $"{n++:00}-holidays-india-asia-{m}");
                hv.SetFilters("all", "All", "");
            }

            window.ShowListOnMap(SamplePlaces.RoadTrip);
            await Capture(window, $"{n++:00}-maps-road-trip-{m}");
            window.ShowOnMap(SamplePlaces.Eiffel);
            if (window.CurrentPage is MapsView maps)
            {
                maps.SetStyle(MapStyle.Satellite);
                window.Camera.Set(new GeoPoint(10, 48), 900);
                maps.Map.InvalidateVisual();
                await Capture(window, $"{n++:00}-maps-europe-satellite-{m}");
                maps.SetStyle(MapStyle.Terrain);
                maps.Map.InvalidateVisual();
                await Capture(window, $"{n++:00}-maps-europe-terrain-{m}");
                maps.SetStyle(MapStyle.Default);
            }

            window.Camera.Set(new GeoPoint(-98, 39), 1400);
            window.GoTo("measure", force: true);
            if (window.CurrentPage is MapsView mm && mm.MeasureBox is { } measure)
            {
                foreach (var p in new[] { SamplePlaces.GoldenGate, SamplePlaces.GrandCanyon, SamplePlaces.Liberty }) measure.Add(p.Point);
                await Capture(window, $"{n++:00}-maps-measure-{m}");
                mm.ShowHome();
            }

            window.GoTo("layers", force: true);
            await Capture(window, $"{n++:00}-layers-{m}");
        }
        return _failures;
    }

    private static async Task Capture(Window window, string name)
    {
        try
        {
            await SelfTest.Idle();
            await Task.Delay(150);
            await SelfTest.Idle();
            var root = (FrameworkElement)window.Content;
            var bmp = new RenderTargetBitmap((int)(root.ActualWidth * Scale), (int)(root.ActualHeight * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
            bmp.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using var file = File.Create(Path.Combine(OutputFolder!, name + ".png"));
            png.Save(file);
        }
        catch (Exception ex)
        {
            _failures++;
            File.WriteAllText(Path.Combine(OutputFolder!, name + ".error.txt"), ex.ToString());
        }
    }
}

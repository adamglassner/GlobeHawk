using System.Globalization;
using System.Text.Json;
using GlobeHawk.Models;

namespace GlobeHawk.Services;

/// <summary>Where this PC is: Windows location (Wi-Fi or GPS; precise) when it's allowed, otherwise a rough guess
/// from your internet address. Only looked up when you press My location.</summary>
public static class MyLocation
{
    public sealed record Fix(GeoPoint Point, double AccuracyMeters, string Source);

    /// <summary>For the self-test: a fixed answer instead of asking Windows.</summary>
    public static Fix? Fake { get; set; }

    /// <summary>The last place found (drawn as the blue dot).</summary>
    public static Fix? Last { get; private set; }

    public static event Action? Changed;

    /// <summary>Finds the PC's location, or throws <see cref="RoutingException"/> with what to do.</summary>
    public static async Task<Fix> LocateAsync(CancellationToken ct = default)
    {
        if (Fake != null) return Set(Fake);
        if (SelfTest.IsRunning || Screenshots.IsRunning) throw new RoutingException("Location isn't used during automated runs.");
        string? why = null;
        try
        {
            var access = await global::Windows.Devices.Geolocation.Geolocator.RequestAccessAsync();
            if (access == global::Windows.Devices.Geolocation.GeolocationAccessStatus.Allowed)
            {
                var locator = new global::Windows.Devices.Geolocation.Geolocator { DesiredAccuracy = global::Windows.Devices.Geolocation.PositionAccuracy.High };
                var pos = await locator.GetGeopositionAsync(TimeSpan.FromMinutes(2), TimeSpan.FromSeconds(12)).AsTask(ct);
                var c = pos.Coordinate.Point.Position;
                return Set(new Fix(new GeoPoint(c.Longitude, c.Latitude), pos.Coordinate.Accuracy, "Windows location"));
            }
            why = "Windows location is turned off for this PC or for desktop apps (Settings › Privacy & security › Location).";
        }
        catch (OperationCanceledException) { throw; }
        catch { why = "Windows couldn't find your location."; }

        // Fallback: a rough location from the internet address.
        if (!App.Settings.LocationFallback) throw new RoutingException(why + " (Rough location from your internet address is turned off in Settings.)");
        try
        {
            string json = await TileService.Client.GetStringAsync("https://ipwho.is/?fields=success,latitude,longitude,city,region", ct);
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.TryGetProperty("success", out var ok) && ok.GetBoolean())
                return Set(new Fix(new GeoPoint(r.GetProperty("longitude").GetDouble(), r.GetProperty("latitude").GetDouble()), 15_000, "your internet address (approximate)"));
        }
        catch (OperationCanceledException) { throw; }
        catch { }
        throw new RoutingException(why + " And a rough location from your internet connection wasn't available either.");
    }

    private static Fix Set(Fix f)
    {
        Last = f;
        Changed?.Invoke();
        return f;
    }

    public static void Clear() { Last = null; Changed?.Invoke(); }

    public static string Describe(Fix f) =>
        f.AccuracyMeters > 2000
            ? $"Approximate location from {f.Source}, within about {Geo.FormatDistance(f.AccuracyMeters)}. Turn on Windows location for a precise one."
            : $"Your location from {f.Source}, accurate to about {Geo.FormatDistance(Math.Max(5, f.AccuracyMeters))}.";
}

/// <summary>Ground height from the free Open-Meteo elevation service (Copernicus 90 m terrain data).</summary>
public static class Elevation
{
    public static Func<string, string?>? FakeWeb { get; set; }

    /// <summary>Heights in meters for up to 100 points, or null if it couldn't be reached.</summary>
    public static async Task<double[]?> LookupAsync(IReadOnlyList<GeoPoint> pts, CancellationToken ct = default)
    {
        if (pts.Count == 0) return [];
        var use = pts.Take(100).ToList();
        string F(double v) => v.ToString("0.#####", CultureInfo.InvariantCulture);
        string url = $"https://api.open-meteo.com/v1/elevation?latitude={string.Join(",", use.Select(p => F(p.Lat)))}&longitude={string.Join(",", use.Select(p => F(p.Lon)))}";
        string? json;
        try
        {
            if (FakeWeb != null) json = FakeWeb(url);
            else if (SelfTest.IsRunning || Screenshots.IsRunning) json = null;
            else json = await TileService.Client.GetStringAsync(url, ct);
            if (json == null) return null;
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.GetProperty("elevation").EnumerateArray().Select(e => e.GetDouble()).ToArray();
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    /// <summary>Points spaced evenly along a path (for an elevation profile).</summary>
    public static List<GeoPoint> Sample(IReadOnlyList<GeoPoint> path, int count)
    {
        var result = new List<GeoPoint>();
        if (path.Count == 0) return result;
        if (path.Count == 1) return [path[0]];
        double total = Geo.PathLength(path), step = total / (count - 1), next = 0, walked = 0;
        for (int i = 1; i < path.Count && result.Count < count; i++)
        {
            double seg = Geo.Distance(path[i - 1], path[i]);
            while (next <= walked + seg && result.Count < count)
            {
                result.Add(seg <= 0 ? path[i - 1] : Geo.Interpolate(path[i - 1], path[i], (next - walked) / seg));
                next += step;
            }
            walked += seg;
        }
        while (result.Count < count) result.Add(path[^1]);
        return result;
    }

    public static string FormatHeight(double meters) => Geo.Metric ? $"{meters:N0} m" : $"{meters * 3.28084:N0} ft ({meters:N0} m)";
}

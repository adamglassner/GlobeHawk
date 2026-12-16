using System.Globalization;
using System.Text.Json;
using GlobeHawk.Models;

namespace GlobeHawk.Services;

public enum TravelMode { Drive, Walk, Bike, Transit, Fly }

public sealed record RouteStep(string Instruction, string Road, double Meters, double Seconds, GeoPoint At, string Glyph);

public sealed class Route
{
    public required TravelMode Mode { get; init; }
    public required double Meters { get; init; }
    public required double Seconds { get; init; }
    public required List<GeoPoint> Points { get; init; }
    public List<RouteStep> Steps { get; init; } = [];
    /// <summary>"via I-80 W", the main roads, for telling routes apart.</summary>
    public string Via { get; init; } = "";
    public string Summary => $"{Geo.FormatDuration(Seconds)} · {Geo.FormatDistance(Meters)}";
}

/// <summary>
/// Directions. Driving, walking and biking come from the free OSRM servers run by FOSSGIS on OpenStreetMap data
/// (routing.openstreetmap.de); flights are a great circle at airliner speed. There's no free worldwide transit
/// router, so Transit explains that and points to the Transit map.
/// </summary>
public static class Routing
{
    /// <summary>For the self-test: replaces the web (URL → response text, or null for a failure).</summary>
    public static Func<string, string?>? FakeWeb { get; set; }
    public static bool Offline => (SelfTest.IsRunning || Screenshots.IsRunning) && FakeWeb == null;

    private static string F(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    public static string ProfileFor(TravelMode mode) => mode switch
    {
        TravelMode.Walk => "routed-foot/route/v1/foot",
        TravelMode.Bike => "routed-bike/route/v1/bike",
        _ => "routed-car/route/v1/driving",
    };

    public static string UrlFor(TravelMode mode, IReadOnlyList<GeoPoint> stops) =>
        $"https://routing.openstreetmap.de/{ProfileFor(mode)}/{string.Join(";", stops.Select(p => F(p.Lon) + "," + F(p.Lat)))}" +
        $"?overview=full&geometries=geojson&steps=true&alternatives={(stops.Count == 2 ? "true" : "false")}";

    /// <summary>Routes between the stops, best first. Throws <see cref="RoutingException"/> with a message for people.</summary>
    public static async Task<List<Route>> RouteAsync(TravelMode mode, IReadOnlyList<GeoPoint> stops, CancellationToken ct = default)
    {
        if (stops.Count < 2) throw new RoutingException("Add a starting point and a destination.");
        if (mode == TravelMode.Fly) return [Flight(stops)];
        if (mode == TravelMode.Transit)
            throw new RoutingException("Transit directions need a timetable service, and there's no free one that covers the whole world. Switch the map to the Transit style to see bus, tram, subway and train lines and stops, or pick Drive, Walk or Bike.");
        string url = UrlFor(mode, stops);
        string? json;
        try
        {
            if (FakeWeb != null) json = FakeWeb(url);
            else if (Offline) json = null;
            else
            {
                using var response = await TileService.Client.GetAsync(url, ct);
                json = await response.Content.ReadAsStringAsync(ct);
                if (!response.IsSuccessStatusCode && !json.TrimStart().StartsWith('{')) json = null;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { json = null; }
        if (json == null) throw new RoutingException("Couldn't reach the directions service. Check your internet connection and try again.");
        return Parse(json, mode);
    }

    /// <summary>A flight: the great circle between the stops at about 500 mph, plus 40 minutes per leg for takeoff and landing.</summary>
    public static Route Flight(IReadOnlyList<GeoPoint> stops)
    {
        var pts = new List<GeoPoint>();
        var steps = new List<RouteStep>();
        double meters = 0, seconds = 0;
        for (int i = 1; i < stops.Count; i++)
        {
            var a = stops[i - 1]; var b = stops[i];
            double d = Geo.Distance(a, b);
            double s = d / (500 * Geo.MetersPerMile / 3600) + 40 * 60;
            for (int k = 0; k <= 64; k++) pts.Add(Geo.Interpolate(a, b, k / 64.0));
            steps.Add(new RouteStep(stops.Count > 2 ? $"Fly to stop {i + 1}" : "Fly to your destination", "", d, s, a, Ic.Airplane));
            meters += d; seconds += s;
        }
        steps.Add(new RouteStep("Arrive", "", 0, 0, stops[^1], Ic.Location));
        return new Route { Mode = TravelMode.Fly, Meters = meters, Seconds = seconds, Points = pts, Steps = steps, Via = "Great circle (shortest path)" };
    }

    public static List<Route> Parse(string json, TravelMode mode)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string code = root.TryGetProperty("code", out var c) ? c.GetString() ?? "" : "";
        if (code == "NoRoute" || code == "NoSegment")
            throw new RoutingException(mode == TravelMode.Drive ? "There's no driving route between these places (maybe across an ocean). Try Fly instead." : "There's no route between these places. Try moving a point closer to a road or path.");
        if (code != "Ok" || !root.TryGetProperty("routes", out var routes))
            throw new RoutingException("The directions service couldn't find a route. Try again in a moment.");
        var list = new List<Route>();
        foreach (var r in routes.EnumerateArray())
        {
            var pts = new List<GeoPoint>();
            if (r.TryGetProperty("geometry", out var g) && g.TryGetProperty("coordinates", out var coords))
                foreach (var xy in coords.EnumerateArray()) pts.Add(new GeoPoint(xy[0].GetDouble(), xy[1].GetDouble()));
            var steps = new List<RouteStep>();
            var roads = new Dictionary<string, double>();
            if (r.TryGetProperty("legs", out var legs))
            {
                int legIndex = 0, legCount = legs.GetArrayLength();
                foreach (var leg in legs.EnumerateArray())
                {
                    legIndex++;
                    if (!leg.TryGetProperty("steps", out var ss)) continue;
                    foreach (var st in ss.EnumerateArray())
                    {
                        var m = st.GetProperty("maneuver");
                        string type = m.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
                        string modifier = m.TryGetProperty("modifier", out var mo) ? mo.GetString() ?? "" : "";
                        var loc = m.GetProperty("location");
                        var at = new GeoPoint(loc[0].GetDouble(), loc[1].GetDouble());
                        string name = st.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                        string refName = st.TryGetProperty("ref", out var rf) ? rf.GetString() ?? "" : "";
                        string road = refName.Length > 0 && name.Length > 0 && !name.Contains(refName) ? $"{name} ({refName})" : name.Length > 0 ? name : refName;
                        double meters = st.TryGetProperty("distance", out var d) ? d.GetDouble() : 0;
                        double secs = st.TryGetProperty("duration", out var du) ? du.GetDouble() : 0;
                        int exit = m.TryGetProperty("exit", out var ex) && ex.ValueKind == JsonValueKind.Number ? ex.GetInt32() : 0;
                        if (road.Length > 0) roads[road] = roads.GetValueOrDefault(road) + meters;
                        if (type == "arrive" && legIndex < legCount) type = "waypoint";
                        steps.Add(new RouteStep(Instruction(type, modifier, road, exit, mode), road, meters, secs, at, GlyphFor(type, modifier)));
                    }
                }
            }
            string via = string.Join(" and ", roads.OrderByDescending(kv => kv.Value).Take(2).Select(kv => kv.Key));
            list.Add(new Route
            {
                Mode = mode, Meters = r.GetProperty("distance").GetDouble(), Seconds = r.GetProperty("duration").GetDouble(),
                Points = pts, Steps = steps, Via = via.Length > 0 ? "via " + via : "",
            });
        }
        if (list.Count == 0) throw new RoutingException("No route found.");
        return list;
    }

    private static string Dir(string modifier) => modifier switch
    {
        "sharp left" => "sharp left", "sharp right" => "sharp right", "slight left" => "slight left", "slight right" => "slight right",
        "left" => "left", "right" => "right", "uturn" => "U-turn", _ => "straight",
    };

    /// <summary>Turns an OSRM maneuver into words: "Turn left onto Market Street".</summary>
    public static string Instruction(string type, string modifier, string road, int exit, TravelMode mode)
    {
        string onto = road.Length > 0 ? $" onto {road}" : "";
        string on = road.Length > 0 ? $" on {road}" : "";
        string verb = mode == TravelMode.Drive ? "Drive" : mode == TravelMode.Bike ? "Ride" : "Walk";
        string dir = Dir(modifier);
        return type switch
        {
            "depart" => $"Head out{on}",
            "arrive" => "Arrive at your destination" + (modifier is "left" or "right" ? $" (on the {modifier})" : ""),
            "waypoint" => "Arrive at your stop",
            "roundabout" or "rotary" or "exit roundabout" or "exit rotary" => exit > 0 ? $"At the roundabout, take exit {exit}{onto}" : $"Go around the roundabout{onto}",
            "merge" => $"Merge{(dir is "left" or "slight left" ? " left" : dir is "right" or "slight right" ? " right" : "")}{onto}",
            "on ramp" => $"Take the ramp{onto}",
            "off ramp" => $"Take the exit{(dir.Contains("left") ? " on the left" : dir.Contains("right") ? " on the right" : "")}{onto}",
            "fork" => $"Keep {(dir.Contains("left") ? "left" : dir.Contains("right") ? "right" : "straight")} at the fork{onto}",
            "end of road" => $"At the end of the road, turn {(dir.Contains("left") ? "left" : "right")}{onto}",
            "continue" or "new name" or "notification" => dir == "straight" ? $"Continue{onto}" : $"Keep {dir}{onto}",
            "use lane" => $"Use the lane to go {dir}{onto}",
            _ => dir == "U-turn" ? $"Make a U-turn{onto}" : dir == "straight" ? $"{verb} straight{onto}" : $"Turn {dir}{onto}",
        };
    }

    private static string GlyphFor(string type, string modifier) => type switch
    {
        "depart" => Ic.MyLocation,
        "arrive" or "waypoint" => Ic.Location,
        "roundabout" or "rotary" or "exit roundabout" or "exit rotary" => Ic.ArrowRepeat,
        _ => modifier.Contains("left") ? Ic.ArrowTurnLeft : modifier.Contains("right") ? Ic.ArrowTurnRight : modifier == "uturn" ? Ic.ArrowUturn : Ic.ArrowUp,
    };
}

public sealed class RoutingException(string message) : Exception(message);

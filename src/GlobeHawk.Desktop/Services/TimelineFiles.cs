using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using GlobeHawk.Models;

namespace GlobeHawk.Services;

/// <summary>
/// Brings your location history into Timeline: Google Maps Timeline exports (the new on-device "Timeline.json" from
/// Android or iPhone, and the older Google Takeout "Semantic Location History" monthly files) and GPX tracks from
/// GPS units and fitness apps. Nothing is uploaded; it's all read on this PC.
/// </summary>
public static class TimelineFiles
{
    public sealed record Result(List<Visit> Visits, List<TimelineTrip> Trips);

    public static Result Import(string path)
    {
        if (Path.GetExtension(path).Equals(".gpx", StringComparison.OrdinalIgnoreCase))
        {
            using var s = File.OpenRead(path);
            return ReadGpx(s);
        }
        return ReadJson(File.ReadAllText(path));
    }

    /// <summary>"40.7128°, -74.006°", "geo:40.7128,-74.006" or E7 integers → a point.</summary>
    public static GeoPoint? LatLng(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.String)
        {
            var m = Regex.Match(e.GetString() ?? "", @"(-?\d+(?:\.\d+)?)°?\s*,\s*(-?\d+(?:\.\d+)?)");
            if (!m.Success) return null;
            return new GeoPoint(double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
        }
        if (e.ValueKind != JsonValueKind.Object) return null;
        if (e.TryGetProperty("latLng", out var ll)) return LatLng(ll);
        double? Get(params string[] names)
        {
            foreach (var n in names)
                if (e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number) return n.EndsWith("E7") ? v.GetDouble() / 1e7 : v.GetDouble();
            return null;
        }
        var lat = Get("latitudeE7", "latE7", "latitude", "lat");
        var lon = Get("longitudeE7", "lngE7", "longitude", "lng", "lon");
        return lat != null && lon != null ? new GeoPoint(lon.Value, lat.Value) : null;
    }

    private static DateTime? Time(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(v.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t.LocalDateTime : null;

    private static string Pretty(string s) => s.Length == 0 ? "" : char.ToUpper(s[0]) + s[1..].ToLowerInvariant().Replace('_', ' ');

    private static string ModeName(string type) => type.ToUpperInvariant() switch
    {
        "IN_PASSENGER_VEHICLE" or "IN_VEHICLE" or "DRIVING" or "IN_CAR" => "Driving",
        "WALKING" or "ON_FOOT" => "Walking",
        "RUNNING" => "Running",
        "CYCLING" or "ON_BICYCLE" => "Cycling",
        "IN_BUS" => "Bus",
        "IN_SUBWAY" or "IN_TRAM" or "IN_TRAIN" => "Train",
        "FLYING" => "Flying",
        "IN_FERRY" or "SAILING" => "Ferry",
        _ => type.Length > 0 ? Pretty(type) : "Moving",
    };

    public static Result ReadJson(string json)
    {
        var visits = new List<Visit>();
        var trips = new List<TimelineTrip>();
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });
        var root = doc.RootElement;
        var segments = new List<JsonElement>();
        if (root.ValueKind == JsonValueKind.Array) segments.AddRange(root.EnumerateArray());
        else if (root.TryGetProperty("semanticSegments", out var ss)) segments.AddRange(ss.EnumerateArray());
        foreach (var seg in segments)
        {
            var start = Time(seg, "startTime"); var end = Time(seg, "endTime");
            if (start == null) continue;
            if (seg.TryGetProperty("visit", out var visit) && visit.TryGetProperty("topCandidate", out var top))
            {
                var at = top.TryGetProperty("placeLocation", out var pl) ? LatLng(pl) : null;
                if (at is not GeoPoint p) continue;
                string type = top.TryGetProperty("semanticType", out var st) ? st.GetString() ?? "" : "";
                string name = type is "HOME" or "Home" ? "Home" : type is "WORK" or "Work" ? "Work" : type is "" or "UNKNOWN" or "Unknown" or "INFERRED_HOME" ? "A place you visited" : Pretty(type);
                visits.Add(new Visit { Name = name, Lat = p.Lat, Lon = p.Lon, Start = start.Value, End = end, Source = "Google Timeline" });
            }
            else if (seg.TryGetProperty("activity", out var act))
            {
                var a = act.TryGetProperty("start", out var s1) ? LatLng(s1) : null;
                var b = act.TryGetProperty("end", out var e1) ? LatLng(e1) : null;
                if (a == null || b == null) continue;
                string type = act.TryGetProperty("topCandidate", out var tc) && tc.TryGetProperty("type", out var tt) ? tt.GetString() ?? "" : "";
                double meters = act.TryGetProperty("distanceMeters", out var dm) ? dm.ValueKind == JsonValueKind.Number ? dm.GetDouble() : double.TryParse(dm.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var dd) ? dd : 0 : 0;
                trips.Add(new TimelineTrip { Start = start.Value, End = end ?? start.Value, Mode = ModeName(type), Points = [a.Value, b.Value], Meters = meters > 0 ? meters : Geo.Distance(a.Value, b.Value) });
            }
            else if (seg.TryGetProperty("timelinePath", out var path))
            {
                // A detailed path for the same time as an activity: give it to the trip it belongs to.
                var pts = path.EnumerateArray().Select(x => x.TryGetProperty("point", out var pt) ? LatLng(pt) : null).Where(x => x != null).Select(x => x!.Value).ToList();
                var trip = trips.LastOrDefault(t => t.Start <= start.Value.AddMinutes(1) && t.End >= start.Value);
                if (pts.Count > 1 && trip != null && trip.Points.Count <= 2) trip.Points = [trip.Points[0], .. pts, trip.Points[^1]];
            }
        }

        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("timelineObjects", out var objs))
            foreach (var o in objs.EnumerateArray())
            {
                if (o.TryGetProperty("placeVisit", out var pv) && pv.TryGetProperty("location", out var loc) && LatLng(loc) is GeoPoint p
                    && pv.TryGetProperty("duration", out var du) && Time(du, "startTimestamp") is DateTime s)
                {
                    visits.Add(new Visit
                    {
                        Name = loc.TryGetProperty("name", out var n) ? n.GetString() ?? "" : loc.TryGetProperty("semanticType", out var sem) ? Pretty(sem.GetString() ?? "") : "A place you visited",
                        Address = loc.TryGetProperty("address", out var ad) ? (ad.GetString() ?? "").Replace("\n", ", ") : "",
                        Lat = p.Lat, Lon = p.Lon, Start = s, End = Time(du, "endTimestamp"), Source = "Google Takeout",
                    });
                }
                else if (o.TryGetProperty("activitySegment", out var asg) && asg.TryGetProperty("duration", out var d2) && Time(d2, "startTimestamp") is DateTime s2
                    && asg.TryGetProperty("startLocation", out var sl) && LatLng(sl) is GeoPoint a && asg.TryGetProperty("endLocation", out var el) && LatLng(el) is GeoPoint b)
                {
                    var pts = new List<GeoPoint> { a };
                    if (asg.TryGetProperty("simplifiedRawPath", out var raw) && raw.TryGetProperty("points", out var rp)) pts.AddRange(rp.EnumerateArray().Select(LatLng).Where(x => x != null).Select(x => x!.Value));
                    else if (asg.TryGetProperty("waypointPath", out var wp) && wp.TryGetProperty("waypoints", out var ws)) pts.AddRange(ws.EnumerateArray().Select(LatLng).Where(x => x != null).Select(x => x!.Value));
                    pts.Add(b);
                    double meters = asg.TryGetProperty("distance", out var di) && di.ValueKind == JsonValueKind.Number ? di.GetDouble() : Geo.PathLength(pts);
                    string type = asg.TryGetProperty("activityType", out var at) ? at.GetString() ?? "" : "";
                    trips.Add(new TimelineTrip { Start = s2, End = Time(d2, "endTimestamp") ?? s2, Mode = ModeName(type), Points = pts, Meters = meters });
                }
            }

        if (visits.Count == 0 && trips.Count == 0)
            throw new InvalidDataException(root.ValueKind == JsonValueKind.Object && root.TryGetProperty("locations", out _)
                ? "This is Google's raw Records.json. Use the Semantic Location History files from the same Takeout, or the Timeline.json exported from the Google Maps app (Settings › Location › Location services › Timeline › Export timeline data)."
                : "No visits or trips were found. Choose a Timeline.json from the Google Maps app, a Semantic Location History file from Google Takeout, or a GPX track.");
        return new Result(visits, trips);
    }

    /// <summary>GPX tracks with times become trips; waypoints with times become visits.</summary>
    public static Result ReadGpx(Stream stream)
    {
        var doc = XDocument.Load(XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null }));
        var visits = new List<Visit>();
        var trips = new List<TimelineTrip>();
        GeoPoint? Pt(XElement e) =>
            double.TryParse(e.Attribute("lat")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) &&
            double.TryParse(e.Attribute("lon")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var lon) ? new GeoPoint(lon, lat) : null;
        DateTime? T(XElement e) => e.Elements().FirstOrDefault(x => x.Name.LocalName == "time") is XElement t && DateTimeOffset.TryParse(t.Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.LocalDateTime : null;
        foreach (var seg in doc.Descendants().Where(e => e.Name.LocalName == "trkseg"))
        {
            var pts = seg.Elements().Where(e => e.Name.LocalName == "trkpt").ToList();
            var geo = pts.Select(Pt).Where(p => p != null).Select(p => p!.Value).ToList();
            var times = pts.Select(T).Where(t => t != null).Select(t => t!.Value).ToList();
            if (geo.Count < 2 || times.Count == 0) continue;
            string name = seg.Parent?.Elements().FirstOrDefault(e => e.Name.LocalName == "type")?.Value ?? "";
            trips.Add(new TimelineTrip { Start = times.Min(), End = times.Max(), Mode = name.Length > 0 ? Pretty(name) : "Track", Points = geo, Meters = Geo.PathLength(geo) });
        }
        foreach (var w in doc.Descendants().Where(e => e.Name.LocalName == "wpt"))
            if (Pt(w) is GeoPoint p && T(w) is DateTime t)
                visits.Add(new Visit { Name = w.Elements().FirstOrDefault(e => e.Name.LocalName == "name")?.Value ?? "Waypoint", Lat = p.Lat, Lon = p.Lon, Start = t, Source = "GPX" });
        if (visits.Count == 0 && trips.Count == 0) throw new InvalidDataException("This GPX file has no tracks or waypoints with times, so there's nothing to put on your Timeline. Open it in Projects instead.");
        return new Result(visits, trips);
    }
}

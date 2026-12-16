using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using GlobeHawk.Models;

namespace GlobeHawk.Services;

/// <summary>
/// Searching for any address, business or place, and "What's here?", using OpenStreetMap data: Photon (made for
/// search-as-you-type) for search and Nominatim for looking up a point. Both are free and need no key; Nominatim
/// allows one request a second, so lookups wait their turn. Results come back as <see cref="Place"/>s so they get
/// the same pins and cards as the sample places.
/// </summary>
public static class GeoSearch
{
    /// <summary>For the self-test: replaces the web (URL → response text, or null for a failure).</summary>
    public static Func<string, string?>? FakeWeb { get; set; }

    public static bool Offline => (SelfTest.IsRunning || Screenshots.IsRunning) && FakeWeb == null;

    private static async Task<string?> GetAsync(string url, CancellationToken ct)
    {
        if (FakeWeb != null) return FakeWeb(url);
        if (Offline) return null;
        using var response = await TileService.Client.GetAsync(url, ct);
        return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(ct) : null;
    }

    private static string F(double v) => v.ToString("0.#####", CultureInfo.InvariantCulture);

    /// <summary>Places matching the text, nearest to <paramref name="near"/> first. Empty on no internet.</summary>
    public static async Task<List<Place>> SearchAsync(string text, GeoPoint? near, CancellationToken ct = default)
    {
        text = text.Trim();
        if (text.Length < 2) return [];
        string url = $"https://photon.komoot.io/api/?q={Uri.EscapeDataString(text)}&limit=8&lang=en";
        if (near is GeoPoint p) url += $"&lat={F(p.Lat)}&lon={F(p.Lon)}&location_bias_scale=0.3";
        try { return ParsePhoton(await GetAsync(url, ct)); }
        catch (OperationCanceledException) { throw; }
        catch { return []; }
    }

    private static readonly SemaphoreSlim NominatimGate = new(1);
    private static DateTime _lastNominatim = DateTime.MinValue;

    /// <summary>What's at a point (an address, a business, a park, a town…), or null if nothing or no internet.
    /// <paramref name="detail"/> is a web map zoom level: about 18 for a building, 10 for a city, 3 for a country.</summary>
    public static async Task<Place?> WhatsHereAsync(GeoPoint p, int detail, CancellationToken ct = default)
    {
        string url = $"https://nominatim.openstreetmap.org/reverse?format=jsonv2&lat={F(p.Lat)}&lon={F(p.Lon)}&zoom={Math.Clamp(detail, 3, 18)}&addressdetails=1&accept-language=en";
        await NominatimGate.WaitAsync(ct);
        try
        {
            var wait = TimeSpan.FromSeconds(1.1) - (DateTime.UtcNow - _lastNominatim);
            if (wait > TimeSpan.Zero && FakeWeb == null) await Task.Delay(wait, ct);
            _lastNominatim = DateTime.UtcNow;
            return ParseNominatim(await GetAsync(url, ct), p);
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
        finally { NominatimGate.Release(); }
    }

    // ----- Parsing -----

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    /// <summary>"fast_food" → "Fast food"</summary>
    public static string Pretty(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value == "yes") return "";
        var s = value.Replace('_', ' ');
        return char.ToUpperInvariant(s[0]) + s[1..];
    }

    public static PlaceKind KindFor(string? key, string? value) => (key, value) switch
    {
        ("place", "city" or "town" or "village" or "hamlet" or "suburb" or "neighbourhood" or "locality" or "county" or "state" or "country" or "region" or "island") => PlaceKind.City,
        ("boundary", "national_park" or "protected_area") or ("leisure", "park" or "nature_reserve" or "garden") => PlaceKind.Park,
        ("tourism", "museum" or "gallery") or ("amenity", "arts_centre") => PlaceKind.Museum,
        ("natural", _) or ("waterway", _) or ("water", _) => PlaceKind.Nature,
        ("historic", _) or ("tourism", "attraction" or "viewpoint" or "theme_park" or "zoo") or ("man_made", _) => PlaceKind.Landmark,
        ("amenity" or "shop" or "office" or "craft" or "tourism" or "leisure" or "healthcare" or "club", _) => PlaceKind.Business,
        _ => PlaceKind.Address,
    };

    /// <summary>A camera radius that shows a place of this kind, or its bounding box if there is one.</summary>
    private static double RadiusFor(PlaceKind kind, string? type, double? spanLon, double? spanLat, double lat)
    {
        if (spanLon is double sl && spanLat is double sa && (sl > 0.002 || sa > 0.002))
        {
            double span = Geo.Rad(Math.Max(sl * Math.Cos(Geo.Rad(lat)), sa));
            return Math.Clamp(520 / span, 260, 6_000_000);
        }
        return type switch
        {
            "country" => 900,
            "state" => 4_000,
            "city" or "county" => 60_000,
            "district" or "locality" or "town" or "village" => 250_000,
            "street" => 2_500_000,
            _ => kind is PlaceKind.Business or PlaceKind.Address ? 5_000_000 : 1_000_000,
        };
    }

    /// <summary>Turns a Photon response (GeoJSON) into places.</summary>
    public static List<Place> ParsePhoton(string? json)
    {
        var list = new List<Place>();
        if (string.IsNullOrWhiteSpace(json)) return list;
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("features", out var features) || features.ValueKind != JsonValueKind.Array) return list;
        foreach (var f in features.EnumerateArray())
        {
            if (!f.TryGetProperty("geometry", out var g) || !g.TryGetProperty("coordinates", out var c) || c.GetArrayLength() < 2) continue;
            if (!f.TryGetProperty("properties", out var pr)) continue;
            double lon = c[0].GetDouble(), lat = c[1].GetDouble();
            string? name = Str(pr, "name"), street = Str(pr, "street"), number = Str(pr, "housenumber");
            string? city = Str(pr, "city") ?? Str(pr, "town") ?? Str(pr, "village") ?? Str(pr, "district"), state = Str(pr, "state"), country = Str(pr, "country");
            string? key = Str(pr, "osm_key"), value = Str(pr, "osm_value"), type = Str(pr, "type"), postcode = Str(pr, "postcode");
            string streetLine = street == null ? "" : number != null ? $"{number} {street}" : street;
            name ??= streetLine.Length > 0 ? streetLine : city ?? state ?? country;
            if (name == null) continue;
            var area = new[] { streetLine == name ? null : streetLine, city == name ? null : city, state == name ? null : state, country == name ? null : country }
                .Where(x => !string.IsNullOrEmpty(x)).Distinct().ToList();
            double? spanLon = null, spanLat = null;
            double[]? bounds = null;
            if (pr.TryGetProperty("extent", out var ex) && ex.ValueKind == JsonValueKind.Array && ex.GetArrayLength() == 4)
            {
                spanLon = Math.Abs(ex[2].GetDouble() - ex[0].GetDouble());
                spanLat = Math.Abs(ex[1].GetDouble() - ex[3].GetDouble());
                bounds = [ex[0].GetDouble(), Math.Min(ex[1].GetDouble(), ex[3].GetDouble()), ex[2].GetDouble(), Math.Max(ex[1].GetDouble(), ex[3].GetDouble())];
            }
            var kind = KindFor(key, value);
            string what = Pretty(value);
            var facts = new List<string>();
            if (what.Length > 0) facts.Add("Type|" + what);
            if (streetLine.Length > 0) facts.Add("Address|" + streetLine);
            if (postcode != null) facts.Add("ZIP or postal code|" + postcode);
            string osmType = Str(pr, "osm_type") ?? "";
            string osmId = pr.TryGetProperty("osm_id", out var oid) ? oid.ToString() : "";
            list.Add(new Place
            {
                Id = $"osm:{osmType}{osmId}:{F(lat)},{F(lon)}",
                Name = name, Area = area.Count > 0 ? string.Join(", ", area) : what, Lat = lat, Lon = lon, Kind = kind,
                Description = (what.Length > 0 ? what + " · " : "") + "From OpenStreetMap.",
                ViewRadius = RadiusFor(kind, type ?? value, spanLon, spanLat, lat),
                Facts = facts.ToArray(),
                OsmUrl = OsmLink(osmType, osmId),
                Bounds = bounds,
            });
        }
        return list;
    }

    private static string? OsmLink(string osmType, string osmId)
    {
        string? kind = osmType switch { "N" or "node" => "node", "W" or "way" => "way", "R" or "relation" => "relation", _ => null };
        return kind != null && osmId.Length > 0 ? $"https://www.openstreetmap.org/{kind}/{osmId}" : null;
    }

    /// <summary>Turns a Nominatim reverse lookup into a place at <paramref name="clicked"/> (where you clicked).</summary>
    public static Place? ParseNominatim(string? json, GeoPoint clicked)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        if (r.TryGetProperty("error", out _)) return null;
        string? display = Str(r, "display_name");
        if (display == null) return null;
        string? name = Str(r, "name");
        string? key = Str(r, "category"), value = Str(r, "type");
        string? number = null, road = null, city = null, state = null, country = null, postcode = null;
        if (r.TryGetProperty("address", out var a))
        {
            number = Str(a, "house_number");
            road = Str(a, "road") ?? Str(a, "pedestrian") ?? Str(a, "footway");
            city = Str(a, "city") ?? Str(a, "town") ?? Str(a, "village") ?? Str(a, "hamlet") ?? Str(a, "county");
            state = Str(a, "state");
            country = Str(a, "country");
            postcode = Str(a, "postcode");
        }
        string streetLine = road == null ? "" : number != null ? $"{number} {road}" : road;
        name ??= streetLine.Length > 0 ? streetLine : city ?? state ?? country ?? display.Split(',')[0];
        var area = new[] { streetLine == name ? null : streetLine, city == name ? null : city, state == name ? null : state, country == name ? null : country }
            .Where(x => !string.IsNullOrEmpty(x)).Distinct().ToList();
        var kind = KindFor(key, value);
        string what = Pretty(value);
        var facts = new List<string>();
        if (what.Length > 0) facts.Add("Type|" + what);
        if (streetLine.Length > 0) facts.Add("Address|" + streetLine);
        if (postcode != null) facts.Add("ZIP or postal code|" + postcode);
        double? spanLon = null, spanLat = null;
        if (r.TryGetProperty("boundingbox", out var bb) && bb.ValueKind == JsonValueKind.Array && bb.GetArrayLength() == 4
            && double.TryParse(bb[0].GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var s0)
            && double.TryParse(bb[1].GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n0)
            && double.TryParse(bb[2].GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var w0)
            && double.TryParse(bb[3].GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var e0))
        {
            spanLat = Math.Abs(n0 - s0);
            spanLon = Math.Abs(e0 - w0);
        }
        return new Place
        {
            Id = $"here:{F(clicked.Lat)},{F(clicked.Lon)}",
            Name = name, Area = area.Count > 0 ? string.Join(", ", area) : display, Lat = clicked.Lat, Lon = clicked.Lon, Kind = kind,
            Description = display + ".",
            ViewRadius = RadiusFor(kind, value, spanLon, spanLat, clicked.Lat),
            Facts = facts.ToArray(),
            OsmUrl = OsmLink(Str(r, "osm_type") ?? "", r.TryGetProperty("osm_id", out var oid) ? oid.ToString() : ""),
        };
    }
}

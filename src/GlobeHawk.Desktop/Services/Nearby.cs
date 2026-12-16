using System.Globalization;
using System.Text.Json;
using GlobeHawk.Models;

namespace GlobeHawk.Services;

/// <summary>A kind of place you can look for nearby, and the OpenStreetMap tags that mean it.</summary>
public sealed record NearbyCategory(string Key, string Label, string Glyph, string[] Filters);

/// <summary>
/// Explore nearby: restaurants, coffee, hotels, gas, EV charging, things to do and more around the map's center,
/// from OpenStreetMap through the free Overpass API. Results come back nearest first, with opening hours, phone,
/// website and cuisine when OpenStreetMap has them.
/// </summary>
public static class Nearby
{
    public static Func<string, string?>? FakeWeb { get; set; }
    public static bool Offline => (SelfTest.IsRunning || Screenshots.IsRunning) && FakeWeb == null;

    public static readonly IReadOnlyList<NearbyCategory> Categories =
    [
        new("restaurants", "Restaurants", Ic.Food, ["amenity~\"^(restaurant|fast_food|food_court)$\""]),
        new("coffee", "Coffee", Ic.Coffee, ["amenity=cafe", "shop=coffee"]),
        new("bars", "Bars", Ic.Food, ["amenity~\"^(bar|pub|biergarten)$\""]),
        new("hotels", "Hotels", Ic.Bed, ["tourism~\"^(hotel|motel|guest_house|hostel)$\""]),
        new("gas", "Gas", Ic.GasPump, ["amenity=fuel"]),
        new("ev", "EV charging", Ic.LocationLive, ["amenity=charging_station"]),
        new("things", "Things to do", Ic.Ticket, ["tourism~\"^(attraction|museum|gallery|zoo|theme_park|aquarium|viewpoint)$\"", "leisure~\"^(park|water_park|amusement_arcade|bowling_alley)$\""]),
        new("parking", "Parking", Ic.Parking, ["amenity=parking"]),
        new("groceries", "Groceries", Ic.Cart, ["shop~\"^(supermarket|grocery|greengrocer|convenience)$\""]),
        new("pharmacy", "Pharmacies", Ic.Heart, ["amenity=pharmacy"]),
        new("atm", "ATMs & banks", Ic.Tag, ["amenity~\"^(atm|bank)$\""]),
        new("shopping", "Shopping", Ic.ShoppingBag, ["shop~\"^(mall|department_store|clothes|shoes|electronics|books|gift)$\""]),
    ];

    public static NearbyCategory? Find(string keyOrLabel) =>
        Categories.FirstOrDefault(c => c.Key.Equals(keyOrLabel, StringComparison.OrdinalIgnoreCase) || c.Label.Equals(keyOrLabel, StringComparison.OrdinalIgnoreCase));

    private static string F(double v) => v.ToString("0.#####", CultureInfo.InvariantCulture);

    public static string QueryFor(NearbyCategory cat, GeoPoint center, double radiusMeters)
    {
        string around = $"(around:{radiusMeters:0},{F(center.Lat)},{F(center.Lon)})";
        var parts = cat.Filters.SelectMany(f => new[] { $"node[{f}]{around};", $"way[{f}]{around};" });
        return $"[out:json][timeout:20];({string.Join("", parts)});out center 60;";
    }

    /// <summary>Places of the category within <paramref name="radiusMeters"/> of the center, nearest first (up to 40).</summary>
    public static async Task<List<Place>> SearchAsync(NearbyCategory cat, GeoPoint center, double radiusMeters, CancellationToken ct = default)
    {
        radiusMeters = Math.Clamp(radiusMeters, 300, 25_000);
        string url = "https://overpass-api.de/api/interpreter?data=" + Uri.EscapeDataString(QueryFor(cat, center, radiusMeters));
        string? json;
        if (FakeWeb != null) json = FakeWeb(url);
        else if (Offline) json = null;
        else
        {
            try
            {
                using var response = await TileService.Client.GetAsync(url, ct);
                json = response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(ct) : null;
            }
            catch (OperationCanceledException) { throw; }
            catch { json = null; }
        }
        if (json == null) throw new RoutingException("Couldn't reach OpenStreetMap's places service (Overpass). Check your internet connection, or try again in a minute; it's a shared free service and is sometimes busy.");
        return Parse(json, center, cat);
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    public static List<Place> Parse(string json, GeoPoint center, NearbyCategory cat)
    {
        var list = new List<(double d, Place p)>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("elements", out var els)) return [];
        var seen = new HashSet<string>();
        foreach (var e in els.EnumerateArray())
        {
            if (!e.TryGetProperty("tags", out var tags)) continue;
            double lat, lon;
            if (e.TryGetProperty("lat", out var la)) { lat = la.GetDouble(); lon = e.GetProperty("lon").GetDouble(); }
            else if (e.TryGetProperty("center", out var c)) { lat = c.GetProperty("lat").GetDouble(); lon = c.GetProperty("lon").GetDouble(); }
            else continue;
            string? name = Str(tags, "name") ?? Str(tags, "brand") ?? Str(tags, "operator");
            if (name == null) continue;
            var at = new GeoPoint(lon, lat);
            string type = Str(tags, "amenity") ?? Str(tags, "tourism") ?? Str(tags, "shop") ?? Str(tags, "leisure") ?? "";
            if (!seen.Add(name + "|" + Math.Round(lat, 3) + "|" + Math.Round(lon, 3))) continue;
            string? number = Str(tags, "addr:housenumber"), street = Str(tags, "addr:street"), city = Str(tags, "addr:city");
            string address = string.Join(", ", new[] { street == null ? null : number != null ? $"{number} {street}" : street, city }.Where(x => x != null));
            var facts = new List<string>();
            string what = GeoSearch.Pretty(type);
            if (Str(tags, "cuisine") is string cuisine) what += " · " + string.Join(", ", cuisine.Split(';').Select(GeoSearch.Pretty));
            if (what.Length > 0) facts.Add("Type|" + what);
            if (address.Length > 0) facts.Add("Address|" + address);
            if (Str(tags, "opening_hours") is string hours) facts.Add("Hours|" + hours.Replace(";", "; "));
            if ((Str(tags, "phone") ?? Str(tags, "contact:phone")) is string phone) facts.Add("Phone|" + phone);
            if ((Str(tags, "website") ?? Str(tags, "contact:website")) is string web) facts.Add("Website|" + web);
            if (Str(tags, "fuel:diesel") == "yes") facts.Add("Diesel|Yes");
            if (Str(tags, "socket:type2") is string t2) facts.Add("Type 2 plugs|" + t2);
            if (Str(tags, "capacity") is string cap) facts.Add("Spaces|" + cap);
            double d = Geo.Distance(center, at);
            string osmType = Str(e, "type") ?? "node";
            string id = e.TryGetProperty("id", out var idv) ? idv.ToString() : "";
            var kind = GeoSearch.KindFor(Str(tags, "amenity") != null ? "amenity" : Str(tags, "tourism") != null ? "tourism" : Str(tags, "shop") != null ? "shop" : "leisure", type);
            list.Add((d, new Place
            {
                Id = $"osm:{osmType}{id}", Name = name, Lat = lat, Lon = lon, Kind = kind,
                Area = (address.Length > 0 ? address + " · " : "") + Geo.FormatDistance(d) + " away",
                Description = what.Length > 0 ? what + ". From OpenStreetMap." : "From OpenStreetMap.",
                ViewRadius = 4_000_000, Facts = facts.ToArray(),
                OsmUrl = id.Length > 0 ? $"https://www.openstreetmap.org/{osmType}/{id}" : null,
            }));
        }
        return list.OrderBy(x => x.d).Take(40).Select(x => x.p).ToList();
    }
}

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using GlobeHawk.Models;

namespace GlobeHawk.Services;

/// <summary>A photo near a place: from Wikimedia Commons (free, no account) or Mapillary (street-level, free key).</summary>
public sealed record GeoPhoto(string Id, string ThumbUrl, string FullUrl, string PageUrl, GeoPoint At, string Title, string Credit, string License, DateTime? Taken, double? Heading, string? Sequence);

/// <summary>
/// Place photos from Wikimedia Commons (freely licensed photos with locations; each shows its author and license)
/// and street-level photos for Street View from Mapillary (needs a free Mapillary access token).
/// </summary>
public static class Photos
{
    public static Func<string, string?>? FakeWeb { get; set; }
    public static bool Offline => (SelfTest.IsRunning || Screenshots.IsRunning) && FakeWeb == null;

    private static string F(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    private static async Task<string?> GetAsync(string url, CancellationToken ct)
    {
        if (FakeWeb != null) return FakeWeb(url);
        if (Offline) return null;
        try
        {
            using var response = await TileService.Client.GetAsync(url, ct);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(ct) : null;
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    public static string CommonsUrl(GeoPoint p, double radiusMeters, int limit) =>
        "https://commons.wikimedia.org/w/api.php?action=query&format=json&generator=geosearch&ggsnamespace=6" +
        $"&ggscoord={F(p.Lat)}%7C{F(p.Lon)}&ggsradius={Math.Clamp((int)radiusMeters, 10, 10000)}&ggslimit={limit}" +
        "&prop=imageinfo%7Ccoordinates&iiprop=url%7Cextmetadata&iiurlwidth=480&iiextmetadatafilter=Artist%7CLicenseShortName%7CDateTimeOriginal%7CObjectName";

    /// <summary>Freely licensed photos taken near a point, nearest first. Empty if none or no internet.</summary>
    public static async Task<List<GeoPhoto>> NearAsync(GeoPoint p, double radiusMeters = 800, int limit = 12, CancellationToken ct = default)
    {
        string? json = await GetAsync(CommonsUrl(p, radiusMeters, limit), ct);
        return json == null ? [] : ParseCommons(json, p);
    }

    private static string Clean(string html) => System.Net.WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", "")).Trim();

    public static List<GeoPhoto> ParseCommons(string json, GeoPoint near)
    {
        var list = new List<(double d, GeoPhoto p)>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("query", out var q) || !q.TryGetProperty("pages", out var pages)) return [];
        foreach (var page in pages.EnumerateObject())
        {
            var pg = page.Value;
            if (!pg.TryGetProperty("imageinfo", out var infos) || infos.GetArrayLength() == 0) continue;
            var info = infos[0];
            string thumb = info.TryGetProperty("thumburl", out var t) ? t.GetString() ?? "" : "";
            string full = info.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
            string pageUrl = info.TryGetProperty("descriptionurl", out var du) ? du.GetString() ?? "" : "";
            if (thumb.Length == 0 || Regex.IsMatch(full, @"\.(svg|pdf|tif|tiff|ogg|webm|ogv|djvu)$", RegexOptions.IgnoreCase)) continue;
            GeoPoint at = near;
            if (pg.TryGetProperty("coordinates", out var cs) && cs.GetArrayLength() > 0)
                at = new GeoPoint(cs[0].GetProperty("lon").GetDouble(), cs[0].GetProperty("lat").GetDouble());
            string Meta(string key) => info.TryGetProperty("extmetadata", out var m) && m.TryGetProperty(key, out var v) && v.TryGetProperty("value", out var vv) ? Clean(vv.GetString() ?? "") : "";
            string title = Meta("ObjectName");
            if (title.Length == 0) title = Regex.Replace(pg.GetProperty("title").GetString() ?? "", @"^File:|\.[a-zA-Z]+$", "").Replace('_', ' ');
            DateTime? taken = DateTime.TryParse(Meta("DateTimeOriginal"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var dt) ? dt : null;
            string credit = Meta("Artist");
            if (credit.Length > 80) credit = credit[..80] + "…";
            list.Add((Geo.Distance(near, at), new GeoPhoto(page.Name, thumb, full, pageUrl, at, title, credit.Length > 0 ? credit : "Unknown author", Meta("LicenseShortName"), taken, null, null)));
        }
        return list.OrderBy(x => x.d).Select(x => x.p).ToList();
    }

    // ----- Mapillary (Street View) -----

    public static string MapillaryUrl(GeoPoint p, double radiusMeters, string token)
    {
        double dLat = radiusMeters / 111_320.0, dLon = dLat / Math.Max(0.1, Math.Cos(Geo.Rad(p.Lat)));
        return "https://graph.mapillary.com/images?fields=id,thumb_1024_url,thumb_2048_url,computed_geometry,geometry,captured_at,compass_angle,computed_compass_angle,sequence,creator" +
               $"&bbox={F(p.Lon - dLon)},{F(p.Lat - dLat)},{F(p.Lon + dLon)},{F(p.Lat + dLat)}&limit=60&access_token={Uri.EscapeDataString(token)}";
    }

    /// <summary>Street-level photos near a point, nearest first (needs a Mapillary key). Null if it couldn't be reached.</summary>
    public static async Task<List<GeoPhoto>?> StreetAsync(GeoPoint p, string token, double radiusMeters = 120, CancellationToken ct = default)
    {
        string? json = await GetAsync(MapillaryUrl(p, radiusMeters, token), ct);
        return json == null ? null : ParseMapillary(json, p);
    }

    public static List<GeoPhoto> ParseMapillary(string json, GeoPoint near)
    {
        var list = new List<(double d, GeoPhoto p)>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("data", out var data)) return [];
        foreach (var e in data.EnumerateArray())
        {
            string id = e.GetProperty("id").GetString() ?? "";
            string thumb = e.TryGetProperty("thumb_1024_url", out var t) ? t.GetString() ?? "" : "";
            string full = e.TryGetProperty("thumb_2048_url", out var f) ? f.GetString() ?? thumb : thumb;
            if (thumb.Length == 0) continue;
            var geom = e.TryGetProperty("computed_geometry", out var cg) ? cg : e.GetProperty("geometry");
            var c = geom.GetProperty("coordinates");
            var at = new GeoPoint(c[0].GetDouble(), c[1].GetDouble());
            DateTime? taken = e.TryGetProperty("captured_at", out var ca) && ca.ValueKind == JsonValueKind.Number ? DateTimeOffset.FromUnixTimeMilliseconds(ca.GetInt64()).LocalDateTime : null;
            double? heading = e.TryGetProperty("computed_compass_angle", out var h) && h.ValueKind == JsonValueKind.Number ? h.GetDouble()
                : e.TryGetProperty("compass_angle", out var h2) && h2.ValueKind == JsonValueKind.Number ? h2.GetDouble() : null;
            string? seq = e.TryGetProperty("sequence", out var s) ? s.GetString() : null;
            string creator = e.TryGetProperty("creator", out var cr) && cr.TryGetProperty("username", out var un) ? un.GetString() ?? "" : "";
            list.Add((Geo.Distance(near, at), new GeoPhoto(id, thumb, full, $"https://www.mapillary.com/app/?pKey={id}", at, "Street-level photo", creator.Length > 0 ? creator : "Mapillary contributor", "CC BY-SA 4.0", taken, heading, seq)));
        }
        return list.OrderBy(x => x.d).Select(x => x.p).ToList();
    }

    /// <summary>"N", "NE"… for a compass heading.</summary>
    public static string Compass(double heading) => new[] { "N", "NE", "E", "SE", "S", "SW", "W", "NW" }[(int)Math.Round(((heading % 360) + 360) % 360 / 45) % 8];
}

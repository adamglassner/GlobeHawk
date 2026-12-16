using System.Globalization;

namespace GlobeHawk.Models;

/// <summary>
/// A source of 256-pixel Web Mercator map tiles: street maps, satellite imagery or an overlay like place names or
/// traffic. GlobeHawk draws them on both the flat map and the globe. Free sources work for everyone; a few use an
/// optional free key the person pastes into Layers &amp; imagery.
/// </summary>
public sealed class TileSource
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    /// <summary>URL with {z}, {x}, {y}, and optionally {s} (subdomain), {key}, {date} or {bbox} (Web Mercator meters, for WMS).</summary>
    public required string Url { get; init; }
    public string[] Subdomains { get; init; } = [];
    public int MaxZoom { get; init; } = 19;
    /// <summary>Drawn on top of a base map (transparent tiles).</summary>
    public bool Overlay { get; init; }
    /// <summary>The tiles have their own place names, so GlobeHawk's built-in city and sea names are hidden.</summary>
    public bool HasLabels { get; init; }
    /// <summary>Credit the source requires, shown on the map.</summary>
    public required string Attribution { get; init; }
    public string AttributionUrl { get; init; } = "";
    /// <summary>Which key in Layers &amp; imagery this source needs, or null for none.</summary>
    public string? KeyName { get; init; }
    /// <summary>Imagery for a single day (yesterday, UTC): {date} in the URL.</summary>
    public bool Daily { get; init; }
    public double Opacity { get; init; } = 1;
    /// <summary>The most simultaneous downloads this source allows (OpenStreetMap asks for no more than 2).</summary>
    public int MaxConnections { get; init; } = 4;
    /// <summary>How long a downloaded tile is used before it's checked again.</summary>
    public TimeSpan Freshness { get; init; } = TimeSpan.FromDays(7);

    /// <summary>The date used for daily imagery: yesterday in UTC (today's isn't complete yet).</summary>
    public static string ImageryDate => DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The folder name in the tile cache (daily imagery gets one per day).</summary>
    public string CacheId => Daily ? $"{Id}-{ImageryDate}" : Id;

    public string UrlFor(int z, int x, int y, string? key)
    {
        string url = Url.Replace("{z}", z.ToString(CultureInfo.InvariantCulture))
            .Replace("{x}", x.ToString(CultureInfo.InvariantCulture))
            .Replace("{y}", y.ToString(CultureInfo.InvariantCulture))
            .Replace("{key}", Uri.EscapeDataString(key ?? ""))
            .Replace("{date}", ImageryDate);
        if (Subdomains.Length > 0) url = url.Replace("{s}", Subdomains[Math.Abs(x + y) % Subdomains.Length]);
        if (url.Contains("{bbox}"))
        {
            // Web Mercator bounds of the tile, in meters.
            const double half = 20037508.342789244;
            double size = 2 * half / (1 << z);
            double minX = -half + x * size, maxX = minX + size, maxY = half - y * size, minY = maxY - size;
            url = url.Replace("{bbox}", string.Join(",", new[] { minX, minY, maxX, maxY }.Select(v => v.ToString("0.###", CultureInfo.InvariantCulture))));
        }
        return url;
    }
}

/// <summary>Every tile source GlobeHawk knows, and which one each map style uses.</summary>
public static class TileSources
{
    private const string Osm = "© OpenStreetMap contributors";
    private const string OsmUrl = "https://www.openstreetmap.org/copyright";
    private const string Gibs = "https://gibs.earthdata.nasa.gov/wmts/epsg3857/best/";

    public static readonly TileSource Streets = new()
    {
        Id = "osm", Name = "Streets", HasLabels = true, MaxZoom = 19, MaxConnections = 2,
        Description = "The OpenStreetMap street map: roads, buildings, businesses and place names everywhere on Earth.",
        Url = "https://tile.openstreetmap.org/{z}/{x}/{y}.png", Attribution = Osm, AttributionUrl = OsmUrl,
    };

    public static readonly TileSource BlueMarble = new()
    {
        Id = "bluemarble", Name = "Satellite (NASA Blue Marble)", MaxZoom = 8,
        Description = "NASA's cloud-free Blue Marble satellite mosaic with shaded relief and ocean depths. Free, sharp to about city level.",
        Url = Gibs + "BlueMarble_ShadedRelief_Bathymetry/default/GoogleMapsCompatible_Level8/{z}/{y}/{x}.jpeg",
        Attribution = "Imagery: NASA Blue Marble (GIBS)", AttributionUrl = "https://earthdata.nasa.gov/gibs",
        Freshness = TimeSpan.FromDays(90),
    };

    public static readonly TileSource SatelliteHd = new()
    {
        Id = "maptiler-satellite", Name = "Satellite HD (MapTiler)", MaxZoom = 20, KeyName = "MapTiler",
        Description = "High-resolution satellite and aerial imagery down to street level. Needs a free MapTiler key.",
        Url = "https://api.maptiler.com/tiles/satellite-v2/{z}/{x}/{y}.jpg?key={key}",
        Attribution = "© MapTiler © OpenStreetMap contributors", AttributionUrl = "https://www.maptiler.com/copyright/",
        Freshness = TimeSpan.FromDays(30),
    };

    public static readonly TileSource Clouds = new()
    {
        Id = "viirs", Name = "Yesterday's clouds (NASA VIIRS)", MaxZoom = 9, Daily = true,
        Description = "The whole Earth as the VIIRS satellite saw it yesterday: real clouds, storms, smoke and snow.",
        Url = Gibs + "VIIRS_SNPP_CorrectedReflectance_TrueColor/default/{date}/GoogleMapsCompatible_Level9/{z}/{y}/{x}.jpg",
        Attribution = "Imagery: NASA VIIRS (GIBS)", AttributionUrl = "https://earthdata.nasa.gov/gibs",
        Freshness = TimeSpan.FromDays(365),
    };

    public static readonly TileSource NightLights = new()
    {
        Id = "blackmarble", Name = "Night lights (NASA Black Marble)", MaxZoom = 8,
        Description = "Earth at night: city lights seen from space.",
        Url = Gibs + "VIIRS_Black_Marble/default/GoogleMapsCompatible_Level8/{z}/{y}/{x}.png",
        Attribution = "Imagery: NASA Black Marble (GIBS)", AttributionUrl = "https://earthdata.nasa.gov/gibs",
        Freshness = TimeSpan.FromDays(90),
    };

    public static readonly TileSource Terrain = new()
    {
        Id = "opentopomap", Name = "Terrain (OpenTopoMap)", HasLabels = true, MaxZoom = 17, MaxConnections = 2,
        Subdomains = ["a", "b", "c"],
        Description = "A topographic map with contour lines, hill shading, trails and peaks.",
        Url = "https://{s}.tile.opentopomap.org/{z}/{x}/{y}.png",
        Attribution = "© OpenStreetMap contributors, SRTM · style © OpenTopoMap (CC-BY-SA)", AttributionUrl = "https://opentopomap.org/about",
    };

    public static readonly TileSource Transit = new()
    {
        Id = "opnvkarte", Name = "Transit (ÖPNVKarte)", HasLabels = true, MaxZoom = 18, MaxConnections = 2,
        Description = "Public transportation: bus, tram, subway and train lines and stops.",
        Url = "https://tile.memomaps.de/tilegen/{z}/{x}/{y}.png",
        Attribution = "© OpenStreetMap contributors · map © memomaps.de (CC-BY-SA)", AttributionUrl = "https://memomaps.de/",
    };

    public static readonly TileSource Biking = new()
    {
        Id = "cyclosm", Name = "Biking (CyclOSM)", HasLabels = true, MaxZoom = 20, MaxConnections = 2,
        Subdomains = ["a", "b", "c"],
        Description = "Bike lanes, cycle routes, trails, bike parking and repair stations.",
        Url = "https://{s}.tile-cyclosm.openstreetmap.fr/cyclosm/{z}/{x}/{y}.png",
        Attribution = "© OpenStreetMap contributors · style © CyclOSM", AttributionUrl = "https://www.cyclosm.org/",
    };

    public static readonly TileSource Labels = new()
    {
        Id = "gibs-labels", Name = "Place names", Overlay = true, MaxZoom = 13,
        Description = "Country, city and place names on top of satellite imagery.",
        Url = Gibs + "Reference_Labels_15m/default/GoogleMapsCompatible_Level13/{z}/{y}/{x}.png",
        Attribution = "Labels © OpenStreetMap contributors (NASA GIBS)", AttributionUrl = OsmUrl, Freshness = TimeSpan.FromDays(90),
    };

    public static readonly TileSource Borders = new()
    {
        Id = "gibs-borders", Name = "Borders and roads", Overlay = true, MaxZoom = 13,
        Description = "Country and state borders, coastlines and major roads on top of satellite imagery.",
        Url = Gibs + "Reference_Features_15m/default/GoogleMapsCompatible_Level13/{z}/{y}/{x}.png",
        Attribution = "Borders © OpenStreetMap contributors (NASA GIBS)", AttributionUrl = OsmUrl, Freshness = TimeSpan.FromDays(90),
    };

    public static readonly TileSource Traffic = new()
    {
        Id = "tomtom-traffic", Name = "Live traffic (TomTom)", Overlay = true, MaxZoom = 18, KeyName = "TomTom",
        Freshness = TimeSpan.FromMinutes(2),
        Description = "Live traffic speeds on roads: green is moving, red is slow. Needs a free TomTom key.",
        Url = "https://api.tomtom.com/traffic/map/4/tile/flow/relative0/{z}/{x}/{y}.png?key={key}",
        Attribution = "Traffic © TomTom", AttributionUrl = "https://www.tomtom.com/",
    };

    public static readonly TileSource Fires = new()
    {
        Id = "firms", Name = "Wildfires (NASA FIRMS)", Overlay = true, MaxZoom = 14, KeyName = "FIRMS",
        Freshness = TimeSpan.FromMinutes(30),
        Description = "Active fires detected by satellite in the last 24 hours. Needs a free NASA FIRMS map key.",
        Url = "https://firms.modaps.eosdis.nasa.gov/mapserver/wms/fires/{key}/?SERVICE=WMS&REQUEST=GetMap&VERSION=1.1.1&LAYERS=fires_viirs_24,fires_modis_24&STYLES=&SRS=EPSG:3857&BBOX={bbox}&WIDTH=256&HEIGHT=256&FORMAT=image/png&TRANSPARENT=true",
        Attribution = "Fires: NASA FIRMS", AttributionUrl = "https://firms.modaps.eosdis.nasa.gov/",
    };

    public static readonly IReadOnlyList<TileSource> All = [Streets, BlueMarble, SatelliteHd, Clouds, NightLights, Terrain, Transit, Biking, Labels, Borders, Traffic, Fires];

    /// <summary>The optional keys, with where to get one.</summary>
    public static readonly IReadOnlyList<(string Name, string Unlocks, string SignUp)> Keys =
    [
        ("MapTiler", "Satellite HD: sharp satellite imagery down to street level", "https://cloud.maptiler.com/account/keys/"),
        ("TomTom", "Live traffic on the map", "https://developer.tomtom.com/user/register"),
        ("FIRMS", "Wildfires detected by satellite (NASA FIRMS map key)", "https://firms.modaps.eosdis.nasa.gov/api/map_key/"),
        ("Mapillary", "Street View: street-level photos (Mapillary client access token, free)", "https://www.mapillary.com/dashboard/developers"),
    ];

    public static TileSource? Find(string id) => All.FirstOrDefault(s => s.Id == id);
}

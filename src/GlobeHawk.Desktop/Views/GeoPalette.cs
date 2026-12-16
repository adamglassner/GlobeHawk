using System.Windows.Media;

namespace GlobeHawk.Views;

/// <summary>Map and globe styles. Default is the OpenStreetMap street map; Simple is GlobeHawk's built-in world, which
/// needs no internet.</summary>
public enum MapStyle { Default, Satellite, Terrain, Transit, Biking, Clouds, NightLights, Simple }

/// <summary>Colors for drawing the world in one style, in light or dark mode. Brushes are frozen and cached.</summary>
public sealed class GeoPalette
{
    public required Brush Water { get; init; }
    public required Brush Land { get; init; }
    public Brush? LandIce { get; init; }
    public Brush? LandArid { get; init; }
    /// <summary>For the flat map: land colored by latitude (mapping in 0…1 Mercator units, top to bottom).</summary>
    public Brush? LandByLatitude { get; init; }
    public required Color Coast { get; init; }
    public required Brush CityDot { get; init; }
    public required Brush CityText { get; init; }
    public required Brush OceanText { get; init; }
    public required Brush ContinentText { get; init; }
    public required Brush Halo { get; init; }
    public required Color Grid { get; init; }
    public required bool Dark { get; init; }

    private static readonly Dictionary<(MapStyle, bool), GeoPalette> Cache = new();

    public static GeoPalette For(MapStyle style, bool dark)
    {
        if (Cache.TryGetValue((style, dark), out var p)) return p;
        p = style switch
        {
            MapStyle.Satellite or MapStyle.Clouds or MapStyle.NightLights => Satellite(),
            MapStyle.Terrain => dark ? DefaultDark() : Terrain(),
            _ => dark ? DefaultDark() : DefaultLight(),
        };
        Cache[(style, dark)] = p;
        return p;
    }

    public static SolidColorBrush B(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    public static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static GeoPalette DefaultLight() => new()
    {
        Water = B("#AAD3EC"), Land = B("#F4F1EA"), LandIce = B("#FFFFFF"), Coast = C("#8DB7CF"),
        CityDot = B("#4A5560"), CityText = B("#2B3138"), OceanText = B("#4F86A8"), ContinentText = B("#6B6559"),
        Halo = B("#F4F1EA"), Grid = C("#304F86A8"), Dark = false,
    };

    private static GeoPalette DefaultDark() => new()
    {
        Water = B("#17263C"), Land = B("#253244"), LandIce = B("#33445A"), Coast = C("#3A5470"),
        CityDot = B("#C9D4E0"), CityText = B("#E3EAF2"), OceanText = B("#6F8FB0"), ContinentText = B("#93A3B5"),
        Halo = B("#17263C"), Grid = C("#306F8FB0"), Dark = true,
    };

    private static GeoPalette Terrain() => new()
    {
        Water = B("#9CCBE3"), Land = B("#DCE6C6"), LandIce = B("#FAFCFD"), LandArid = B("#EADFC0"), Coast = C("#7FAFC9"),
        LandByLatitude = LatitudeBrush(false),
        CityDot = B("#3F4A3A"), CityText = B("#26301F"), OceanText = B("#3F7896"), ContinentText = B("#5D664B"),
        Halo = B("#EEF2E2"), Grid = C("#303F7896"), Dark = false,
    };

    private static GeoPalette Satellite() => new()
    {
        Water = B("#0F3559"), Land = B("#3E6B36"), LandIce = B("#DCE7EE"), LandArid = B("#8F7F52"), Coast = C("#5D8E8A"),
        LandByLatitude = LatitudeBrush(true),
        CityDot = B("#FFFFFF"), CityText = B("#FFFFFF"), OceanText = B("#9EC2E6"), ContinentText = B("#E6EEF5"),
        Halo = B("#B0000000"), Grid = C("#40FFFFFF"), Dark = true,
    };

    /// <summary>Ice near the poles, forest, grassland and desert belts by latitude. The gradient runs down the
    /// 0…1 Mercator square, so the stops are placed at the Mercator Y of each latitude.</summary>
    private static Brush LatitudeBrush(bool satellite)
    {
        (double lat, string sat, string terrain)[] belts =
        [
            (84, "#E4ECF2", "#FAFCFD"), (70, "#D0DCE2", "#F2F5F4"), (64, "#56704A", "#D2DEC0"), (52, "#2F5A2C", "#C9DCB0"),
            (40, "#5F7A3E", "#DCE3BE"), (30, "#9B8655", "#EBDDB8"), (20, "#A08A5A", "#EEE0BC"), (12, "#5E7A36", "#D5E2B4"),
            (0, "#22512A", "#BFD9A8"), (-12, "#3E6B30", "#CCDDAF"), (-24, "#8C7A4E", "#E6D9B4"), (-34, "#6B7A44", "#D8E0B8"),
            (-46, "#4C6A3C", "#D0DDBA"), (-60, "#C9D6DC", "#EEF3F2"), (-70, "#E8EFF3", "#FAFCFD"),
        ];
        var g = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new(0, 0), EndPoint = new(0, 1) };
        foreach (var (lat, sat, terrain) in belts)
        {
            double y = Models.Geo.Mercator(new Models.GeoPoint(0, lat)).Y;
            g.GradientStops.Add(new GradientStop(C(satellite ? sat : terrain), y));
        }
        g.Freeze();
        return g;
    }

    private static readonly HashSet<string> Icy = ["Antarctica", "Greenland", "Svalbard", "Ellesmere Island", "Novaya Zemlya", "Baffin Island", "Victoria Island"];
    private static readonly HashSet<string> Arid = ["Australia", "Africa"];

    /// <summary>Land color for one outline on the globe (the globe can't use the latitude gradient).</summary>
    public Brush LandFor(string outline) =>
        Icy.Contains(outline) && LandIce != null ? LandIce :
        Arid.Contains(outline) && LandArid != null ? LandArid :
        Land;
}

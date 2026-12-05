namespace GlobeHawk.Models;

/// <summary>One closed outline: a landmass, island or lake. <see cref="Points"/> holds lon, lat, lon, lat…</summary>
public sealed class Outline(string name, double[] points)
{
    public string Name { get; } = name;
    public IReadOnlyList<GeoPoint> Points { get; } = ToPoints(points);

    /// <summary>The same outline with long edges split every 3° so they bend properly on the globe.</summary>
    public IReadOnlyList<GeoPoint> Dense => _dense ??= Densify(Points, 3);
    private IReadOnlyList<GeoPoint>? _dense;

    private static GeoPoint[] ToPoints(double[] p)
    {
        if (p.Length % 2 != 0) throw new ArgumentException("Outline needs lon, lat pairs");
        var pts = new GeoPoint[p.Length / 2];
        for (int i = 0; i < pts.Length; i++) pts[i] = new GeoPoint(p[i * 2], p[i * 2 + 1]);
        return pts;
    }

    private static List<GeoPoint> Densify(IReadOnlyList<GeoPoint> pts, double step)
    {
        var list = new List<GeoPoint>(pts.Count * 2);
        for (int i = 0; i < pts.Count; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % pts.Count];
            list.Add(a);
            double span = Math.Max(Math.Abs(b.Lon - a.Lon), Math.Abs(b.Lat - a.Lat));
            int n = (int)Math.Ceiling(span / step);
            for (int k = 1; k < n; k++)
            {
                double t = (double)k / n;
                list.Add(new GeoPoint(a.Lon + (b.Lon - a.Lon) * t, a.Lat + (b.Lat - a.Lat) * t));
            }
        }
        return list;
    }
}

/// <summary>A city dot on the globe and map. Rank 1 shows first when zoomed out, rank 3 only up close.</summary>
public sealed record City(string Name, string Country, double Lat, double Lon, int Rank)
{
    public GeoPoint Point => new(Lon, Lat);
}

/// <summary>A name written across an ocean, sea or continent.</summary>
public sealed record MapLabel(string Name, double Lat, double Lon, LabelKind Kind)
{
    public GeoPoint Point => new(Lon, Lat);
}

public enum LabelKind { Ocean, Sea, Continent }

/// <summary>The shell's built-in world: coastlines (WorldData.Outlines.cs), cities and labels.</summary>
public static partial class WorldData
{
    public static readonly IReadOnlyList<City> Cities =
    [
        new("New York", "United States", 40.7128, -74.0060, 1),
        new("Los Angeles", "United States", 34.0522, -118.2437, 1),
        new("Chicago", "United States", 41.8781, -87.6298, 1),
        new("Toronto", "Canada", 43.6532, -79.3832, 1),
        new("Mexico City", "Mexico", 19.4326, -99.1332, 1),
        new("São Paulo", "Brazil", -23.5505, -46.6333, 1),
        new("Buenos Aires", "Argentina", -34.6037, -58.3816, 1),
        new("London", "United Kingdom", 51.5074, -0.1278, 1),
        new("Paris", "France", 48.8566, 2.3522, 1),
        new("Moscow", "Russia", 55.7558, 37.6173, 1),
        new("Cairo", "Egypt", 30.0444, 31.2357, 1),
        new("Lagos", "Nigeria", 6.5244, 3.3792, 1),
        new("Johannesburg", "South Africa", -26.2041, 28.0473, 1),
        new("Istanbul", "Türkiye", 41.0082, 28.9784, 1),
        new("Dubai", "United Arab Emirates", 25.2048, 55.2708, 1),
        new("Mumbai", "India", 19.0760, 72.8777, 1),
        new("Delhi", "India", 28.7041, 77.1025, 1),
        new("Beijing", "China", 39.9042, 116.4074, 1),
        new("Shanghai", "China", 31.2304, 121.4737, 1),
        new("Tokyo", "Japan", 35.6762, 139.6503, 1),
        new("Seoul", "South Korea", 37.5665, 126.9780, 1),
        new("Singapore", "Singapore", 1.3521, 103.8198, 1),
        new("Jakarta", "Indonesia", -6.2088, 106.8456, 1),
        new("Sydney", "Australia", -33.8688, 151.2093, 1),
        new("San Francisco", "United States", 37.7749, -122.4194, 2),
        new("Seattle", "United States", 47.6062, -122.3321, 2),
        new("Denver", "United States", 39.7392, -104.9903, 2),
        new("Houston", "United States", 29.7604, -95.3698, 2),
        new("Atlanta", "United States", 33.7490, -84.3880, 2),
        new("Miami", "United States", 25.7617, -80.1918, 2),
        new("Washington", "United States", 38.9072, -77.0369, 2),
        new("Vancouver", "Canada", 49.2827, -123.1207, 2),
        new("Montréal", "Canada", 45.5019, -73.5674, 2),
        new("Anchorage", "United States", 61.2181, -149.9003, 2),
        new("Honolulu", "United States", 21.3069, -157.8583, 2),
        new("Bogotá", "Colombia", 4.7110, -74.0721, 2),
        new("Lima", "Peru", -12.0464, -77.0428, 2),
        new("Santiago", "Chile", -33.4489, -70.6693, 2),
        new("Rio de Janeiro", "Brazil", -22.9068, -43.1729, 2),
        new("Madrid", "Spain", 40.4168, -3.7038, 2),
        new("Berlin", "Germany", 52.5200, 13.4050, 2),
        new("Rome", "Italy", 41.9028, 12.4964, 2),
        new("Stockholm", "Sweden", 59.3293, 18.0686, 2),
        new("Reykjavík", "Iceland", 64.1466, -21.9426, 2),
        new("Nairobi", "Kenya", -1.2921, 36.8219, 2),
        new("Cape Town", "South Africa", -33.9249, 18.4241, 2),
        new("Riyadh", "Saudi Arabia", 24.7136, 46.6753, 2),
        new("Tehran", "Iran", 35.6892, 51.3890, 2),
        new("Karachi", "Pakistan", 24.8607, 67.0011, 2),
        new("Bangkok", "Thailand", 13.7563, 100.5018, 2),
        new("Hong Kong", "China", 22.3193, 114.1694, 2),
        new("Manila", "Philippines", 14.5995, 120.9842, 2),
        new("Melbourne", "Australia", -37.8136, 144.9631, 2),
        new("Perth", "Australia", -31.9505, 115.8605, 2),
        new("Auckland", "New Zealand", -36.8485, 174.7633, 2),
        new("Boston", "United States", 42.3601, -71.0589, 3),
        new("Philadelphia", "United States", 39.9526, -75.1652, 3),
        new("Dallas", "United States", 32.7767, -96.7970, 3),
        new("Phoenix", "United States", 33.4484, -112.0740, 3),
        new("Las Vegas", "United States", 36.1699, -115.1398, 3),
        new("Salt Lake City", "United States", 40.7608, -111.8910, 3),
        new("Minneapolis", "United States", 44.9778, -93.2650, 3),
        new("Nashville", "United States", 36.1627, -86.7816, 3),
        new("New Orleans", "United States", 29.9511, -90.0715, 3),
        new("Orlando", "United States", 28.5384, -81.3789, 3),
        new("Havana", "Cuba", 23.1136, -82.3666, 3),
        new("Dublin", "Ireland", 53.3498, -6.2603, 3),
        new("Amsterdam", "Netherlands", 52.3676, 4.9041, 3),
        new("Lisbon", "Portugal", 38.7223, -9.1393, 3),
        new("Athens", "Greece", 37.9838, 23.7275, 3),
        new("Oslo", "Norway", 59.9139, 10.7522, 3),
        new("Warsaw", "Poland", 52.2297, 21.0122, 3),
        new("Kyiv", "Ukraine", 50.4501, 30.5234, 3),
        new("Casablanca", "Morocco", 33.5731, -7.5898, 3),
        new("Addis Ababa", "Ethiopia", 8.9806, 38.7578, 3),
        new("Kolkata", "India", 22.5726, 88.3639, 3),
        new("Kathmandu", "Nepal", 27.7172, 85.3240, 3),
        new("Hanoi", "Vietnam", 21.0278, 105.8342, 3),
        new("Osaka", "Japan", 34.6937, 135.5023, 3),
        new("Brisbane", "Australia", -27.4698, 153.0251, 3),
    ];

    public static readonly IReadOnlyList<MapLabel> Labels =
    [
        new("Pacific Ocean", 10, -150, LabelKind.Ocean),
        new("Pacific Ocean", 5, 165, LabelKind.Ocean),
        new("Atlantic Ocean", 25, -45, LabelKind.Ocean),
        new("Atlantic Ocean", -20, -15, LabelKind.Ocean),
        new("Indian Ocean", -20, 78, LabelKind.Ocean),
        new("Arctic Ocean", 82, 30, LabelKind.Ocean),
        new("Southern Ocean", -60, 40, LabelKind.Ocean),
        new("Gulf of Mexico", 25, -90, LabelKind.Sea),
        new("Caribbean Sea", 15, -75, LabelKind.Sea),
        new("Hudson Bay", 59.5, -86, LabelKind.Sea),
        new("Mediterranean Sea", 34.5, 18, LabelKind.Sea),
        new("Arabian Sea", 15, 64, LabelKind.Sea),
        new("Bay of Bengal", 15, 88, LabelKind.Sea),
        new("South China Sea", 14, 114, LabelKind.Sea),
        new("Coral Sea", -16, 155, LabelKind.Sea),
        new("Tasman Sea", -39, 162, LabelKind.Sea),
        new("North Sea", 56, 3, LabelKind.Sea),
        new("North America", 47, -102, LabelKind.Continent),
        new("South America", -12, -58, LabelKind.Continent),
        new("Europe", 52, 18, LabelKind.Continent),
        new("Africa", 8, 20, LabelKind.Continent),
        new("Asia", 50, 90, LabelKind.Continent),
        new("Australia", -25, 134, LabelKind.Continent),
        new("Antarctica", -82, 40, LabelKind.Continent),
    ];
}

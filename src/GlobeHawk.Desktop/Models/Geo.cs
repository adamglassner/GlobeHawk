namespace GlobeHawk.Models;

/// <summary>A point on Earth in degrees: longitude (east is +) and latitude (north is +).</summary>
public readonly record struct GeoPoint(double Lon, double Lat)
{
    public override string ToString() => Geo.FormatCoordinates(this);
}

/// <summary>Earth math shared by the Earth (globe) and Maps pages: distances, projections and formatting.</summary>
public static class Geo
{
    public const double EarthRadiusMeters = 6_371_000;
    public const double MetersPerMile = 1609.344;
    /// <summary>Web Mercator stops at about ±85.05° so the world is a square.</summary>
    public const double MaxMercatorLat = 85.05112878;

    public static double Rad(double deg) => deg * Math.PI / 180;
    public static double Deg(double rad) => rad * 180 / Math.PI;

    /// <summary>Wraps a longitude into −180…180.</summary>
    public static double WrapLon(double lon)
    {
        lon = (lon + 180) % 360;
        if (lon < 0) lon += 360;
        return lon - 180;
    }

    /// <summary>Great-circle distance in meters (haversine).</summary>
    public static double Distance(GeoPoint a, GeoPoint b)
    {
        double dLat = Rad(b.Lat - a.Lat), dLon = Rad(b.Lon - a.Lon);
        double h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                   Math.Cos(Rad(a.Lat)) * Math.Cos(Rad(b.Lat)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * EarthRadiusMeters * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    /// <summary>The point a fraction <paramref name="t"/> of the way along the great circle from a to b.</summary>
    public static GeoPoint Interpolate(GeoPoint a, GeoPoint b, double t)
    {
        double la1 = Rad(a.Lat), lo1 = Rad(a.Lon), la2 = Rad(b.Lat), lo2 = Rad(b.Lon);
        double x1 = Math.Cos(la1) * Math.Cos(lo1), y1 = Math.Cos(la1) * Math.Sin(lo1), z1 = Math.Sin(la1);
        double x2 = Math.Cos(la2) * Math.Cos(lo2), y2 = Math.Cos(la2) * Math.Sin(lo2), z2 = Math.Sin(la2);
        double dot = Math.Clamp(x1 * x2 + y1 * y2 + z1 * z2, -1, 1);
        double w = Math.Acos(dot);
        if (w < 1e-9) return a;
        double s = Math.Sin(w);
        double k1 = Math.Sin((1 - t) * w) / s, k2 = Math.Sin(t * w) / s;
        double x = k1 * x1 + k2 * x2, y = k1 * y1 + k2 * y2, z = k1 * z1 + k2 * z2;
        return new GeoPoint(Deg(Math.Atan2(y, x)), Deg(Math.Atan2(z, Math.Sqrt(x * x + y * y))));
    }

    // ----- Orthographic projection (the globe) -----

    /// <summary>Projects onto a unit globe seen from above <paramref name="center"/>: x right, y up, z toward the
    /// viewer. z &lt; 0 means the point is on the far side.</summary>
    public static (double X, double Y, double Z) Orthographic(GeoPoint p, GeoPoint center)
    {
        double lat = Rad(p.Lat), lat0 = Rad(center.Lat), dLon = Rad(p.Lon - center.Lon);
        double cosLat = Math.Cos(lat);
        double x = cosLat * Math.Sin(dLon);
        double y = Math.Cos(lat0) * Math.Sin(lat) - Math.Sin(lat0) * cosLat * Math.Cos(dLon);
        double z = Math.Sin(lat0) * Math.Sin(lat) + Math.Cos(lat0) * cosLat * Math.Cos(dLon);
        return (x, y, z);
    }

    /// <summary>The point under (x, y) on a unit globe seen from above <paramref name="center"/> (y up), or null
    /// off the globe.</summary>
    public static GeoPoint? InverseOrthographic(double x, double y, GeoPoint center)
    {
        double rho = Math.Sqrt(x * x + y * y);
        if (rho > 1) return null;
        if (rho < 1e-12) return center;
        double c = Math.Asin(rho);
        double lat0 = Rad(center.Lat);
        double lat = Math.Asin(Math.Clamp(Math.Cos(c) * Math.Sin(lat0) + y * Math.Sin(c) * Math.Cos(lat0) / rho, -1, 1));
        double lon = Rad(center.Lon) + Math.Atan2(x * Math.Sin(c), rho * Math.Cos(c) * Math.Cos(lat0) - y * Math.Sin(c) * Math.Sin(lat0));
        return new GeoPoint(WrapLon(Deg(lon)), Deg(lat));
    }

    // ----- Web Mercator (the map) -----

    /// <summary>Longitude/latitude to 0…1 across and 0…1 down the square Web Mercator world.</summary>
    public static (double X, double Y) Mercator(GeoPoint p)
    {
        double lat = Math.Clamp(p.Lat, -MaxMercatorLat, MaxMercatorLat);
        double x = (p.Lon + 180) / 360;
        double y = (1 - Math.Log(Math.Tan(Math.PI / 4 + Rad(lat) / 2)) / Math.PI) / 2;
        return (x, y);
    }

    public static GeoPoint InverseMercator(double x, double y)
    {
        double lon = x * 360 - 180;
        double lat = Deg(Math.Atan(Math.Sinh(Math.PI * (1 - 2 * y))));
        return new GeoPoint(WrapLon(lon), lat);
    }

    // ----- Formatting (American: miles first) -----

    public static string FormatCoordinates(GeoPoint p, int decimals = 4)
    {
        string f = "F" + decimals;
        string lat = Math.Abs(p.Lat).ToString(f) + "° " + (p.Lat >= 0 ? "N" : "S");
        string lon = Math.Abs(p.Lon).ToString(f) + "° " + (p.Lon >= 0 ? "E" : "W");
        return lat + ", " + lon;
    }

    /// <summary>Show distances, areas and heights in kilometers and meters (Settings › Units) instead of miles and feet.</summary>
    public static bool Metric { get; set; }

    /// <summary>A height or climb: "1,234 ft" or "376 m".</summary>
    public static string FormatHeight(double meters) => Metric ? $"{meters:N0} m" : $"{meters * 3.28084:N0} ft";

    public static string FormatDistance(double meters)
    {
        if (Metric) return meters < 1000 ? $"{meters:N0} m" : meters < 10_000 ? $"{meters / 1000:N1} km" : $"{meters / 1000:N0} km";
        double miles = meters / MetersPerMile;
        if (miles < 0.1) return $"{meters * 3.28084:N0} ft";
        return miles < 10 ? $"{miles:N1} mi" : $"{miles:N0} mi";
    }

    /// <summary>Length of a path along the ground, in meters.</summary>
    public static double PathLength(IReadOnlyList<GeoPoint> pts)
    {
        double d = 0;
        for (int i = 1; i < pts.Count; i++) d += Distance(pts[i - 1], pts[i]);
        return d;
    }

    /// <summary>Area of a closed shape on the sphere in square meters (spherical excess; works for any size and
    /// across the date line).</summary>
    public static double Area(IReadOnlyList<GeoPoint> pts)
    {
        if (pts.Count < 3) return 0;
        double total = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            var a = pts[i]; var b = pts[(i + 1) % pts.Count];
            double dLon = Rad(WrapLon(b.Lon - a.Lon));
            total += dLon * (2 + Math.Sin(Rad(a.Lat)) + Math.Sin(Rad(b.Lat)));
        }
        double area = Math.Abs(total * EarthRadiusMeters * EarthRadiusMeters / 2);
        return Math.Min(area, 4 * Math.PI * EarthRadiusMeters * EarthRadiusMeters - area);
    }

    /// <summary>"12.4 acres", "3.1 sq mi" or "1,200 sq ft" (with km² / hectares for the metric-minded).</summary>
    public static string FormatArea(double sqMeters)
    {
        if (Metric) return sqMeters >= 1e6 ? $"{sqMeters / 1e6:N1} km²" : sqMeters >= 1e4 ? $"{sqMeters / 1e4:N1} ha" : $"{sqMeters:N0} m²";
        double sqMi = sqMeters / (MetersPerMile * MetersPerMile);
        if (sqMi >= 0.5) return $"{sqMi:N1} sq mi ({sqMeters / 1e6:N1} km²)";
        double acres = sqMeters / 4046.8564224;
        if (acres >= 0.5) return $"{acres:N1} acres ({sqMeters / 1e4:N1} ha)";
        return $"{sqMeters * 10.7639:N0} sq ft ({sqMeters:N0} m²)";
    }

    /// <summary>"1 hr 25 min", "12 min", "3 d 4 hr".</summary>
    public static string FormatDuration(double seconds)
    {
        int min = (int)Math.Round(seconds / 60);
        if (min < 1) return "1 min";
        if (min < 60) return $"{min} min";
        int h = min / 60, m = min % 60;
        if (h >= 24) return $"{h / 24} d {h % 24} hr";
        return m == 0 ? $"{h} hr" : $"{h} hr {m} min";
    }

    /// <summary>Eye altitude for the Earth page's status bar.</summary>
    public static string FormatAltitude(double meters)
    {
        if (Metric) return meters >= 10_000 ? $"{meters / 1000:N0} km" : $"{meters:N0} m";
        double miles = meters / MetersPerMile;
        return miles >= 10 ? $"{miles:N0} mi" : $"{meters * 3.28084:N0} ft";
    }

    /// <summary>A round number of units close to (but not over) <paramref name="max"/>: 1, 2, 5, 10, 20, 50…</summary>
    public static double NiceNumber(double max)
    {
        if (max <= 0) return 0;
        double p = Math.Pow(10, Math.Floor(Math.Log10(max)));
        foreach (var m in new[] { 5.0, 2.0, 1.0 })
            if (m * p <= max) return m * p;
        return p;
    }
}

/// <summary>Where the Earth and Maps pages are looking. Shared so switching between them keeps your place.
/// <see cref="Radius"/> is the size of the whole Earth in screen pixels (the globe's radius, or the Mercator world's
/// width ÷ 2π), so both pages show the ground at the same scale.</summary>
public sealed class Camera
{
    public const double MinRadius = 90, MaxRadius = 21_000_000;

    public GeoPoint Center { get; set; } = new(-40, 28);
    public double Radius { get; set; } = 300;

    /// <summary>Ground meters per screen pixel at the center.</summary>
    public double MetersPerPixel => Geo.EarthRadiusMeters / Radius * Math.Cos(Geo.Rad(Math.Clamp(Center.Lat, -85, 85)));

    /// <summary>Rough eye altitude for a 60° field of view looking straight down on a view <paramref name="viewHeight"/> pixels tall.</summary>
    public double AltitudeMeters(double viewHeight) => Math.Max(50, viewHeight / 2 * (Geo.EarthRadiusMeters / Radius) / Math.Tan(Math.PI / 6));

    public void Set(GeoPoint center, double radius)
    {
        Center = new GeoPoint(Geo.WrapLon(center.Lon), Math.Clamp(center.Lat, -89.9, 89.9));
        Radius = Math.Clamp(radius, MinRadius, MaxRadius);
    }
}

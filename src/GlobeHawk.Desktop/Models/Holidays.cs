using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GlobeHawk.Models;

/// <summary>Which of the three lists a holiday is in, the same split as the holiday map: official days off, official
/// religious days off, and observances that people celebrate but aren't days off.</summary>
public enum HolidayKind { Public, Religious, Observance }

/// <summary>One faith's name, symbol and colors (light and dark mode).</summary>
public sealed class Faith
{
    public required string Key { get; init; }
    public required string Label { get; init; }
    public required string Symbol { get; init; }
    public required FaithColors Light { get; init; }
    public required FaithColors Dark { get; init; }
    public FaithColors Colors(bool dark) => dark ? Dark : Light;
}

public sealed class FaithColors
{
    /// <summary>Icon circle and badge outline.</summary>
    [JsonPropertyName("solid")] public string Solid { get; set; } = "#475569";
    /// <summary>Badge and religion-note background.</summary>
    [JsonPropertyName("soft")] public string Soft { get; set; } = "#e2e8f0";
    /// <summary>Badge and religion-note text.</summary>
    [JsonPropertyName("ink")] public string Ink { get; set; } = "#1e293b";
    /// <summary>The symbol inside the icon circle.</summary>
    [JsonPropertyName("badge-ink")] public string BadgeInk { get; set; } = "#ffffff";
}

/// <summary>What a holiday is: its kind of observance, what it celebrates, its traditions and its history.</summary>
public sealed class Explainer
{
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("about")] public string About { get; set; } = "";
    [JsonPropertyName("traditions")] public string Traditions { get; set; } = "";
    [JsonPropertyName("history")] public string History { get; set; } = "";
}

public sealed class Holiday
{
    public required DateOnly Date { get; init; }
    public required string Name { get; init; }
    /// <summary>The name in the local language, when it's different.</summary>
    public string? LocalName { get; init; }
    public required HolidayKind Kind { get; init; }
    public Faith? Faith { get; init; }
    public required Explainer Explainer { get; init; }
    public required HolidayCountry Country { get; init; }

    /// <summary>"Saturday, December 5, 2026"</summary>
    public string LongDate => Date.ToString("dddd, MMMM d, yyyy", HolidayData.English);
    public bool IsObservance => Kind == HolidayKind.Observance;
    public override string ToString() => $"{Date:yyyy-MM-dd} {Name}";
}

/// <summary>A country or territory with its facts, time zones, borders and 2026 holidays.</summary>
public sealed class HolidayCountry
{
    public required string Key { get; init; }
    public required string Code { get; init; }
    public required string Name { get; init; }
    public string? Capital { get; init; }
    public double? Population { get; init; }
    public required string Continent { get; init; }
    public string? Region { get; init; }
    public IReadOnlyList<string> Languages { get; init; } = [];
    public string? Currency { get; init; }
    /// <summary>"UN member state", "Partially recognized state"…</summary>
    public required string Status { get; init; }
    /// <summary>"recognized" or "unrecognized" (unrecognized states and territories).</summary>
    public required string Group { get; init; }
    /// <summary>IANA time zones; the first is the capital's.</summary>
    public IReadOnlyList<string> Zones { get; init; } = [];
    /// <summary>Border rings as lon, lat, lon, lat… (outer rings and holes, drawn even-odd).</summary>
    public IReadOnlyList<double[]> Shapes { get; init; } = [];

    public IReadOnlyList<Holiday> Public { get; internal set; } = [];
    public IReadOnlyList<Holiday> Religious { get; internal set; } = [];
    public IReadOnlyList<Holiday> Observances { get; internal set; } = [];

    /// <summary>Official days off (public and religious), by date.</summary>
    public IEnumerable<Holiday> Official => Public.Concat(Religious).OrderBy(h => h.Date);
    public IEnumerable<Holiday> All => Public.Concat(Religious).Concat(Observances);
    public int HolidayCount => Public.Count + Religious.Count + Observances.Count;
    public bool IsRecognized => Group == "recognized";

    /// <summary>pack URI of the flag image, or null if there isn't one (the code is shown instead).</summary>
    public string? FlagUri { get; internal set; }

    // Bounding box for quick hit tests.
    internal double MinLon = double.MaxValue, MinLat = double.MaxValue, MaxLon = double.MinValue, MaxLat = double.MinValue;

    /// <summary>A point to fly to: the middle of the largest border ring.</summary>
    public GeoPoint Center { get; internal set; }
    /// <summary>A camera radius that shows the whole place.</summary>
    public double ViewRadius { get; internal set; } = 900;

    /// <summary>True if the point is inside this place's borders (even-odd across every ring).</summary>
    public bool Contains(GeoPoint p)
    {
        if (p.Lon < MinLon || p.Lon > MaxLon || p.Lat < MinLat || p.Lat > MaxLat) return false;
        bool inside = false;
        foreach (var ring in Shapes)
        {
            int n = ring.Length / 2;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                double xi = ring[i * 2], yi = ring[i * 2 + 1], xj = ring[j * 2], yj = ring[j * 2 + 1];
                if ((yi > p.Lat) != (yj > p.Lat) && p.Lon < (xj - xi) * (p.Lat - yi) / (yj - yi) + xi) inside = !inside;
            }
        }
        return inside;
    }

    /// <summary>The next official holiday on or after <paramref name="today"/> (2026 only, like the holiday map).</summary>
    public Holiday? NextOfficial(DateOnly today) =>
        today.Year != HolidayData.Year ? null : Official.FirstOrDefault(h => h.Date >= today);

    public override string ToString() => Name;
}

/// <summary>
/// The World holidays data: 242 countries and territories with their facts, borders, time zones and every 2026
/// public holiday, religious holiday and observance, with explainers. Generated from the World Holidays Map page by
/// tools/holidays/build_holidays.js and loaded once from an embedded resource.
/// </summary>
public static class HolidayData
{
    public static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    public const int Year = 2026;
    public static readonly string[] Continents = ["Africa", "Asia", "Europe", "North America", "South America", "Oceania", "Antarctica"];

    private static Loaded? _data;
    private static Loaded Data => _data ??= Load();

    public static IReadOnlyList<HolidayCountry> Countries => Data.Countries;
    public static IReadOnlyDictionary<string, Faith> Faiths => Data.Faiths;
    public static string Fetched => Data.Fetched;
    /// <summary>Where the data comes from and what it covers.</summary>
    public static string Notes => Data.Notes;

    public static HolidayCountry? Find(string key) => Data.ByKey.TryGetValue(key, out var c) ? c : null;

    /// <summary>The place whose borders contain the point (smallest first, so enclaves win), or null.</summary>
    public static HolidayCountry? At(GeoPoint p)
    {
        HolidayCountry? best = null;
        double bestArea = double.MaxValue;
        foreach (var c in Countries)
        {
            if (!c.Contains(p)) continue;
            double area = (c.MaxLon - c.MinLon) * (c.MaxLat - c.MinLat);
            if (area < bestArea) { best = c; bestArea = area; }
        }
        return best;
    }

    /// <summary>"14.6 million", "331 million", "33k", "—"</summary>
    public static string FormatPopulation(double? n)
    {
        if (n is not double v) return "—";
        if (v >= 1e6) return (v / 1e6).ToString(v >= 1e7 ? "0" : "0.#", English) + " million";
        if (v >= 1e3) return Math.Round(v / 1e3).ToString("0", English) + "k";
        return v.ToString("0", English);
    }

    // ----- Loading -----

    private sealed record Loaded(IReadOnlyList<HolidayCountry> Countries, Dictionary<string, HolidayCountry> ByKey, Dictionary<string, Faith> Faiths, string Fetched, string Notes);

    private sealed class RootDto
    {
        [JsonPropertyName("fetched")] public string Fetched { get; set; } = "";
        [JsonPropertyName("notes")] public string Notes { get; set; } = "";
        [JsonPropertyName("faiths")] public Dictionary<string, FaithDto> Faiths { get; set; } = new();
        [JsonPropertyName("explainers")] public List<Explainer> Explainers { get; set; } = [];
        [JsonPropertyName("countries")] public List<CountryDto> Countries { get; set; } = [];
    }

    private sealed class FaithDto
    {
        [JsonPropertyName("label")] public string Label { get; set; } = "";
        [JsonPropertyName("symbol")] public string Symbol { get; set; } = "";
        [JsonPropertyName("light")] public FaithColors Light { get; set; } = new();
        [JsonPropertyName("dark")] public FaithColors Dark { get; set; } = new();
    }

    private sealed class HolidayDto
    {
        [JsonPropertyName("d")] public string D { get; set; } = "";
        [JsonPropertyName("n")] public string N { get; set; } = "";
        [JsonPropertyName("l")] public string? L { get; set; }
        [JsonPropertyName("f")] public string? F { get; set; }
        [JsonPropertyName("x")] public int X { get; set; }
    }

    private sealed class CountryDto
    {
        [JsonPropertyName("key")] public string Key { get; set; } = "";
        [JsonPropertyName("code")] public string Code { get; set; } = "";
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("capital")] public string? Capital { get; set; }
        [JsonPropertyName("pop")] public double? Pop { get; set; }
        [JsonPropertyName("continent")] public string Continent { get; set; } = "";
        [JsonPropertyName("region")] public string? Region { get; set; }
        [JsonPropertyName("langs")] public List<string> Langs { get; set; } = [];
        [JsonPropertyName("currency")] public string? Currency { get; set; }
        [JsonPropertyName("status")] public string Status { get; set; } = "";
        [JsonPropertyName("group")] public string Group { get; set; } = "";
        [JsonPropertyName("zones")] public List<string> Zones { get; set; } = [];
        [JsonPropertyName("shapes")] public List<double[]> Shapes { get; set; } = [];
        [JsonPropertyName("public")] public List<HolidayDto> Public { get; set; } = [];
        [JsonPropertyName("religious")] public List<HolidayDto> Religious { get; set; } = [];
        [JsonPropertyName("observances")] public List<HolidayDto> Observances { get; set; } = [];
    }

    private static readonly HashSet<string> FlagFiles = LoadFlagList();

    private static HashSet<string> LoadFlagList()
    {
        // The flag PNGs are WPF resources; list them from the resource dictionary of the assembly.
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var asm = typeof(HolidayData).Assembly;
            using var stream = asm.GetManifestResourceStream(asm.GetName().Name + ".g.resources");
            if (stream == null) return set;
            using var reader = new System.Resources.ResourceReader(stream);
            foreach (System.Collections.DictionaryEntry e in reader)
                if (e.Key is string k && k.StartsWith("assets/holidays/flags/", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    set.Add(Path.GetFileNameWithoutExtension(k));
        }
        catch { /* no flags: codes are shown instead */ }
        return set;
    }

    private static Loaded Load()
    {
        var asm = typeof(HolidayData).Assembly;
        using var raw = asm.GetManifestResourceStream("GlobeHawk.Holidays.json.gz") ?? throw new InvalidOperationException("Holiday data is missing from the app");
        using var gz = new GZipStream(raw, CompressionMode.Decompress);
        var root = JsonSerializer.Deserialize<RootDto>(gz) ?? throw new InvalidOperationException("Holiday data couldn't be read");

        var faiths = root.Faiths.ToDictionary(kv => kv.Key, kv => new Faith { Key = kv.Key, Label = kv.Value.Label, Symbol = kv.Value.Symbol, Light = kv.Value.Light, Dark = kv.Value.Dark });
        var countries = new List<HolidayCountry>(root.Countries.Count);
        foreach (var dto in root.Countries)
        {
            var c = new HolidayCountry
            {
                Key = dto.Key, Code = dto.Code, Name = dto.Name, Capital = dto.Capital is "—" ? null : dto.Capital, Population = dto.Pop,
                Continent = dto.Continent, Region = dto.Region, Languages = dto.Langs, Currency = dto.Currency, Status = dto.Status,
                Group = dto.Group, Zones = dto.Zones, Shapes = dto.Shapes,
            };
            List<Holiday> Make(List<HolidayDto> list, HolidayKind kind) => list.Select(h => new Holiday
            {
                Date = DateOnly.ParseExact(h.D, "yyyy-MM-dd", CultureInfo.InvariantCulture),
                Name = h.N, LocalName = h.L, Kind = kind,
                Faith = h.F != null && faiths.TryGetValue(h.F, out var f) ? f : null,
                Explainer = h.X >= 0 && h.X < root.Explainers.Count ? root.Explainers[h.X] : new Explainer(),
                Country = c,
            }).ToList();
            c.Public = Make(dto.Public, HolidayKind.Public);
            c.Religious = Make(dto.Religious, HolidayKind.Religious);
            c.Observances = Make(dto.Observances, HolidayKind.Observance);
            string code = dto.Code.ToLowerInvariant();
            if (FlagFiles.Contains(code)) c.FlagUri = $"pack://application:,,,/Assets/Holidays/Flags/{code}.png";
            Measure(c);
            countries.Add(c);
        }
        return new Loaded(countries, countries.ToDictionary(c => c.Key), faiths, root.Fetched, root.Notes);
    }

    /// <summary>Bounding box, a center to fly to and a zoom that shows the whole place.</summary>
    private static void Measure(HolidayCountry c)
    {
        double[]? biggest = null;
        double biggestArea = -1;
        foreach (var ring in c.Shapes)
        {
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            for (int i = 0; i + 1 < ring.Length; i += 2)
            {
                minX = Math.Min(minX, ring[i]); maxX = Math.Max(maxX, ring[i]);
                minY = Math.Min(minY, ring[i + 1]); maxY = Math.Max(maxY, ring[i + 1]);
            }
            c.MinLon = Math.Min(c.MinLon, minX); c.MaxLon = Math.Max(c.MaxLon, maxX);
            c.MinLat = Math.Min(c.MinLat, minY); c.MaxLat = Math.Max(c.MaxLat, maxY);
            double area = (maxX - minX) * (maxY - minY);
            if (area > biggestArea) { biggestArea = area; biggest = ring; }
        }
        if (biggest == null) { c.Center = new GeoPoint(0, 0); return; }
        double bx0 = double.MaxValue, by0 = double.MaxValue, bx1 = double.MinValue, by1 = double.MinValue;
        for (int i = 0; i + 1 < biggest.Length; i += 2)
        {
            bx0 = Math.Min(bx0, biggest[i]); bx1 = Math.Max(bx1, biggest[i]);
            by0 = Math.Min(by0, biggest[i + 1]); by1 = Math.Max(by1, biggest[i + 1]);
        }
        c.Center = new GeoPoint((bx0 + bx1) / 2, Math.Clamp((by0 + by1) / 2, -80, 80));
        // Fit the largest ring (or the whole place if it's compact) into roughly 700 pixels.
        double spanLon = c.MaxLon - c.MinLon < 180 ? c.MaxLon - c.MinLon : bx1 - bx0;
        double spanLat = c.MaxLon - c.MinLon < 180 ? c.MaxLat - c.MinLat : by1 - by0;
        double spanRad = Geo.Rad(Math.Max(0.5, Math.Max(spanLon * Math.Cos(Geo.Rad(c.Center.Lat)), spanLat)));
        c.ViewRadius = Math.Clamp(700 / spanRad, 260, 60_000);
    }
}

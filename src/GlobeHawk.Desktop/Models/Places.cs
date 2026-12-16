namespace GlobeHawk.Models;

public enum PlaceKind { Landmark, Park, City, Museum, Nature, Wonder, Business, Address, Home, Work, Labeled }

/// <summary>A place you can fly to, save and (later) get directions to.</summary>
public sealed class Place
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    /// <summary>"Paris, France"-style line under the name.</summary>
    public required string Area { get; init; }
    public required double Lat { get; init; }
    public required double Lon { get; init; }
    public PlaceKind Kind { get; init; } = PlaceKind.Landmark;
    public string Description { get; init; } = "";
    /// <summary>How close to fly in: the camera radius (see <see cref="Camera.Radius"/>).</summary>
    public double ViewRadius { get; init; } = 60_000;
    /// <summary>A few facts shown on the place card, "Label|Value".</summary>
    public string[] Facts { get; init; } = [];
    /// <summary>The place on openstreetmap.org, for places found by search or "What's here?".</summary>
    public string? OsmUrl { get; init; }
    /// <summary>The area a place covers (west, south, east, north), when known: a city's or country's limits.</summary>
    public double[]? Bounds { get; init; }

    public GeoPoint Point => new(Lon, Lat);

    public string KindText => Kind switch
    {
        PlaceKind.Park => "National park",
        PlaceKind.City => "City",
        PlaceKind.Museum => "Museum",
        PlaceKind.Nature => "Natural wonder",
        PlaceKind.Wonder => "World wonder",
        PlaceKind.Business => "Business",
        PlaceKind.Address => "Address",
        PlaceKind.Home => "Your home",
        PlaceKind.Work => "Your work",
        PlaceKind.Labeled => "Your labeled place",
        _ => "Landmark",
    };

    public string Glyph => Kind switch
    {
        PlaceKind.Park => Ic.Tree,
        PlaceKind.City => Ic.Buildings,
        PlaceKind.Museum => Ic.Building,
        PlaceKind.Nature => Ic.Mountain,
        PlaceKind.Wonder => Ic.Sparkle,
        PlaceKind.Business => Ic.Shop,
        PlaceKind.Address => Ic.Location,
        PlaceKind.Home => Ic.Home,
        PlaceKind.Work => Ic.Briefcase,
        PlaceKind.Labeled => Ic.Heart,
        _ => Ic.Flag,
    };

    public string Color => Kind switch
    {
        PlaceKind.Park => "#1E8E5A",
        PlaceKind.City => "#5B6CF0",
        PlaceKind.Museum => "#8B5CF6",
        PlaceKind.Nature => "#0E8FA8",
        PlaceKind.Wonder => "#D9822B",
        PlaceKind.Business => "#C2410C",
        PlaceKind.Address => "#E0464E",
        PlaceKind.Home => "#1A73E8",
        PlaceKind.Work => "#7B4F2C",
        PlaceKind.Labeled => "#D6336C",
        _ => "#E0464E",
    };

    public override string ToString() => Name;
}

/// <summary>One search result: a sample place or a city.</summary>
public sealed record SearchHit(string Name, string Detail, GeoPoint Point, double Radius, Place? Place);

/// <summary>A saved list (Favorites, Want to go, a trip…). Yours are kept on this PC (see Library).</summary>
public sealed class SavedList
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public required string Name { get; set; }
    public required string Glyph { get; set; }
    public required string Color { get; set; }
    public string Note { get; set; } = "";
    public bool IsTrip { get; set; }
    /// <summary>For a trip saved from Directions: how you're traveling (Drive, Walk, Bike, Fly).</summary>
    public string Mode { get; set; } = "";
    public List<Place> Places { get; set; } = [];
}

/// <summary>A guided flight from place to place on the Earth page.</summary>
public sealed class Tour
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public required string Title { get; set; }
    public required string Summary { get; set; }
    public required string Glyph { get; init; }
    public required string Color { get; init; }
    public required List<Place> Stops { get; init; }
}

/// <summary>Sample places, lists and tours for the preview. Every place is real; the lists are examples.</summary>
public static class SamplePlaces
{
    private static Place P(string id, string name, string area, double lat, double lon, PlaceKind kind, string description, double radius = 60_000, params string[] facts) =>
        new() { Id = id, Name = name, Area = area, Lat = lat, Lon = lon, Kind = kind, Description = description, ViewRadius = radius, Facts = facts };

    public static readonly Place GrandCanyon = P("grand-canyon", "Grand Canyon National Park", "Arizona, United States", 36.0570, -112.1401, PlaceKind.Park,
        "A mile-deep canyon carved by the Colorado River over millions of years. The South Rim is open all year; the North Rim from mid-May to mid-October.",
        40_000, "Established|1919", "Area|1,902 sq mi", "Deepest point|About 6,000 ft");
    public static readonly Place GoldenGate = P("golden-gate", "Golden Gate Bridge", "San Francisco, California", 37.8199, -122.4783, PlaceKind.Landmark,
        "The suspension bridge across the Golden Gate strait, painted in its famous International Orange. You can walk or bike across.",
        120_000, "Opened|1937", "Length|1.7 mi", "Towers|746 ft tall");
    public static readonly Place Yosemite = P("yosemite", "Yosemite Valley", "California, United States", 37.7456, -119.5936, PlaceKind.Park,
        "Granite cliffs, giant sequoias and waterfalls: El Capitan, Half Dome and Yosemite Falls all surround this valley in the Sierra Nevada.",
        60_000, "Established|1890", "Area|1,169 sq mi");
    public static readonly Place Zion = P("zion", "Zion National Park", "Utah, United States", 37.2982, -113.0263, PlaceKind.Park,
        "Red and cream sandstone cliffs along the Virgin River, with hikes like Angels Landing and The Narrows.",
        60_000, "Established|1919", "Area|229 sq mi");
    public static readonly Place Yellowstone = P("yellowstone", "Yellowstone National Park", "Wyoming, United States", 44.4605, -110.8281, PlaceKind.Park,
        "The first national park, sitting on a supervolcano: Old Faithful, Grand Prismatic Spring, bison and over 10,000 hydrothermal features.",
        30_000, "Established|1872", "Area|3,472 sq mi");
    public static readonly Place Niagara = P("niagara", "Niagara Falls", "New York, United States and Ontario, Canada", 43.0962, -79.0377, PlaceKind.Nature,
        "Three waterfalls on the border between the United States and Canada: Horseshoe Falls, American Falls and Bridal Veil Falls.",
        90_000, "Height|Up to 167 ft", "Flow|Up to 6 million cu ft a minute");
    public static readonly Place Liberty = P("liberty", "Statue of Liberty", "New York Harbor, New York", 40.6892, -74.0445, PlaceKind.Landmark,
        "A gift from France, dedicated in 1886. Ferries leave from Battery Park in Manhattan and Liberty State Park in New Jersey.",
        150_000, "Dedicated|1886", "Height|305 ft with the pedestal");
    public static readonly Place TimesSquare = P("times-square", "Times Square", "New York City, New York", 40.7580, -73.9855, PlaceKind.City,
        "The lit-up crossroads of Broadway and Seventh Avenue in Midtown Manhattan, home of the New Year's Eve ball drop.",
        150_000);
    public static readonly Place Washington = P("washington-monument", "Washington Monument", "Washington, D.C.", 38.8895, -77.0353, PlaceKind.Landmark,
        "The marble obelisk in the middle of the National Mall, between the Lincoln Memorial and the U.S. Capitol.",
        150_000, "Completed|1884", "Height|555 ft");
    public static readonly Place MoraineLake = P("moraine-lake", "Moraine Lake", "Banff National Park, Alberta, Canada", 51.3217, -116.1860, PlaceKind.Nature,
        "A glacier-fed lake in the Valley of the Ten Peaks, famous for its bright blue water in summer.",
        60_000, "Elevation|6,183 ft", "Open|June to October");
    public static readonly Place Reykjavik = P("reykjavik", "Reykjavík", "Iceland", 64.1466, -21.9426, PlaceKind.City,
        "Iceland's colorful capital and the starting point for the Golden Circle, hot springs and northern lights tours.",
        40_000);
    public static readonly Place Eiffel = P("eiffel", "Eiffel Tower", "Paris, France", 48.8584, 2.2945, PlaceKind.Landmark,
        "Gustave Eiffel's wrought-iron tower, built for the 1889 World's Fair. Three levels are open to visitors.",
        150_000, "Completed|1889", "Height|1,083 ft");
    public static readonly Place Colosseum = P("colosseum", "Colosseum", "Rome, Italy", 41.8902, 12.4922, PlaceKind.Wonder,
        "The largest amphitheater ever built, finished in 80 AD. It could hold tens of thousands of spectators.",
        150_000, "Completed|80 AD");
    public static readonly Place Santorini = P("santorini", "Oia, Santorini", "Greece", 36.4618, 25.3753, PlaceKind.City,
        "White houses and blue domes on the cliffs of a volcanic caldera, best known for its sunsets.",
        60_000);
    public static readonly Place Giza = P("giza", "Pyramids of Giza", "Giza, Egypt", 29.9792, 31.1342, PlaceKind.Wonder,
        "The Great Pyramid of Khufu, the pyramids of Khafre and Menkaure and the Great Sphinx, on the edge of Cairo.",
        120_000, "Built|About 2560 BC", "Great Pyramid|455 ft today");
    public static readonly Place Petra = P("petra", "Petra", "Ma'an, Jordan", 30.3285, 35.4444, PlaceKind.Wonder,
        "A city carved into rose-red sandstone by the Nabataeans. The walk through the Siq canyon ends at the Treasury.",
        90_000);
    public static readonly Place TajMahal = P("taj-mahal", "Taj Mahal", "Agra, India", 27.1751, 78.0421, PlaceKind.Wonder,
        "A white marble mausoleum on the Yamuna River, built by the Mughal emperor Shah Jahan.",
        120_000, "Completed|1653");
    public static readonly Place Everest = P("everest", "Mount Everest", "Nepal and China", 27.9881, 86.9250, PlaceKind.Nature,
        "Earth's highest mountain above sea level, on the border between Nepal and Tibet.",
        30_000, "Height|29,032 ft");
    public static readonly Place GreatWall = P("great-wall", "Great Wall at Mutianyu", "Beijing, China", 40.4319, 116.5704, PlaceKind.Wonder,
        "One of the best-restored sections of the Great Wall, with watchtowers along a forested ridge north of Beijing.",
        60_000);
    public static readonly Place Fuji = P("fuji", "Mount Fuji", "Shizuoka and Yamanashi, Japan", 35.3606, 138.7274, PlaceKind.Nature,
        "Japan's tallest peak, an active volcano. The climbing season runs from July to early September.",
        40_000, "Height|12,388 ft");
    public static readonly Place FushimiInari = P("fushimi-inari", "Fushimi Inari Taisha", "Kyoto, Japan", 34.9671, 135.7727, PlaceKind.Landmark,
        "A Shinto shrine famous for thousands of vermilion torii gates winding up Mount Inari.",
        90_000);
    public static readonly Place SydneyOpera = P("sydney-opera", "Sydney Opera House", "Sydney, Australia", -33.8568, 151.2153, PlaceKind.Landmark,
        "The sail-shaped performing arts center on Bennelong Point in Sydney Harbour.",
        150_000, "Opened|1973");
    public static readonly Place Reef = P("great-barrier-reef", "Great Barrier Reef", "Queensland, Australia", -18.2871, 147.6992, PlaceKind.Nature,
        "The world's largest coral reef system, stretching about 1,400 miles along Queensland's coast.",
        8_000, "Length|About 1,400 mi");
    public static readonly Place MachuPicchu = P("machu-picchu", "Machu Picchu", "Cusco Region, Peru", -13.1631, -72.5450, PlaceKind.Wonder,
        "A 15th-century Inca citadel on a ridge above the Urubamba River valley.",
        60_000, "Elevation|7,970 ft");
    public static readonly Place ChristRedeemer = P("christ-redeemer", "Christ the Redeemer", "Rio de Janeiro, Brazil", -22.9519, -43.2105, PlaceKind.Wonder,
        "The Art Deco statue on top of Corcovado mountain, looking out over Rio de Janeiro.",
        120_000, "Completed|1931", "Height|98 ft");
    public static readonly Place ChichenItza = P("chichen-itza", "Chichén Itzá", "Yucatán, Mexico", 20.6843, -88.5678, PlaceKind.Wonder,
        "A Maya city whose pyramid, El Castillo, lines up with the sun at the spring and fall equinoxes.",
        90_000);
    public static readonly Place VictoriaFalls = P("victoria-falls", "Victoria Falls", "Zambia and Zimbabwe", -17.9243, 25.8572, PlaceKind.Nature,
        "Where the Zambezi River drops into a narrow gorge, one of the largest curtains of falling water in the world.",
        60_000, "Width|About 5,600 ft", "Height|354 ft");

    public static readonly IReadOnlyList<Place> All =
    [
        GrandCanyon, GoldenGate, Yosemite, Zion, Yellowstone, Niagara, Liberty, TimesSquare, Washington, MoraineLake,
        Reykjavik, Eiffel, Colosseum, Santorini, Giza, Petra, TajMahal, Everest, GreatWall, Fuji, FushimiInari,
        SydneyOpera, Reef, MachuPicchu, ChristRedeemer, ChichenItza, VictoriaFalls,
    ];

    public static readonly SavedList Favorites = new()
    {
        Name = "Favorites", Glyph = Ic.Star, Color = "#E8A317", Note = "Places you've starred",
        Places = [GrandCanyon, GoldenGate, FushimiInari, SydneyOpera, Niagara],
    };

    public static readonly SavedList WantToGo = new()
    {
        Name = "Want to go", Glyph = Ic.Flag, Color = "#1E8E5A", Note = "Someday trips",
        Places = [MachuPicchu, Santorini, MoraineLake, Reykjavik, Petra, VictoriaFalls],
    };

    public static readonly SavedList RoadTrip = new()
    {
        Name = "Road trip: the West", Glyph = Ic.Car, Color = "#2F7DE1", Note = "5 stops · planned for summer", IsTrip = true,
        Places = [GoldenGate, Yosemite, Zion, GrandCanyon, Yellowstone],
    };

    public static readonly SavedList Wonders = new()
    {
        Name = "Wonders of the world", Glyph = Ic.Sparkle, Color = "#8B5CF6", Note = "The New Seven Wonders, plus Giza",
        Places = [GreatWall, Petra, ChristRedeemer, MachuPicchu, ChichenItza, Colosseum, TajMahal, Giza],
    };

    public static readonly IReadOnlyList<SavedList> Lists = [Favorites, WantToGo, RoadTrip, Wonders];

    public static readonly IReadOnlyList<Tour> Tours =
    [
        new()
        {
            Title = "Around the world in 10 stops", Glyph = Ic.Airplane, Color = "#2F7DE1",
            Summary = "From Times Square east across the Atlantic, Europe and Asia to Sydney Harbour.",
            Stops = [TimesSquare, Reykjavik, Eiffel, Colosseum, Giza, TajMahal, Everest, GreatWall, Fuji, SydneyOpera],
        },
        new()
        {
            Title = "Wonders of the world", Glyph = Ic.Sparkle, Color = "#8B5CF6",
            Summary = "The New Seven Wonders, plus the last standing wonder of the ancient world.",
            Stops = [ChichenItza, ChristRedeemer, MachuPicchu, Colosseum, Petra, Giza, TajMahal, GreatWall],
        },
        new()
        {
            Title = "Parks of the American West", Glyph = Ic.Tree, Color = "#1E8E5A",
            Summary = "Granite, red rock and geysers: five national parks from California to Wyoming and Alberta.",
            Stops = [Yosemite, Zion, GrandCanyon, Yellowstone, MoraineLake],
        },
    ];

    /// <summary>Search across sample places and cities by name or area (case-insensitive, any word).</summary>
    public static IEnumerable<SearchHit> Search(string text)
    {
        text = text.Trim();
        if (text.Length == 0) yield break;
        foreach (var p in All)
            if (p.Name.Contains(text, StringComparison.OrdinalIgnoreCase) || p.Area.Contains(text, StringComparison.OrdinalIgnoreCase))
                yield return new SearchHit(p.Name, p.Area, p.Point, p.ViewRadius, p);
        foreach (var c in WorldData.Cities)
            if (c.Name.Contains(text, StringComparison.OrdinalIgnoreCase) || c.Country.Contains(text, StringComparison.OrdinalIgnoreCase))
                yield return new SearchHit(c.Name, c.Country, c.Point, 25_000, null);
    }
}

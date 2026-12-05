namespace GlobeHawk.Models;

/// <summary>
/// Every section of GlobeHawk. Home, Earth, Maps and Saved have their own preview pages; everything else uses the
/// generic ComingSoonView built from this data. Add a module here and it appears in the sidebar automatically.
/// </summary>
public static class ModuleCatalog
{
    public static readonly ModuleInfo Home = new()
    {
        Key = "home", Title = "Home", Glyph = Ic.Home, IsComingSoon = false,
        Tagline = "Jump into Earth or Maps, your saved places, tours and what's in this preview.",
    };

    public static readonly ModuleInfo Earth = new()
    {
        Key = "earth", Title = "Earth", Glyph = Ic.Globe, IsComingSoon = false,
        Tagline = "A 3D globe you can spin, zoom and fly around, with tours and place cards.",
    };

    public static readonly ModuleInfo Maps = new()
    {
        Key = "maps", Title = "Maps", Glyph = Ic.Map, IsComingSoon = false,
        Tagline = "A flat world map with search, map styles, places and a scale bar.",
    };

    public static readonly ModuleInfo Saved = new()
    {
        Key = "saved", Title = "Saved", Glyph = Ic.Bookmark, IsComingSoon = false,
        Tagline = "Your saved places and lists: favorites, want to go and trips.",
    };

    public static readonly IReadOnlyList<ModuleInfo> Sidebar =
    [
        Home,
        Earth,
        Maps,
        Saved,
        new()
        {
            Key = "directions", Title = "Directions", Glyph = Ic.Directions,
            Tagline = "Driving, transit, walking, biking and flight directions.",
            Description = "Get directions between any places by car, public transit, walking, biking or plane, with several routes to choose from, live traffic, tolls and ferries to avoid, and stops along the way. Turn-by-turn navigation with voice guidance and lane guidance, arrival times that update as you drive, and a route you can send to your phone or fly along in 3D on the Earth page.",
            PrimaryAction = "Get directions",
            Kpis = ["Routes", "Stops", "Trips"],
            Columns = ["From", "To", "By", "Time"],
            Features =
            [
                "Driving, transit, walking, biking and flights",
                "Alternate routes with live traffic",
                "Avoid tolls, highways and ferries",
                "Add stops and reorder them",
                "Turn-by-turn navigation with voice",
                "Lane guidance and speed limits",
                "Leave now, depart at or arrive by",
                "Fly the route in 3D on Earth",
            ],
        },
        new()
        {
            Key = "nearby", Title = "Explore nearby", Glyph = Ic.Food,
            Tagline = "Restaurants, coffee, hotels, gas and things to do around you.",
            Description = "See what's around you or anywhere on the map: restaurants, coffee, groceries, gas stations, EV chargers, hotels, parking, pharmacies, ATMs and things to do. Each place gets a card with hours, how busy it usually is, photos, the menu, phone and website, and you can filter by open now, price and rating.",
            PrimaryAction = "Explore",
            Kpis = ["Places nearby", "Open now", "Saved"],
            Columns = ["Place", "Category", "Distance", "Hours"],
            Features =
            [
                "Restaurants, coffee, bars and takeout",
                "Gas, EV charging and parking",
                "Hotels with prices",
                "Groceries, pharmacies and ATMs",
                "Things to do and events",
                "Open now, price and rating filters",
                "Popular times and photos",
                "Your location on the map",
            ],
        },
        new()
        {
            Key = "streetview", Title = "Street View", Glyph = Ic.StreetView,
            Tagline = "Walk down streets in 360° photos.",
            Description = "Drop the little person anywhere with blue lines on the map and look around in 360° street-level photos. Walk down the road with the arrows, step back in time to older photos of the same spot, look inside museums and landmarks, and add your own 360° photos.",
            PrimaryAction = "Open Street View",
            Kpis = ["Panoramas", "Time travel", "Your photos"],
            Columns = ["Place", "Captured", "By", "Views"],
            Features =
            [
                "Drag the person onto the map or globe",
                "Look around in 360° and walk the street",
                "See older photos of the same spot",
                "Indoor views of museums and landmarks",
                "Add your own 360° photos",
                "Full-screen and split-screen with the map",
            ],
        },
        new()
        {
            Key = "tours", Title = "Tours & stories", Glyph = Ic.Tour,
            Tagline = "Guided flights around the globe, and your own tours.",
            Description = "Take guided tours that fly the globe from place to place with a story card at each stop, like Google Earth's Voyager. Make your own: record a flight, add stops, photos, text and narration, then play it full screen or share it. The Earth page can already play three sample tours.",
            PrimaryAction = "New tour",
            Kpis = ["Tours", "Stops", "Plays"],
            Columns = ["Tour", "Stops", "Length", "Changed"],
            Features =
            [
                "Guided tours with story cards",
                "Record a flight as a tour",
                "Stops with photos, text and narration",
                "Play full screen with music",
                "Quizzes and \"I'm feeling lucky\"",
                "Share tours with a link",
            ],
        },
        new()
        {
            Key = "projects", Title = "Projects", Glyph = Ic.Folder,
            Tagline = "Collections of placemarks, paths and shapes you build and share.",
            Description = "Build a project on the globe: drop placemarks with notes and photos, draw paths and shapes, add full-screen slides and 3D views, then present it like a slide show or share it with family and friends to edit together. Projects can be imported from and exported to Google Earth KML and KMZ files.",
            PrimaryAction = "New project",
            Kpis = ["Projects", "Placemarks", "Shared"],
            Columns = ["Project", "Items", "Shared with", "Changed"],
            Features =
            [
                "Placemarks with notes, photos and links",
                "Lines, paths and shapes",
                "Full-screen slides and 3D views",
                "Present as a slide show",
                "Share and edit together",
                "Import and export KML, KMZ and GPX",
            ],
        },
        new()
        {
            Key = "layers", Title = "Layers & imagery", Glyph = Ic.Layers,
            Tagline = "Satellite imagery, 3D buildings, terrain, borders, weather and more.",
            Description = "Real satellite and aerial imagery, 3D terrain and buildings, historical imagery with a time slider, country borders and place labels, roads, live traffic, transit lines, bike lanes, wildfires, air quality and weather clouds, plus a day and night view with the sun's position.",
            PrimaryAction = "Add layer",
            Kpis = ["Layers on", "Imagery date", "3D coverage"],
            Columns = ["Layer", "Source", "Updated", "Shown"],
            Features =
            [
                "Satellite and aerial imagery",
                "3D terrain and 3D buildings",
                "Historical imagery with a time slider",
                "Borders, labels and roads",
                "Traffic, transit and bike lanes",
                "Clouds, weather and air quality",
                "Day and night with the sun's position",
                "Your own map overlays",
            ],
        },
        new()
        {
            Key = "measure", Title = "Measure & draw", Glyph = Ic.Ruler,
            Tagline = "Distances, areas and elevation profiles.",
            Description = "Measure the distance between any points, the length of a path or the area and perimeter of a shape, in miles, feet, kilometers or acres. See an elevation profile along a route, find the center of a group of places and draw shapes to save into a project.",
            PrimaryAction = "Measure",
            Kpis = ["Measurements", "Paths", "Shapes"],
            Columns = ["Measurement", "Distance or area", "Points", "Changed"],
            Features =
            [
                "Distance between points",
                "Path length and shape area",
                "Miles, feet, kilometers, acres",
                "Elevation profile",
                "Draw lines and shapes",
                "Save measurements to a project",
            ],
        },
        new()
        {
            Key = "holidays", Title = "World holidays", Glyph = Ic.CalendarStar,
            Tagline = "Holidays around the world on the map, for every country and faith.",
            Description = "A holiday map built into GlobeHawk: see which holidays are on today, this week or any date in every country, with public holidays and the festivals and holy days of every religion and tradition (including Christian, Muslim, Jewish, Hindu, Buddhist, Sikh, Shinto, Baháʼí, Wicca and Pagan). Each holiday gets a card with what it is, how it's celebrated and where.",
            PrimaryAction = "Pick a date",
            Kpis = ["Today", "This week", "Countries"],
            Columns = ["Holiday", "Where", "Faith or tradition", "Date"],
            Features =
            [
                "Holidays for every country",
                "Every religion and tradition",
                "Today, this week or any date",
                "Color the map by holiday",
                "Holiday cards with what and how",
                "Add holidays to DayHawk",
            ],
        },
        new()
        {
            Key = "timeline", Title = "Timeline", Glyph = Ic.Timeline,
            Tagline = "Where you've been, kept only on your PC.",
            Description = "An optional, private diary of the places you've been, saved only on your own devices: trips and visits on a calendar, routes on the map, photos from ShutterHawk and LensHawk placed where they were taken, and an easy way to delete any day or all of it.",
            PrimaryAction = "Turn on",
            Kpis = ["Places visited", "Trips", "Miles"],
            Columns = ["Date", "Place", "Time there", "Trip"],
            Features =
            [
                "Off unless you turn it on",
                "Saved only on your own devices",
                "Visits and trips on a calendar",
                "Photos placed where they were taken",
                "Delete a day, a range or everything",
            ],
        },
        new()
        {
            Key = "offline", Title = "Offline maps", Glyph = Ic.Offline,
            Tagline = "Download an area to use without internet.",
            Description = "Download a city, park or whole region ahead of a trip and keep searching, browsing and getting driving directions without a connection. Offline areas update themselves on Wi-Fi and show how much space they use.",
            PrimaryAction = "Download an area",
            Kpis = ["Areas", "Space used", "Updated"],
            Columns = ["Area", "Size", "Expires", "Updated"],
            Features =
            [
                "Pick an area on the map to download",
                "Search and directions offline",
                "Automatic updates on Wi-Fi",
                "See and manage storage",
            ],
        },
    ];

    public static readonly ModuleInfo Settings = new()
    {
        Key = "settings", Title = "Settings", Glyph = Ic.Settings,
        Tagline = "Appearance, units, map style, navigation and more.",
        Description = "Choose light or dark mode, miles or kilometers, the starting view, default map style, globe options (atmosphere, stars, grid lines, 3D buildings), mouse and keyboard controls, navigation voice and route preferences, and where GlobeHawk keeps its offline maps.",
        PrimaryAction = "Save",
        Columns = ["Setting", "Value"],
        Features =
        [
            "Light, dark or match Windows",
            "Miles or kilometers",
            "Starting view and home location",
            "Default map style",
            "Atmosphere, stars and grid lines",
            "Mouse and keyboard controls",
            "Navigation voice and route options",
            "Offline map storage",
        ],
    };

    public static IEnumerable<ModuleInfo> All => Sidebar.Append(Settings);

    public static ModuleInfo? Find(string key) => All.FirstOrDefault(m => m.Key == key);
}

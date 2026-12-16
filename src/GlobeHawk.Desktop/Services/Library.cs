using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using GlobeHawk.Models;

namespace GlobeHawk.Services;

public enum ItemKind { Placemark, Path, Shape }

/// <summary>Something in a project: a placemark (one point), a path (a line) or a shape (a closed area).</summary>
public sealed class ProjectItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public ItemKind Kind { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Color { get; set; } = "#E0464E";
    public List<GeoPoint> Points { get; set; } = [];

    [JsonIgnore] public GeoPoint Center => Points.Count == 0 ? default : Kind == ItemKind.Placemark ? Points[0] : new GeoPoint(Points.Average(p => p.Lon), Points.Average(p => p.Lat));
    [JsonIgnore] public string Measure => Kind switch
    {
        ItemKind.Path => Geo.FormatDistance(Geo.PathLength(Points)),
        ItemKind.Shape => Geo.FormatArea(Geo.Area(Points)),
        _ => Geo.FormatCoordinates(Points.FirstOrDefault()),
    };
    [JsonIgnore] public string Glyph => Kind switch { ItemKind.Path => Ic.Route, ItemKind.Shape => Ic.Shapes, _ => Ic.Pin };

    public Place AsPlace() => new()
    {
        Id = "item:" + Id, Name = Name.Length > 0 ? Name : "Placemark", Area = Description.Length > 0 ? Description : Geo.FormatCoordinates(Center),
        Lat = Center.Lat, Lon = Center.Lon, Kind = PlaceKind.Address, Description = Description, ViewRadius = 400_000,
    };
}

public enum PlaceLabelKind { Home, Work, Custom }

/// <summary>A place you've given a name of your own: Home, Work, "Parents' house", "Gym"…</summary>
public sealed class LabeledPlace
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public PlaceLabelKind Kind { get; set; } = PlaceLabelKind.Custom;
    public string Label { get; set; } = "";
    public string Address { get; set; } = "";
    public double Lat { get; set; }
    public double Lon { get; set; }

    [JsonIgnore] public GeoPoint Point => new(Lon, Lat);
    [JsonIgnore] public string Glyph => Kind switch { PlaceLabelKind.Home => Ic.Home, PlaceLabelKind.Work => Ic.Briefcase, _ => Ic.Heart };

    public Place AsPlace() => new()
    {
        Id = "label:" + Id, Name = Label, Area = Address.Length > 0 ? Address : Geo.FormatCoordinates(Point), Lat = Lat, Lon = Lon,
        Kind = Kind switch { PlaceLabelKind.Home => PlaceKind.Home, PlaceLabelKind.Work => PlaceKind.Work, _ => PlaceKind.Labeled },
        ViewRadius = 3_000_000, Description = Address.Length > 0 ? $"{Label}: {Address}." : $"{Label}.",
    };
}

/// <summary>An area saved for use offline (Offline maps): a city, state, country or the view on screen.</summary>
public sealed class OfflineArea
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public double West { get; set; }
    public double South { get; set; }
    public double East { get; set; }
    public double North { get; set; }
    public int MaxZoom { get; set; }
    public int Images { get; set; }
    public DateTime Saved { get; set; } = DateTime.Now;

    public double[] Bounds() => [West, South, East, North];
}

/// <summary>A project (like Google Earth's): placemarks, paths and shapes you draw or import from KML, KMZ or GPX.</summary>
public sealed class Project
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Untitled project";
    public string Description { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.Now;
    public List<ProjectItem> Items { get; set; } = [];
}

/// <summary>A place you were (Timeline). Times are local.</summary>
public sealed class Visit
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public double Lat { get; set; }
    public double Lon { get; set; }
    public DateTime Start { get; set; }
    public DateTime? End { get; set; }
    public string Source { get; set; } = "";
    [JsonIgnore] public GeoPoint Point => new(Lon, Lat);
}

/// <summary>A trip between visits (Timeline): the path you took.</summary>
public sealed class TimelineTrip
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public string Mode { get; set; } = "";
    public List<GeoPoint> Points { get; set; } = [];
    public double Meters { get; set; }
}

/// <summary>
/// Everything you make in GlobeHawk, kept only on this PC (%LocalAppData%\GlobeHawk\library.json): your saved
/// lists, projects, your own tours and your Timeline. The first time, the sample lists become your starting lists.
/// Automated runs (self-test, screenshots) work on an in-memory copy and never touch the file.
/// </summary>
public static class Library
{
    private sealed class Data
    {
        public int Version { get; set; } = 1;
        public List<SavedList> Lists { get; set; } = [];
        public List<Project> Projects { get; set; } = [];
        public List<Tour> Tours { get; set; } = [];
        public List<Visit> Visits { get; set; } = [];
        public List<TimelineTrip> Trips { get; set; } = [];
        public List<LabeledPlace> Labels { get; set; } = [];
        public List<OfflineArea> OfflineAreas { get; set; } = [];
    }

    private static Data? _data;
    private static Data D => _data ??= Load();

    public static List<SavedList> Lists => D.Lists;
    public static List<Project> Projects => D.Projects;
    public static List<Tour> Tours => D.Tours;
    public static List<Visit> Visits => D.Visits;
    public static List<TimelineTrip> Trips => D.Trips;
    public static List<LabeledPlace> Labels => D.Labels;
    public static List<OfflineArea> OfflineAreas => D.OfflineAreas;

    /// <summary>Raised (on the UI thread) after anything changes.</summary>
    public static event Action? Changed;

    public static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GlobeHawk", "library.json");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, IgnoreReadOnlyProperties = true, Converters = { new JsonStringEnumConverter() } };

    private static bool Automated => SelfTest.IsRunning || Screenshots.IsRunning;

    private static Data Load()
    {
        if (!Automated)
        {
            try
            {
                if (File.Exists(FilePath) && JsonSerializer.Deserialize<Data>(File.ReadAllText(FilePath), Json) is Data d) return d;
            }
            catch
            {
                // Keep a copy of a file we couldn't read, then start fresh.
                try { File.Copy(FilePath, FilePath + ".unreadable", true); } catch { }
            }
        }
        return Seed();
    }

    private static Data Seed()
    {
        var d = new Data();
        foreach (var l in SamplePlaces.Lists)
            d.Lists.Add(new SavedList { Name = l.Name, Glyph = l.Glyph, Color = l.Color, Note = l.Note, IsTrip = l.IsTrip, Places = [.. l.Places] });
        return d;
    }

    // ----- Labeled places (Home, Work, your own names) -----

    public static LabeledPlace? Home => Labels.FirstOrDefault(l => l.Kind == PlaceLabelKind.Home);
    public static LabeledPlace? Work => Labels.FirstOrDefault(l => l.Kind == PlaceLabelKind.Work);

    /// <summary>Home and Work first, then your own labels A to Z.</summary>
    public static IEnumerable<LabeledPlace> SortedLabels =>
        Labels.OrderBy(l => l.Kind).ThenBy(l => l.Label, StringComparer.CurrentCultureIgnoreCase);

    private static List<Place>? _labelPlaces;
    /// <summary>Your labeled places as places (drawn on every map and found by search).</summary>
    public static IReadOnlyList<Place> LabelPlaces => _labelPlaces ??= SortedLabels.Select(l => l.AsPlace()).ToList();

    /// <summary>Sets Home or Work (replacing the old one), or adds or moves a label of your own (a label with the
    /// same name, ignoring case, is moved rather than repeated).</summary>
    public static LabeledPlace SetLabel(PlaceLabelKind kind, string label, GeoPoint at, string address)
    {
        label = kind == PlaceLabelKind.Home ? "Home" : kind == PlaceLabelKind.Work ? "Work" : label.Trim();
        if (label.Length == 0) label = "My place";
        var existing = kind == PlaceLabelKind.Custom
            ? Labels.FirstOrDefault(l => l.Kind == PlaceLabelKind.Custom && l.Label.Equals(label, StringComparison.CurrentCultureIgnoreCase))
            : Labels.FirstOrDefault(l => l.Kind == kind);
        var l = existing ?? new LabeledPlace { Kind = kind, Label = label };
        l.Lat = at.Lat;
        l.Lon = at.Lon;
        l.Address = address;
        if (existing == null) Labels.Add(l);
        Save();
        return l;
    }

    /// <summary>Renames a label of your own (Home and Work keep their names).</summary>
    public static void Rename(LabeledPlace l, string label)
    {
        if (label.Trim().Length == 0 || l.Kind != PlaceLabelKind.Custom) return;
        l.Label = label.Trim();
        Save();
    }

    public static void Delete(LabeledPlace l) { Labels.Remove(l); Save(); }

    /// <summary>The labeled place a place is (by id), or the one within <paramref name="meters"/> of a point.</summary>
    public static LabeledPlace? LabelFor(Place p) =>
        p.Id.StartsWith("label:") ? Labels.FirstOrDefault(l => "label:" + l.Id == p.Id) : LabelAt(p.Point, 60);

    public static LabeledPlace? LabelAt(GeoPoint at, double meters = 150) =>
        Labels.Select(l => (l, d: Geo.Distance(l.Point, at))).Where(x => x.d <= meters).OrderBy(x => x.d).Select(x => x.l).FirstOrDefault();

    /// <summary>Labels whose name starts with (or contains a word starting with) the text: "ho" finds Home,
    /// "par" finds "Parents' house".</summary>
    public static IEnumerable<LabeledPlace> FindLabels(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return [];
        return SortedLabels.Where(l => l.Label.StartsWith(text, StringComparison.CurrentCultureIgnoreCase)
            || l.Label.Split(' ', '\'', '-').Any(w => w.StartsWith(text, StringComparison.CurrentCultureIgnoreCase))
            || (text.Length >= 3 && l.Address.Contains(text, StringComparison.CurrentCultureIgnoreCase)));
    }

    /// <summary>Starts over with the sample lists and nothing else (Settings › Reset, and the self-test).</summary>
    public static void Reset()
    {
        _data = Seed();
        Save();
    }

    public static void Save()
    {
        _labelPlaces = null;
        Changed?.Invoke();
        if (Automated) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(D, Json));
            File.Move(tmp, FilePath, true);
        }
        catch
        {
            Toaster.Show("Couldn't save your places to disk. Check that there's free space.");
        }
    }

    /// <summary>Everything as JSON (Settings › Export).</summary>
    public static string ExportJson() => JsonSerializer.Serialize(D, Json);

    // ----- Lists -----

    private static readonly string[] ListColors = ["#2F7DE1", "#E8A317", "#1E8E5A", "#8B5CF6", "#E0464E", "#0E8FA8", "#D9822B"];

    public static SavedList NewList(string name, bool isTrip = false)
    {
        var l = new SavedList { Name = name.Trim().Length > 0 ? name.Trim() : "New list", Glyph = isTrip ? Ic.Car : Ic.Bookmark, Color = ListColors[Lists.Count % ListColors.Length], IsTrip = isTrip, Note = isTrip ? "Trip" : "" };
        Lists.Add(l);
        Save();
        return l;
    }

    public static bool Contains(SavedList l, Place p) => l.Places.Any(x => Same(x, p));

    public static bool Same(Place a, Place b) => a.Id == b.Id || (a.Name == b.Name && Geo.Distance(a.Point, b.Point) < 30);

    /// <summary>Adds the place to the list, or takes it out if it's already there. Returns true if it's now in the list.</summary>
    public static bool Toggle(SavedList l, Place p)
    {
        int i = l.Places.FindIndex(x => Same(x, p));
        if (i >= 0) l.Places.RemoveAt(i); else l.Places.Add(p);
        Save();
        return i < 0;
    }

    public static void Remove(SavedList l, Place p)
    {
        l.Places.RemoveAll(x => Same(x, p));
        Save();
    }

    public static void Delete(SavedList l) { Lists.Remove(l); Save(); }

    public static IEnumerable<SavedList> ListsWith(Place p) => Lists.Where(l => Contains(l, p));

    // ----- Projects -----

    public static Project NewProject(string name)
    {
        var p = new Project { Name = name.Trim().Length > 0 ? name.Trim() : "Untitled project" };
        Projects.Insert(0, p);
        Save();
        return p;
    }

    public static void Delete(Project p) { Projects.Remove(p); Save(); }

    // ----- Tours -----

    public static Tour NewTour(string title, IEnumerable<Place> stops)
    {
        var t = new Tour { Title = title.Trim().Length > 0 ? title.Trim() : "My tour", Summary = "", Glyph = Ic.Tour, Color = "#0F7C93", Stops = stops.ToList() };
        Tours.Insert(0, t);
        Save();
        return t;
    }

    public static void Delete(Tour t) { Tours.Remove(t); Save(); }

    // ----- Timeline -----

    /// <summary>Adds visits and trips, skipping ones already there (same place and start time). Returns how many visits were new.</summary>
    public static int AddTimeline(IEnumerable<Visit> visits, IEnumerable<TimelineTrip> trips)
    {
        int added = 0;
        var keys = new HashSet<string>(Visits.Select(VisitKey));
        foreach (var v in visits)
            if (keys.Add(VisitKey(v))) { Visits.Add(v); added++; }
        var tripKeys = new HashSet<DateTime>(Trips.Select(t => t.Start));
        foreach (var t in trips)
            if (tripKeys.Add(t.Start)) Trips.Add(t);
        Visits.Sort((a, b) => a.Start.CompareTo(b.Start));
        Trips.Sort((a, b) => a.Start.CompareTo(b.Start));
        Save();
        return added;
    }

    private static string VisitKey(Visit v) => $"{v.Start:O}|{Math.Round(v.Lat, 4)}|{Math.Round(v.Lon, 4)}";

    public static void Delete(Visit v) { Visits.Remove(v); Save(); }

    public static void ClearTimeline() { Visits.Clear(); Trips.Clear(); Save(); }
}

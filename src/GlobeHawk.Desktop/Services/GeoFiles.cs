using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using GlobeHawk.Models;

namespace GlobeHawk.Services;

/// <summary>Reads and writes KML, KMZ (zipped KML) and GPX, so projects, lists and tracks move between GlobeHawk,
/// Google Earth, Google My Maps, GPS units and fitness apps.</summary>
public static class GeoFiles
{
    private static readonly XNamespace Kml = "http://www.opengis.net/kml/2.2";
    private static readonly XNamespace Gpx = "http://www.topografix.com/GPX/1/1";
    private static string F(double v) => v.ToString("0.#######", CultureInfo.InvariantCulture);

    /// <summary>Opens a .kml, .kmz or .gpx file as a project (named after the file or its document).</summary>
    public static Project Import(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        string name = Path.GetFileNameWithoutExtension(path);
        using var stream = File.OpenRead(path);
        return ext switch
        {
            ".kmz" => ReadKmz(stream, name),
            ".gpx" => ReadGpx(stream, name),
            _ => ReadKml(stream, name),
        };
    }

    public static Project ReadKmz(Stream stream, string name)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var entry = zip.Entries.FirstOrDefault(e => e.FullName.Equals("doc.kml", StringComparison.OrdinalIgnoreCase))
            ?? zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".kml", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("This KMZ file has no KML inside.");
        using var s = entry.Open();
        return ReadKml(s, name);
    }

    private static XDocument LoadXml(Stream s) =>
        XDocument.Load(XmlReader.Create(s, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null }));

    /// <summary>Reads Placemarks (points, lines, polygons, multi-geometries) at any depth, keeping their names,
    /// descriptions and line colors. Namespaces are ignored, so KML 2.0–2.2 and Google's extensions all work.</summary>
    public static Project ReadKml(Stream stream, string name)
    {
        var doc = LoadXml(stream);
        var all = doc.Descendants().ToList();
        string docName = all.FirstOrDefault(e => e.Name.LocalName == "Document")?.Elements().FirstOrDefault(e => e.Name.LocalName == "name")?.Value.Trim() ?? "";
        var styles = new Dictionary<string, string>();
        foreach (var st in all.Where(e => e.Name.LocalName == "Style" && e.Attribute("id") != null))
        {
            var color = st.Descendants().FirstOrDefault(e => e.Name.LocalName == "color" && e.Parent?.Name.LocalName is "LineStyle" or "PolyStyle" or "IconStyle")?.Value;
            if (color != null && KmlColor(color) is string hex) styles["#" + st.Attribute("id")!.Value] = hex;
        }
        foreach (var map in all.Where(e => e.Name.LocalName == "StyleMap" && e.Attribute("id") != null))
        {
            var url = map.Descendants().FirstOrDefault(e => e.Name.LocalName == "styleUrl")?.Value.Trim();
            if (url != null && styles.TryGetValue(url, out var hex)) styles["#" + map.Attribute("id")!.Value] = hex;
        }

        var project = new Project { Name = docName.Length > 0 ? docName : name };
        foreach (var pm in all.Where(e => e.Name.LocalName == "Placemark"))
        {
            string pmName = Child(pm, "name")?.Value.Trim() ?? "";
            string desc = StripHtml(Child(pm, "description")?.Value ?? "");
            string? color = null;
            if (Child(pm, "styleUrl")?.Value.Trim() is string su && styles.TryGetValue(su, out var c)) color = c;
            var inline = pm.Descendants().FirstOrDefault(e => e.Name.LocalName == "color" && e.Parent?.Name.LocalName is "LineStyle" or "PolyStyle" or "IconStyle")?.Value;
            if (inline != null && KmlColor(inline) is string ic) color = ic;
            foreach (var geom in pm.Descendants().Where(e => e.Name.LocalName is "Point" or "LineString" or "Polygon" or "LinearRing" or "Track"))
            {
                if (geom.Name.LocalName == "LinearRing" && geom.Parent?.Name.LocalName is "outerBoundaryIs" or "innerBoundaryIs") continue;
                if (geom.Name.LocalName == "Polygon")
                {
                    var outer = geom.Descendants().FirstOrDefault(e => e.Name.LocalName == "outerBoundaryIs")?.Descendants().FirstOrDefault(e => e.Name.LocalName == "coordinates");
                    var ring = Coords(outer?.Value);
                    if (ring.Count > 1 && Geo.Distance(ring[0], ring[^1]) < 1) ring.RemoveAt(ring.Count - 1);
                    if (ring.Count >= 3) project.Items.Add(new ProjectItem { Kind = ItemKind.Shape, Name = pmName, Description = desc, Color = color ?? "#1E8E5A", Points = ring });
                    continue;
                }
                List<GeoPoint> pts = geom.Name.LocalName == "Track"
                    ? geom.Elements().Where(e => e.Name.LocalName == "coord").Select(e => ParsePoint(e.Value.Replace(' ', ','))).Where(p => p != null).Select(p => p!.Value).ToList()
                    : Coords(Child(geom, "coordinates")?.Value);
                if (pts.Count == 0) continue;
                var kind = geom.Name.LocalName == "Point" ? ItemKind.Placemark : geom.Name.LocalName == "LinearRing" ? ItemKind.Shape : ItemKind.Path;
                if (kind == ItemKind.Placemark) pts = [pts[0]];
                project.Items.Add(new ProjectItem { Kind = kind, Name = pmName, Description = desc, Color = color ?? (kind == ItemKind.Placemark ? "#E0464E" : "#1A73E8"), Points = pts });
            }
        }
        if (project.Items.Count == 0) throw new InvalidDataException("No placemarks, paths or shapes were found in this file.");
        return project;
    }

    private static XElement? Child(XElement e, string local) => e.Elements().FirstOrDefault(x => x.Name.LocalName == local);

    /// <summary>"lon,lat[,alt] lon,lat…" → points.</summary>
    public static List<GeoPoint> Coords(string? text)
    {
        var list = new List<GeoPoint>();
        if (string.IsNullOrWhiteSpace(text)) return list;
        foreach (var tuple in text.Split(new[] { ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            if (ParsePoint(tuple) is GeoPoint p) list.Add(p);
        return list;
    }

    private static GeoPoint? ParsePoint(string tuple)
    {
        var parts = tuple.Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return null;
        if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon) ||
            !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)) return null;
        if (Math.Abs(lat) > 90 || Math.Abs(lon) > 180) return null;
        return new GeoPoint(lon, lat);
    }

    /// <summary>KML colors are aabbggrr; returns #rrggbb.</summary>
    public static string? KmlColor(string aabbggrr)
    {
        var s = aabbggrr.Trim();
        if (s.Length != 8) return null;
        return $"#{s[6..8]}{s[4..6]}{s[2..4]}".ToUpperInvariant();
    }

    private static string ToKmlColor(string hex)
    {
        var h = hex.TrimStart('#');
        if (h.Length != 6) h = "1A73E8";
        return $"ff{h[4..6]}{h[2..4]}{h[0..2]}".ToLowerInvariant();
    }

    private static string StripHtml(string html)
    {
        var text = System.Text.RegularExpressions.Regex.Replace(html, "<br\\s*/?>", "\n", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        text = System.Text.RegularExpressions.Regex.Replace(text, "<[^>]+>", "");
        return System.Net.WebUtility.HtmlDecode(text).Trim();
    }

    /// <summary>Reads waypoints (placemarks), routes and tracks (paths) from GPX 1.0 or 1.1.</summary>
    public static Project ReadGpx(Stream stream, string name)
    {
        var doc = LoadXml(stream);
        var project = new Project { Name = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "metadata")?.Elements().FirstOrDefault(e => e.Name.LocalName == "name")?.Value.Trim() is { Length: > 0 } n ? n : name };
        GeoPoint? Pt(XElement e) =>
            double.TryParse(e.Attribute("lat")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) &&
            double.TryParse(e.Attribute("lon")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var lon) ? new GeoPoint(lon, lat) : null;
        foreach (var wpt in doc.Descendants().Where(e => e.Name.LocalName == "wpt"))
            if (Pt(wpt) is GeoPoint p)
                project.Items.Add(new ProjectItem { Kind = ItemKind.Placemark, Name = Child(wpt, "name")?.Value.Trim() ?? "Waypoint", Description = Child(wpt, "desc")?.Value.Trim() ?? "", Points = [p] });
        foreach (var rte in doc.Descendants().Where(e => e.Name.LocalName == "rte"))
        {
            var pts = rte.Elements().Where(e => e.Name.LocalName == "rtept").Select(Pt).Where(p => p != null).Select(p => p!.Value).ToList();
            if (pts.Count > 1) project.Items.Add(new ProjectItem { Kind = ItemKind.Path, Name = Child(rte, "name")?.Value.Trim() ?? "Route", Color = "#1A73E8", Points = pts });
        }
        foreach (var trk in doc.Descendants().Where(e => e.Name.LocalName == "trk"))
        {
            string trkName = Child(trk, "name")?.Value.Trim() ?? "Track";
            var segs = trk.Elements().Where(e => e.Name.LocalName == "trkseg").ToList();
            int segNo = 0;
            foreach (var seg in segs)
            {
                segNo++;
                var pts = seg.Elements().Where(e => e.Name.LocalName == "trkpt").Select(Pt).Where(p => p != null).Select(p => p!.Value).ToList();
                if (pts.Count > 1) project.Items.Add(new ProjectItem { Kind = ItemKind.Path, Name = segs.Count > 1 ? $"{trkName} ({segNo})" : trkName, Color = "#E8710A", Points = pts });
            }
        }
        if (project.Items.Count == 0) throw new InvalidDataException("No waypoints, routes or tracks were found in this GPX file.");
        return project;
    }

    /// <summary>The project as KML 2.2 (opens in Google Earth, My Maps and most GIS apps).</summary>
    public static string ToKml(string name, IEnumerable<ProjectItem> items, string description = "")
    {
        var list = items.ToList();
        var docEl = new XElement(Kml + "Document", new XElement(Kml + "name", name));
        if (description.Length > 0) docEl.Add(new XElement(Kml + "description", description));
        int i = 0;
        foreach (var color in list.Select(it => it.Color).Distinct())
        {
            docEl.Add(new XElement(Kml + "Style", new XAttribute("id", "c" + color.TrimStart('#')),
                new XElement(Kml + "IconStyle", new XElement(Kml + "color", ToKmlColor(color))),
                new XElement(Kml + "LineStyle", new XElement(Kml + "color", ToKmlColor(color)), new XElement(Kml + "width", 4)),
                new XElement(Kml + "PolyStyle", new XElement(Kml + "color", "66" + ToKmlColor(color)[2..]))));
        }
        foreach (var it in list)
        {
            i++;
            var pm = new XElement(Kml + "Placemark", new XElement(Kml + "name", it.Name.Length > 0 ? it.Name : $"Item {i}"));
            if (it.Description.Length > 0) pm.Add(new XElement(Kml + "description", it.Description));
            pm.Add(new XElement(Kml + "styleUrl", "#c" + it.Color.TrimStart('#')));
            string coords = string.Join(" ", (it.Kind == ItemKind.Shape && it.Points.Count > 0 ? it.Points.Append(it.Points[0]) : it.Points).Select(p => $"{F(p.Lon)},{F(p.Lat)},0"));
            pm.Add(it.Kind switch
            {
                ItemKind.Placemark => new XElement(Kml + "Point", new XElement(Kml + "coordinates", coords)),
                ItemKind.Path => new XElement(Kml + "LineString", new XElement(Kml + "tessellate", 1), new XElement(Kml + "coordinates", coords)),
                _ => new XElement(Kml + "Polygon", new XElement(Kml + "tessellate", 1), new XElement(Kml + "outerBoundaryIs", new XElement(Kml + "LinearRing", new XElement(Kml + "coordinates", coords)))),
            });
            docEl.Add(pm);
        }
        var xdoc = new XDocument(new XDeclaration("1.0", "UTF-8", null), new XElement(Kml + "kml", docEl));
        using var sw = new Utf8Writer();
        xdoc.Save(sw);
        return sw.ToString();
    }

    /// <summary>The project as GPX 1.1: placemarks become waypoints, paths become tracks (shapes too, closed).</summary>
    public static string ToGpx(string name, IEnumerable<ProjectItem> items)
    {
        var gpx = new XElement(Gpx + "gpx", new XAttribute("version", "1.1"), new XAttribute("creator", "GlobeHawk (Bytehawk Studio)"),
            new XElement(Gpx + "metadata", new XElement(Gpx + "name", name)));
        var list = items.ToList();
        foreach (var it in list.Where(i => i.Kind == ItemKind.Placemark && i.Points.Count > 0))
            gpx.Add(new XElement(Gpx + "wpt", new XAttribute("lat", F(it.Points[0].Lat)), new XAttribute("lon", F(it.Points[0].Lon)),
                new XElement(Gpx + "name", it.Name), it.Description.Length > 0 ? new XElement(Gpx + "desc", it.Description) : null));
        foreach (var it in list.Where(i => i.Kind != ItemKind.Placemark && i.Points.Count > 1))
        {
            var pts = it.Kind == ItemKind.Shape ? it.Points.Append(it.Points[0]) : it.Points;
            gpx.Add(new XElement(Gpx + "trk", new XElement(Gpx + "name", it.Name),
                new XElement(Gpx + "trkseg", pts.Select(p => new XElement(Gpx + "trkpt", new XAttribute("lat", F(p.Lat)), new XAttribute("lon", F(p.Lon)))))));
        }
        var xdoc = new XDocument(new XDeclaration("1.0", "UTF-8", null), gpx);
        using var sw = new Utf8Writer();
        xdoc.Save(sw);
        return sw.ToString();
    }

    /// <summary>Writes KML, KMZ or GPX depending on the file's extension.</summary>
    public static void Export(string path, string name, IEnumerable<ProjectItem> items, string description = "")
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".gpx") { File.WriteAllText(path, ToGpx(name, items), new UTF8Encoding(false)); return; }
        string kml = ToKml(name, items, description);
        if (ext == ".kmz")
        {
            using var fs = File.Create(path);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
            using var w = new StreamWriter(zip.CreateEntry("doc.kml").Open(), new UTF8Encoding(false));
            w.Write(kml);
            return;
        }
        File.WriteAllText(path, kml, new UTF8Encoding(false));
    }

    /// <summary>A saved list's places as project placemarks (for export).</summary>
    public static IEnumerable<ProjectItem> FromPlaces(IEnumerable<Place> places, string color = "#E0464E") =>
        places.Select(p => new ProjectItem { Kind = ItemKind.Placemark, Name = p.Name, Description = p.Area, Color = color, Points = [p.Point] });

    private sealed class Utf8Writer : StringWriter
    {
        public override Encoding Encoding => new UTF8Encoding(false);
    }
}

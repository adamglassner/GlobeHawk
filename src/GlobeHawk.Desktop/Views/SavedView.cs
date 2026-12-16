using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using GlobeHawk.Models;
using GlobeHawk.Services;

namespace GlobeHawk.Views;

/// <summary>Saved: your lists (Favorites, Want to go, trips…) as cards, each with a small map of its places.
/// Make, rename and delete lists, take places out, open a list on Maps, fly it on Earth, get directions for a trip,
/// export it (KML, KMZ, GPX) or copy it. Lists are kept on this PC.</summary>
public sealed class SavedView : UserControl
{
    private readonly UniformGrid _cards;
    private readonly WrapPanel _chips;
    private string _filter = "All";

    public SavedView()
    {
        var root = new StackPanel();

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
        var newList = new Button { Style = Ui.S("PrimaryButton"), Content = IconLabel(Ic.Add, "New list"), VerticalAlignment = VerticalAlignment.Center };
        newList.Click += (_, _) => { if (ShareUi.Ask("New list", "Name the new list", "My places") is string name) { var l = Library.NewList(name); SetFilter(l.Name); } };
        DockPanel.SetDock(newList, Dock.Right);
        header.Children.Add(newList);
        var import = new Button { Style = Ui.S("GhostButton"), Content = IconLabel(Ic.Import, "Import"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), ToolTip = "Make a list from a KML, KMZ or GPX file's placemarks" };
        import.Click += (_, _) => ImportList();
        DockPanel.SetDock(import, Dock.Right);
        header.Children.Add(import);
        var tile = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 16, 0) };
        tile.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        tile.Child = Ui.Icon(Ic.Bookmark, 24, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center);
        header.Children.Add(tile);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "Saved", Style = Ui.S("PageTitle") });
        titles.Children.Add(new TextBlock { Text = ModuleCatalog.Saved.Tagline, Style = Ui.S("Muted"), FontSize = 14, Margin = new Thickness(0, 4, 0, 0) });
        header.Children.Add(titles);
        root.Children.Add(header);

        _chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        root.Children.Add(_chips);
        _cards = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, -16, 0) };
        root.Children.Add(_cards);
        root.Children.Add(Ui.Wrap("Your lists are kept only on this PC. Save places from any place card (Save), and export a list to share it or open it in Google Earth or a GPS app.", muted: true, size: 12.5)
            .Also(t => t.Margin = new Thickness(0, 6, 0, 0)));
        Content = root;

        Loaded += (_, _) => Library.Changed += Build;
        Unloaded += (_, _) => Library.Changed -= Build;
        Build();
    }

    public IEnumerable<SavedList> Shown => _filter == "All" ? Library.Lists : Library.Lists.Where(l => l.Name == _filter);

    public void SetFilter(string name)
    {
        _filter = name;
        Build();
    }

    private void Build()
    {
        if (_filter != "All" && Library.Lists.All(l => l.Name != _filter)) _filter = "All";
        _chips.Children.Clear();
        foreach (var name in new[] { "All" }.Concat(Library.Lists.Select(l => l.Name)))
        {
            var rb = new RadioButton { Style = Ui.S("ChipRadio"), Content = name, GroupName = "SavedFilter" + GetHashCode(), IsChecked = name == _filter };
            var n = name;
            rb.Checked += (_, _) => { if (_filter != n) SetFilter(n); };
            _chips.Children.Add(rb);
        }
        _cards.Children.Clear();
        _cards.Columns = Shown.Count() == 1 ? 1 : 2;
        foreach (var l in Shown) _cards.Children.Add(ListCard(l).Also(c => c.Margin = new Thickness(0, 0, 16, 16)));
        if (!Library.Lists.Any())
            _cards.Children.Add(Ui.Card(Ui.Wrap("No lists yet. Press New list, or Save a place from its card.", muted: true)));
    }

    private void ImportList()
    {
        if (ShareUi.OpenFile("Places (KML, KMZ, GPX)|*.kml;*.kmz;*.gpx", "Import places into a list") is not string path) return;
        try
        {
            var project = GeoFiles.Import(path);
            var l = ListFromProject(project);
            Toaster.Show($"Made the list {l.Name} with {l.Places.Count} places.");
            SetFilter(l.Name);
        }
        catch (Exception ex) { Toaster.Show("Couldn't import that file: " + ex.Message); }
    }

    /// <summary>A new list from a project's placemarks (paths and shapes are left out; open those in Projects).</summary>
    public static SavedList ListFromProject(Project project)
    {
        var l = Library.NewList(project.Name);
        foreach (var it in project.Items.Where(i => i.Kind == ItemKind.Placemark)) l.Places.Add(it.AsPlace());
        Library.Save();
        return l;
    }

    private FrameworkElement ListCard(SavedList l)
    {
        var sp = new StackPanel();

        var camera = new Camera();
        var map = new MapCanvas(camera) { Pins = l.Places, IsHitTestVisible = false, Height = 180, ShowLabels = false };
        map.SizeChanged += (_, _) => FitInstant(map, l.Places);
        var mapFrame = new Border { CornerRadius = new CornerRadius(12), ClipToBounds = true, Margin = new Thickness(0, 0, 0, 14), Child = map };
        mapFrame.SizeChanged += (_, _) => mapFrame.Clip = new RectangleGeometry(new Rect(0, 0, mapFrame.ActualWidth, mapFrame.ActualHeight), 12, 12);
        sp.Children.Add(mapFrame);

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var moreButton = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(8), Content = Ui.Icon(Ic.More, 16), ToolTip = "Rename, delete, export…", VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(moreButton, $"More for {l.Name}");
        moreButton.Click += (_, _) => ListMenu(moreButton, l);
        DockPanel.SetDock(moreButton, Dock.Right);
        head.Children.Add(moreButton);
        var badge = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(18), Margin = new Thickness(0, 0, 12, 0), Background = GeoPalette.B(l.Color) };
        badge.Child = new TextBlock { Text = l.Glyph, Style = Ui.S("Icon"), Foreground = Brushes.White, FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(badge, Dock.Left);
        head.Children.Add(badge);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = l.Name, Style = Ui.S("CardTitle") });
        titles.Children.Add(Ui.Text($"{l.Places.Count} {(l.Places.Count == 1 ? "place" : "places")}{(l.Note.Length > 0 ? " · " + l.Note : "")}", muted: true, size: 12.5));
        head.Children.Add(titles);
        sp.Children.Add(head);

        int n = 1;
        foreach (var p in l.Places.ToList())
        {
            var target = p;
            var row = new DockPanel();
            var remove = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(6), Content = Ui.Icon(Ic.Dismiss, 10), ToolTip = $"Take {p.Name} out of {l.Name}", VerticalAlignment = VerticalAlignment.Center };
            remove.Click += (_, _) => Library.Remove(l, target);
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            row.Children.Add(PlaceUi.PlaceRow(p, null, () => MainWindow.Instance?.ShowOnMap(target), l.IsTrip ? n++ : null).Also(b => b.Margin = new Thickness(-8, 0, 0, 0)));
            sp.Children.Add(row);
        }
        if (l.Places.Count == 0) sp.Children.Add(Ui.Wrap("Nothing here yet. Use Save on any place card to add places.", muted: true, size: 12.5));

        var buttons = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        var open = new Button { Style = Ui.S("GhostButton"), Margin = new Thickness(0, 0, 8, 8), Content = IconLabel(Ic.Map, "Open in Maps"), IsEnabled = l.Places.Count > 0 };
        open.Click += (_, _) => MainWindow.Instance?.ShowListOnMap(l);
        buttons.Children.Add(open);
        var fly = new Button { Style = Ui.S("GhostButton"), Margin = new Thickness(0, 0, 8, 8), Content = IconLabel(Ic.Tour, "Fly it on Earth"), IsEnabled = l.Places.Count > 0 };
        fly.Click += (_, _) => MainWindow.Instance?.PlayOnEarth(new Tour { Title = l.Name, Summary = l.Note, Glyph = l.Glyph, Color = l.Color, Stops = [.. l.Places] });
        buttons.Children.Add(fly);
        var share = new Button { Style = Ui.S("GhostButton"), Margin = new Thickness(0, 0, 8, 8), Content = IconLabel(Ic.Share, "Share"), IsEnabled = l.Places.Count > 0 };
        share.Click += (_, _) => ShareMenu(share, l);
        buttons.Children.Add(share);
        sp.Children.Add(buttons);
        return Ui.Card(sp, new Thickness(16));
    }

    private static void Add(ContextMenu menu, string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    private void ListMenu(FrameworkElement anchor, SavedList l)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        Add(menu, "Rename…", () => { if (ShareUi.Ask("Rename list", "New name", l.Name, "Rename") is { Length: > 0 } name) { bool shown = _filter == l.Name; l.Name = name; if (shown) _filter = name; Library.Save(); } });
        Add(menu, l.IsTrip ? "Make it a plain list" : "Make it a trip (numbered stops, directions)", () => { l.IsTrip = !l.IsTrip; Library.Save(); });
        if (l.IsTrip && l.Places.Count > 1) Add(menu, "Get directions for this trip", () => MainWindow.Instance?.DirectionsForTrip(l));
        Add(menu, "Make a tour from this list", () => { var t = Library.NewTour(l.Name, l.Places); Toaster.Show($"Made the tour {t.Title}."); MainWindow.Instance?.GoTo("tours"); });
        menu.Items.Add(new Separator());
        Add(menu, "Delete list…", () => { if (ShareUi.Confirm($"Delete the list {l.Name}? Its {l.Places.Count} places stay on the map; only the list goes.")) Library.Delete(l); });
        menu.IsOpen = true;
    }

    private static void ShareMenu(FrameworkElement anchor, SavedList l)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        Add(menu, "Save as KML, KMZ or GPX…", () => ShareUi.ExportItems(l.Name, GeoFiles.FromPlaces(l.Places, l.Color), l.Note));
        Add(menu, "Copy as text", () => ShareUi.Copy(AsText(l), "List"));
        menu.IsOpen = true;
    }

    public static string AsText(SavedList l)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(l.Name);
        int n = 1;
        foreach (var p in l.Places) sb.AppendLine($"{n++}. {p.Name} ({p.Area}) {ShareUi.Link(p.Point, Math.Min(17, ShareUi.ZoomFor(p.ViewRadius)))}");
        return sb.ToString();
    }

    private static StackPanel IconLabel(string glyph, string text)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Ui.Icon(glyph, 15).Also(i => i.Margin = new Thickness(0, 0, 7, 0)));
        row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    /// <summary>Sets a mini map's camera so all the places fit, with room for the pins.</summary>
    internal static void FitInstant(MapCanvas map, IReadOnlyList<Place> places)
    {
        if (places.Count == 0 || map.ActualWidth < 10) return;
        var (center, radius) = MapCanvas.FitView(places.Select(p => p.Point).ToList(), Math.Max(60, map.ActualWidth - 70), Math.Max(60, map.ActualHeight - 60));
        map.Camera.Set(center, Math.Min(radius, 20_000));
        map.InvalidateVisual();
    }
}

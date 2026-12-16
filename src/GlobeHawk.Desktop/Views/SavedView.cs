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
    private readonly ContentControl _labels = new() { Focusable = false, Margin = new Thickness(0, 0, 0, 18) };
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

        root.Children.Add(_labels);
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
        _labels.Content = LabelsCard();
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

    // ----- Labeled places -----

    private FrameworkElement LabelsCard()
    {
        var sp = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var add = DirectionsPanel.SmallButton(Ic.Add, "Add a label", async () => await AddLabelAsync(PlaceLabelKind.Custom)).Also(b => { b.Margin = new Thickness(0); DockPanel.SetDock(b, Dock.Right); });
        head.Children.Add(add);
        head.Children.Add(Ui.CardHeader(Ic.Tag, "Labeled"));
        sp.Children.Add(head);
        sp.Children.Add(Ui.Wrap("Your own names for places: Home, Work, Parents' house, the gym… They show on every map with their own icon, come up first when you search (type \"home\" or \"par\"), and work as Directions starting points and destinations.", muted: true, size: 12.5).Also(t => t.Margin = new Thickness(0, 0, 0, 8)));
        if (Library.Home == null) sp.Children.Add(EmptyRow(Ic.Home, "Home", "Set your home address", PlaceLabelKind.Home));
        if (Library.Work == null) sp.Children.Add(EmptyRow(Ic.Briefcase, "Work", "Set your work address", PlaceLabelKind.Work));
        foreach (var l in Library.SortedLabels.ToList()) sp.Children.Add(LabelRow(l));
        return Ui.Card(sp);
    }

    private FrameworkElement EmptyRow(string glyph, string title, string action, PlaceLabelKind kind)
    {
        var row = new DockPanel();
        row.Children.Add(Ui.Icon(glyph, 18, "Brush.TextMuted").Also(i => { i.Margin = new Thickness(0, 0, 14, 0); DockPanel.SetDock(i, Dock.Left); }));
        var texts = new StackPanel();
        texts.Children.Add(Ui.Text(title, size: 13.5, weight: FontWeights.SemiBold));
        texts.Children.Add(Ui.Text(action, size: 12.5, brushKey: "Brush.Accent"));
        row.Children.Add(texts);
        var b = new Button { Style = Ui.S("BaseButton"), Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8, 7, 8, 7), Margin = new Thickness(-8, 0, -8, 0) };
        b.Click += async (_, _) => await AddLabelAsync(kind);
        return b;
    }

    private FrameworkElement LabelRow(LabeledPlace l)
    {
        var row = new DockPanel();
        var more = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(8), Content = Ui.Icon(Ic.More, 16), ToolTip = "Change, rename or remove", VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(more, $"More for {l.Label}");
        more.Click += (_, _) => LabelMenu(more, l);
        DockPanel.SetDock(more, Dock.Right);
        row.Children.Add(more);
        var go = new Button { Style = Ui.S("GhostButton"), Content = "Directions", Padding = new Thickness(10, 4, 10, 4), MinHeight = 28, Margin = new Thickness(6, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
        go.Click += (_, _) => MainWindow.Instance?.DirectionsTo(l.AsPlace());
        DockPanel.SetDock(go, Dock.Right);
        row.Children.Add(go);
        var place = l.AsPlace();
        row.Children.Add(PlaceUi.PlaceRow(place, null, () => MainWindow.Instance?.ShowOnMap(place)).Also(b => b.Margin = new Thickness(-8, 0, 0, 0)));
        return row;
    }

    private static void LabelMenu(FrameworkElement anchor, LabeledPlace l)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        Add(menu, "Change the address…", async () => await ChangeAddressAsync(l));
        Add(menu, "Move it to where I am now", async () =>
        {
            try
            {
                var fix = await MyLocation.LocateAsync();
                var here = await GeoSearch.WhatsHereAsync(fix.Point, 18);
                Library.SetLabel(l.Kind, l.Label, fix.Point, here == null ? "" : here.Kind == PlaceKind.Address ? $"{here.Name}, {here.Area}" : here.Area);
                Toaster.Show($"Moved {l.Label} to where you are.");
            }
            catch (RoutingException ex) { Toaster.Show(ex.Message); }
        });
        Add(menu, "Move it to the middle of the map", () =>
        {
            if (MainWindow.Instance?.Camera.Center is GeoPoint c) { Library.SetLabel(l.Kind, l.Label, c, ""); Toaster.Show($"Moved {l.Label}."); }
        });
        if (l.Kind == PlaceLabelKind.Custom)
            Add(menu, "Rename…", () => { if (ShareUi.Ask("Rename label", "New name", l.Label, "Rename") is { Length: > 0 } name) Library.Rename(l, name); });
        Add(menu, "Copy the address", () => ShareUi.Copy(l.Address.Length > 0 ? l.Address : ShareUi.Coordinates(l.Point), "Address"));
        menu.Items.Add(new Separator());
        Add(menu, "Remove", () => { if (ShareUi.Confirm($"Remove the {l.Label} label? The place itself stays on the map.")) Library.Delete(l); });
        menu.IsOpen = true;
    }

    /// <summary>Asks for a name (for your own labels) and an address, finds it, and saves the label.</summary>
    public static async Task<LabeledPlace?> AddLabelAsync(PlaceLabelKind kind, string? name = null, string? address = null)
    {
        if (kind == PlaceLabelKind.Custom)
        {
            name ??= ShareUi.Ask("Add a label", "What do you call this place? (Parents' house, Gym, School…)", "", "Next");
            if (string.IsNullOrWhiteSpace(name)) return null;
        }
        else name = kind.ToString();
        address ??= ShareUi.Ask(name, $"Where is {(kind == PlaceLabelKind.Custom ? name : "your " + name.ToLowerInvariant())}? Type an address or a place.", "", "Find");
        if (string.IsNullOrWhiteSpace(address)) return null;
        return await SetFromAddressAsync(kind, name, address);
    }

    /// <summary>Finds an address (nearest to the map first) and puts the label there.</summary>
    public static async Task<LabeledPlace?> SetFromAddressAsync(PlaceLabelKind kind, string name, string text)
    {
        var found = await GeoSearch.SearchAsync(text, MainWindow.Instance?.Camera.Center);
        if (found.FirstOrDefault() is not Place p)
        {
            Toaster.Show($"Couldn't find \"{text}\". Check the address (and your internet connection), or right-click the spot on the map and choose Label this spot.");
            return null;
        }
        string address = p.Kind == PlaceKind.Address ? p.Name + (p.Area.Length > 0 ? ", " + p.Area : "") : p.Name + (p.Area.Length > 0 ? ", " + p.Area : "");
        var l = Library.SetLabel(kind, name, p.Point, address);
        Toaster.Show($"Saved {l.Label}: {address}.");
        return l;
    }

    private static async Task ChangeAddressAsync(LabeledPlace l)
    {
        if (ShareUi.Ask(l.Label, $"New address for {l.Label}", l.Address, "Find") is { Length: > 0 } text) await SetFromAddressAsync(l.Kind, l.Label, text);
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
        var map = new MapCanvas(camera) { Pins = l.Places, IsHitTestVisible = false, Height = 180, ShowLabels = false, ShowLabeledPlaces = false };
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

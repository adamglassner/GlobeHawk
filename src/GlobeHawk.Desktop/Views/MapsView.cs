using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using GlobeHawk.Models;
using GlobeHawk.Services;

namespace GlobeHawk.Views;

/// <summary>
/// Maps: a flat world map like Google Maps. The left panel has search, Directions, quick categories and either the
/// selected place's card or your saved lists; the map has a Layers chooser (Default, Satellite, Terrain, plus
/// Transit, Biking, clouds and overlays) bottom left, zoom and Earth view bottom right, and a scale bar.
/// </summary>
public sealed class MapsView : UserControl
{
    public MapCanvas Map { get; }
    private readonly ContentControl _panelBody;
    private readonly TextBlock _pointer;
    private readonly Border _layersThumb;
    private readonly TextBlock _layersLabel;
    private readonly TextBlock _credits;

    public MapsView(Camera camera)
    {
        Map = new MapCanvas(camera);
        if (Enum.TryParse<MapStyle>(App.Settings.MapStyle, out var style)) Map.WorldStyle = style;

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(392) });
        root.ColumnDefinitions.Add(new ColumnDefinition());

        // ----- Left panel -----
        var panel = new DockPanel();
        var head = new StackPanel { Margin = new Thickness(18, 18, 18, 10) };
        var searchRow = new DockPanel();
        var directions = new Button { Style = Ui.S("PrimaryButton"), Width = 44, Height = 44, Padding = new Thickness(0), Margin = new Thickness(8, 0, 0, 0), Content = Ui.Icon(Ic.Directions, 18).Also(i => i.SetResourceReference(TextBlock.ForegroundProperty, "Brush.AccentText")), ToolTip = "Directions", Tag = "Directions" };
        System.Windows.Automation.AutomationProperties.SetName(directions, "Directions");
        directions.Click += (_, _) => ShowDirections();
        DockPanel.SetDock(directions, Dock.Right);
        searchRow.Children.Add(directions);
        SearchBox = new PlaceUi.SearchField("Search Maps", hit =>
        {
            if (hit.Place != null) Map.FlyTo(hit.Place);
            else { Map.Selected = null; Map.FlyTo(hit.Point, hit.Radius); }
        }, () => Map.Camera.Center);
        searchRow.Children.Add(SearchBox);
        head.Children.Add(searchRow);

        var chips = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var key in new[] { "restaurants", "coffee", "hotels", "gas", "things", "parking", "groceries", "ev" })
        {
            var cat = Nearby.Find(key)!;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Ui.Icon(cat.Glyph, 13, "Brush.Accent").Also(i => i.Margin = new Thickness(0, 0, 6, 0)));
            row.Children.Add(new TextBlock { Text = cat.Label, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center });
            var b = new Button { Style = Ui.S("GhostButton"), Content = row, Padding = new Thickness(10, 4, 12, 4), MinHeight = 30, Margin = new Thickness(0, 0, 6, 6), ToolTip = $"{cat.Label} near the middle of the map" };
            b.Click += (_, _) => _ = ShowNearby().Search(cat);
            System.Windows.Automation.AutomationProperties.SetName(b, cat.Label);
            chips.Children.Add(b);
        }
        head.Children.Add(chips);
        DockPanel.SetDock(head, Dock.Top);
        panel.Children.Add(head);

        var line = new Border { Height = 1, Margin = new Thickness(0, 0, 0, 0) };
        line.SetResourceReference(Border.BackgroundProperty, "Brush.Border");
        DockPanel.SetDock(line, Dock.Top);
        panel.Children.Add(line);

        _panelBody = new ContentControl { Focusable = false, Margin = new Thickness(18, 14, 18, 18) };
        panel.Children.Add(new ScrollViewer { Content = _panelBody, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false });

        var panelHost = new Border { BorderThickness = new Thickness(0, 0, 1, 0), Child = panel };
        panelHost.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        panelHost.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        root.Children.Add(panelHost.At(0));

        // ----- Map and its floating controls -----
        var mapArea = new Grid();
        mapArea.Children.Add(Map);

        // Layers chooser
        _layersThumb = new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(2), BorderBrush = Brushes.White };
        _layersLabel = new TextBlock { Foreground = Brushes.White, FontSize = 11, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 5) };
        var thumbGrid = new Grid();
        thumbGrid.Children.Add(_layersThumb);
        thumbGrid.Children.Add(new Border { CornerRadius = new CornerRadius(0, 0, 10, 10), Height = 22, VerticalAlignment = VerticalAlignment.Bottom, Background = new SolidColorBrush(Color.FromArgb(0x88, 0, 0, 0)), Margin = new Thickness(2) });
        thumbGrid.Children.Add(Ui.Icon(Ic.Layers, 13).Also(i => { i.Foreground = Brushes.White; i.HorizontalAlignment = HorizontalAlignment.Left; i.VerticalAlignment = VerticalAlignment.Top; i.Margin = new Thickness(7, 6, 0, 0); }));
        thumbGrid.Children.Add(_layersLabel);
        var layers = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(0), Content = thumbGrid, ToolTip = "Switch map style" };
        layers.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 2, Opacity = 0.35 };
        System.Windows.Automation.AutomationProperties.SetName(layers, "Switch map style");
        layers.Click += (_, _) => { if (_layersThumb.Tag is MapStyle next) SetStyle(next); };
        var more = EarthView.MapButton(Ic.Layers, "More layers", b => LayersMenu(b));
        more.VerticalAlignment = VerticalAlignment.Bottom;
        more.Margin = new Thickness(10, 0, 0, 0);
        var layerRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(18, 0, 0, 22) };
        layerRow.Children.Add(layers);
        layerRow.Children.Add(more);
        mapArea.Children.Add(layerRow);

        var controls = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 18, 80) };
        controls.Children.Add(EarthView.MapButton(Ic.MyLocation, "My location", async _ => await EarthView.ShowMyLocation(Map, 4_000_000)));
        controls.Children.Add(EarthView.MapButton(Ic.Ruler, "Measure distance and area", _ => ShowMeasure()));
        controls.Children.Add(EarthView.MapButton(Ic.StreetView, "Street View here", _ => MainWindow.Instance?.StreetViewAt(Map.Selected?.Point ?? Map.Camera.Center)));
        controls.Children.Add(EarthView.MapButton(Ic.Share, "Share, save a picture or print", b => ShareUi.ViewMenu(b, Map)));
        controls.Children.Add(EarthView.MapButton(Ic.ZoomIn, "Zoom in (+)", _ => Map.ZoomBy(2)));
        controls.Children.Add(EarthView.MapButton(Ic.ZoomOut, "Zoom out (−)", _ => Map.ZoomBy(0.5)));
        controls.Children.Add(EarthView.MapButton(Ic.Globe, "Switch to Earth (globe view)", _ => MainWindow.Instance?.GoTo("earth")));
        mapArea.Children.Add(controls);

        _pointer = new TextBlock { FontSize = 11.5, Margin = new Thickness(10, 4, 10, 4) };
        _pointer.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextMuted");
        var pointerHost = new Border { CornerRadius = new CornerRadius(8), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 12), Child = _pointer, Opacity = 0.92 };
        pointerHost.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        mapArea.Children.Add(pointerHost);

        var hint = new Border { CornerRadius = new CornerRadius(8), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 14, 0, 0), Padding = new Thickness(12, 6, 12, 6), Visibility = Visibility.Collapsed };
        hint.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        hint.Child = Ui.Text("The built-in world has no street detail. Switch to Streets (L) for roads and buildings.", size: 12.5);
        hint.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 10, ShadowDepth = 2, Opacity = 0.2 };
        mapArea.Children.Add(hint);
        _credits = new TextBlock { FontSize = 10.5, Margin = new Thickness(8, 2, 8, 3), TextTrimming = TextTrimming.CharacterEllipsis };
        _credits.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextMuted");
        var creditsHost = new Border { CornerRadius = new CornerRadius(6, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, MaxWidth = 520, Child = _credits, Opacity = 0.9 };
        creditsHost.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        mapArea.Children.Add(creditsHost);
        root.Children.Add(mapArea.At(1));

        Map.PointerMoved += p =>
        {
            _pointer.Text = p is GeoPoint g ? Geo.FormatCoordinates(g) : "";
            pointerHost.Visibility = _pointer.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        };
        pointerHost.Visibility = Visibility.Collapsed;
        Map.ViewChanged += () =>
        {
            hint.Visibility = Map.WorldStyle == MapStyle.Simple && Map.ZoomLevel > 9 ? Visibility.Visible : Visibility.Collapsed;
            string credits = Map.Attribution;
            _credits.Text = credits.Length > 0 ? credits : "GlobeHawk's built-in world (works offline)";
        };
        Map.SelectionChanged += _ => OnSelection();
        Map.MenuBuilding += (menu, at) =>
        {
            void Add(string header, Action action)
            {
                var item = new MenuItem { Header = header };
                item.Click += (_, _) => action();
                menu.Items.Add(item);
            }
            menu.Items.Add(new Separator());
            Add("Directions from here", () => _ = (Directions ?? ShowDirections()).SetTrip("Dropped pin", at, null, null));
            Add("Directions to here", () => _ = (Directions ?? ShowDirections()).SetTrip(null, null, "Dropped pin", at));
            Add("Explore nearby here", () => { Map.FlyTo(at, Math.Max(Map.Camera.Radius, 600_000)); ShowNearby(); });
            if (MeasureBox == null) Add("Measure distance from here", () => ShowMeasure().Add(at));
        };
        DirectionsPanel.ActiveShapes.Clear();
        EventHandler themeChanged = (_, _) => UpdateLayersThumb();
        Loaded += (_, _) => { Map.Focus(); App.ThemeChanged += themeChanged; };
        Unloaded += (_, _) => App.ThemeChanged -= themeChanged;

        Content = root;
        UpdateLayersThumb();
        ShowPanel();
        Map.Refresh(); // fills in the credits line
    }

    public PlaceUi.SearchField SearchBox { get; }

    private enum PanelMode { Home, Directions, Nearby, Measure }
    private PanelMode _mode;
    private Action? _leave;

    public DirectionsPanel? Directions { get; private set; }
    public NearbyPanel? NearbyBox { get; private set; }
    public MeasurePanel? MeasureBox { get; private set; }

    private void Leave()
    {
        var leave = _leave;
        _leave = null;
        _mode = PanelMode.Home;
        leave?.Invoke();
    }

    /// <summary>Back to the usual panel (saved lists, or the selected place).</summary>
    public void ShowHome()
    {
        Leave();
        Map.Selected = null;
        ShowPanel();
    }

    /// <summary>Opens Directions in the panel.</summary>
    public DirectionsPanel ShowDirections()
    {
        if (Directions != null) return Directions;
        Leave();
        _mode = PanelMode.Directions;
        var d = Directions = new DirectionsPanel(Map, ShowHome);
        _leave = () =>
        {
            Map.Shapes.RemoveAll(sh => DirectionsPanel.ActiveShapes.Contains(sh));
            DirectionsPanel.ActiveShapes.Clear();
            Map.Pins = SamplePlaces.All;
            Directions = null;
            Map.InvalidateVisual();
        };
        _panelBody.Content = d;
        return d;
    }

    /// <summary>Opens Explore nearby in the panel.</summary>
    public NearbyPanel ShowNearby()
    {
        if (NearbyBox != null) { Map.Selected = null; _panelBody.Content = NearbyBox; return NearbyBox; }
        Leave();
        _mode = PanelMode.Nearby;
        var n = NearbyBox = new NearbyPanel(Map, ShowHome);
        _leave = () => { Map.Pins = SamplePlaces.All; NearbyBox = null; Map.InvalidateVisual(); };
        Map.Selected = null;
        _panelBody.Content = n;
        return n;
    }

    /// <summary>Opens Measure &amp; draw in the panel (clicks on the map add points).</summary>
    public MeasurePanel ShowMeasure()
    {
        if (MeasureBox != null) return MeasureBox;
        Leave();
        _mode = PanelMode.Measure;
        Map.Selected = null;
        var m = MeasureBox = new MeasurePanel(Map, ShowHome);
        _leave = () => { m.Detach(); MeasureBox = null; };
        _panelBody.Content = m;
        return m;
    }

    private void OnSelection()
    {
        switch (_mode)
        {
            case PanelMode.Home:
                ShowPanel();
                break;
            case PanelMode.Nearby when NearbyBox != null:
                if (Map.Selected is Place p)
                {
                    var card = PlaceUi.PlaceCard(p, "Earth", () => MainWindow.Instance?.ShowOnEarth(p), () => Map.Selected = null);
                    var sp = new StackPanel();
                    sp.Children.Add(DirectionsPanel.BackLink("Nearby results", () => Map.Selected = null));
                    sp.Children.Add(card);
                    _panelBody.Content = sp;
                }
                else _panelBody.Content = NearbyBox;
                break;
        }
    }

    /// <summary>The place card is showing (rather than the saved lists).</summary>
    public bool CardShown => Map.Selected != null;

    private void ShowPanel()
    {
        var p = Map.Selected;
        if (p != null)
        {
            _panelBody.Content = PlaceUi.PlaceCard(p, "Earth", () => MainWindow.Instance?.ShowOnEarth(p), () => Map.Selected = null);
            return;
        }
        var list = new StackPanel();
        list.Children.Add(new TextBlock { Text = "SAVED", Style = Ui.S("SectionLabel") });
        foreach (var l in Library.Lists)
        {
            var row = new DockPanel();
            var badge = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Margin = new Thickness(0, 0, 12, 0), Background = GeoPalette.B(l.Color) };
            badge.Child = new TextBlock { Text = l.Glyph, Style = Ui.S("Icon"), Foreground = Brushes.White, FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(badge, Dock.Left);
            row.Children.Add(badge);
            row.Children.Add(Ui.Text($"{l.Places.Count} places", muted: true, size: 12).Also(t => DockPanel.SetDock(t, Dock.Right)));
            var texts = new StackPanel();
            texts.Children.Add(Ui.Text(l.Name, size: 13.5, weight: FontWeights.SemiBold));
            texts.Children.Add(Ui.Text(l.Note, muted: true, size: 12));
            row.Children.Add(texts);
            var b = new Button { Style = Ui.S("BaseButton"), Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8, 7, 8, 7), Margin = new Thickness(-8, 0, -8, 0) };
            System.Windows.Automation.AutomationProperties.SetName(b, l.Name);
            var target = l;
            b.Click += (_, _) => ShowList(target);
            list.Children.Add(b);
        }
        list.Children.Add(new TextBlock { Text = "EXPLORE", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 18, 0, 8) });
        foreach (var p2 in SamplePlaces.All.Take(8))
        {
            var target = p2;
            list.Children.Add(PlaceUi.PlaceRow(p2, null, () => Map.FlyTo(target)).Also(b => b.Margin = new Thickness(-8, 0, -8, 0)));
        }
        _panelBody.Content = list;
    }

    /// <summary>Shows one saved list in the panel and fits the map around its places.</summary>
    public void ShowList(SavedList l)
    {
        Leave();
        var sp = new StackPanel();
        var back = new Button { Style = Ui.S("LinkButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-8, 0, 0, 8) };
        var backRow = new StackPanel { Orientation = Orientation.Horizontal };
        backRow.Children.Add(Ui.Icon(Ic.ChevronLeft, 12, "Brush.Accent").Also(i => i.Margin = new Thickness(0, 0, 6, 0)));
        backRow.Children.Add(new TextBlock { Text = "Saved" });
        back.Content = backRow;
        back.Click += (_, _) => ShowPanel();
        sp.Children.Add(back);
        sp.Children.Add(new TextBlock { Text = l.Name, FontSize = 19, FontWeight = FontWeights.Bold }.Also(t => { t.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont"); t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text"); }));
        sp.Children.Add(Ui.Text($"{l.Places.Count} places · {l.Note}", muted: true, size: 12.5).Also(t => t.Margin = new Thickness(0, 2, 0, 12)));
        if (l.IsTrip)
            sp.Children.Add(DirectionsPanel.SmallButton(Ic.Route, "Get directions for this trip", () => _ = ShowDirections().SetStops(l.Places, l.Mode)).Also(b => { b.HorizontalAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(0, 0, 0, 12); }));
        int n = 1;
        Place? prev = null;
        foreach (var p in l.Places)
        {
            var target = p;
            string? right = l.IsTrip && prev != null ? Geo.FormatDistance(Geo.Distance(prev.Point, p.Point)) : null;
            sp.Children.Add(PlaceUi.PlaceRow(p, right, () => Map.FlyTo(target), l.IsTrip ? n : null).Also(b => b.Margin = new Thickness(-8, 0, -8, 0)));
            prev = p;
            n++;
        }
        if (l.IsTrip)
            sp.Children.Add(Ui.Wrap("Distances are straight-line between stops; Get directions for this trip shows the driving route.", muted: true, size: 12).Also(t => t.Margin = new Thickness(0, 10, 0, 0)));
        _panelBody.Content = sp;
        Fit(l.Places);
    }

    /// <summary>Flies so all the given places fit on the map.</summary>
    public void Fit(IReadOnlyList<Place> places)
    {
        if (places.Count == 0) return;
        var (center, radius) = MapCanvas.FitView(places.Select(p => p.Point).ToList(), Math.Max(120, Map.ActualWidth - 160), Math.Max(120, Map.ActualHeight - 160));
        Map.Selected = null;
        Map.FlyTo(center, Math.Min(radius, 60_000));
    }

    private void LayersMenu(Button anchor)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Top };
        foreach (var style in new[] { MapStyle.Default, MapStyle.Satellite, MapStyle.Terrain, MapStyle.Transit, MapStyle.Biking, MapStyle.Clouds, MapStyle.NightLights, MapStyle.Simple })
        {
            var item = new MenuItem { Header = TileLayers.Name(style), IsCheckable = true, IsChecked = style == Map.WorldStyle };
            var st = style;
            item.Click += (_, _) => SetStyle(st);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        foreach (var item in EarthView.LayerToggles(Map.Refresh)) menu.Items.Add(item);
        var labels = new MenuItem { Header = "GlobeHawk's city and sea names", IsCheckable = true, IsChecked = Map.ShowLabels };
        labels.Click += (_, _) => Map.ShowLabels = !Map.ShowLabels;
        menu.Items.Add(labels);
        menu.Items.Add(new Separator());
        var more = new MenuItem { Header = "Layers & imagery…" };
        more.Click += (_, _) => MainWindow.Instance?.GoTo("layers");
        menu.Items.Add(more);
        menu.IsOpen = true;
    }

    public void SetStyle(MapStyle style)
    {
        Map.WorldStyle = style;
        App.Settings.MapStyle = style.ToString();
        App.Settings.Save();
        UpdateLayersThumb();
    }

    /// <summary>The Layers button previews the style you'd switch to (like Google Maps).</summary>
    private void UpdateLayersThumb()
    {
        var next = Map.WorldStyle == MapStyle.Satellite ? MapStyle.Default : MapStyle.Satellite;
        var pal = GeoPalette.For(next, App.IsDark);
        var g = new DrawingGroup();
        g.Children.Add(new GeometryDrawing(pal.Water, null, new RectangleGeometry(new Rect(0, 0, 64, 64))));
        g.Children.Add(new GeometryDrawing(pal.Land, null, Geometry.Parse("M0,8 C14,4 22,14 30,10 C40,6 44,18 40,26 C36,34 46,40 44,52 C42,60 30,64 20,64 L0,64 Z")));
        g.Children.Add(new GeometryDrawing(pal.Land, null, Geometry.Parse("M50,0 L64,0 L64,30 C58,28 52,20 54,12 C55,7 52,4 50,0 Z")));
        _layersThumb.Background = new DrawingBrush(g) { Stretch = Stretch.Fill };
        _layersLabel.Text = next == MapStyle.Satellite ? "Satellite" : "Streets";
        _layersThumb.Tag = next;
    }

    public bool HandleKeyDown(KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox) return false;
        if (e.Key == Key.L && Keyboard.Modifiers == ModifierKeys.None)
        {
            SetStyle(Map.WorldStyle == MapStyle.Satellite ? MapStyle.Default : MapStyle.Satellite);
            return true;
        }
        return false;
    }
}

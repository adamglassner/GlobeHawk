using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using GlobeHawk.Models;
using GlobeHawk.Services;

namespace GlobeHawk.Views;

/// <summary>
/// Earth: the 3D globe filling the page, like Google Earth. A floating panel on the left has search and two tabs
/// (Tours and Places); the selected place's card shows on the right; map style, grid lines and "I'm feeling lucky"
/// sit top right; zoom, compass and Maps view bottom right; and a status bar shows the point under the mouse and the
/// eye altitude. Tours fly from stop to stop with a player bar at the bottom.
/// </summary>
public sealed class EarthView : UserControl
{
    public GlobeCanvas Globe { get; }
    private readonly Border _cardHost;
    private readonly ContentControl _card;
    private readonly ContentControl _panelBody;
    private readonly TextBlock _pointer, _altitude, _credits;
    private readonly Border _tourBar;
    private readonly TextBlock _tourTitle, _tourStop;
    private readonly Button _tourPlay;
    private string _tab = "Tours";

    public EarthView(Camera camera)
    {
        Globe = new GlobeCanvas(camera) { ShowGrid = App.Settings.ShowGrid };
        if (Enum.TryParse<MapStyle>(App.Settings.EarthStyle, out var earthStyle)) Globe.WorldStyle = earthStyle;
        var root = new Grid();
        root.Children.Add(Globe);

        // ----- Left panel: search + Tours / Places -----
        var panel = new StackPanel();
        var search = new PlaceUi.SearchField("Search Earth", hit =>
        {
            StopTour();
            if (hit.Place != null) Globe.FlyTo(hit.Place);
            else { Globe.Selected = null; Globe.FlyTo(hit.Point, hit.Radius); }
        }, () => Globe.Camera.Center);
        SearchBox = search;
        panel.Children.Add(search);
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 10) };
        foreach (var t in new[] { "Tours", "Places" })
        {
            var rb = new RadioButton { Style = Ui.S("ChipRadio"), Content = t, GroupName = "EarthTabs" + GetHashCode(), IsChecked = t == _tab };
            var name = t;
            rb.Checked += (_, _) => ShowTab(name);
            tabs.Children.Add(rb);
        }
        panel.Children.Add(tabs);
        _panelBody = new ContentControl { Focusable = false };
        panel.Children.Add(new ScrollViewer { Content = _panelBody, MaxHeight = 520, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false });
        root.Children.Add(Floating(panel, 330).Also(b => { b.HorizontalAlignment = HorizontalAlignment.Left; b.VerticalAlignment = VerticalAlignment.Top; b.Margin = new Thickness(18, 18, 0, 0); }));

        // ----- Right: place card -----
        _card = new ContentControl { Focusable = false };
        _cardHost = Floating(new ScrollViewer { Content = _card, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false }, 340).Also(b =>
        {
            b.HorizontalAlignment = HorizontalAlignment.Right; b.VerticalAlignment = VerticalAlignment.Top; b.Margin = new Thickness(0, 74, 74, 0);
            b.Visibility = Visibility.Collapsed; b.Padding = new Thickness(14);
        });
        root.Children.Add(_cardHost);
        root.SizeChanged += (_, _) => _cardHost.MaxHeight = Math.Max(240, root.ActualHeight - 74 - 48);

        // ----- Top right: style, grid, lucky, measure, share -----
        var tools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 18, 18, 0) };
        tools.Children.Add(MapButton(Ic.Layers, "Map style", StyleMenu));
        tools.Children.Add(MapButton(Ic.Grid, "Grid lines", b =>
        {
            Globe.ShowGrid = !Globe.ShowGrid;
            App.Settings.ShowGrid = Globe.ShowGrid;
            App.Settings.Save();
            Toaster.Show(Globe.ShowGrid ? "Grid lines on." : "Grid lines off.");
        }));
        tools.Children.Add(MapButton(Ic.Sparkle, "I'm feeling lucky", _ => FeelingLucky()));
        tools.Children.Add(MapButton(Ic.Ruler, "Measure distance and area", _ => ToggleMeasure()));
        tools.Children.Add(MapButton(Ic.Share, "Share, save a picture or print", b => ShareUi.ViewMenu(b, Globe)));
        root.Children.Add(tools);

        // ----- Bottom right: compass, zoom, Street View, Maps -----
        var controls = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 18, 46) };
        controls.Children.Add(MapButton(Ic.Compass, "Reset the view (north up, whole Earth)", _ => ResetView()));
        controls.Children.Add(MapButton(Ic.StreetView, "Street View here", _ => MainWindow.Instance?.StreetViewAt(Globe.Selected?.Point ?? Globe.Camera.Center)));
        controls.Children.Add(MapButton(Ic.MyLocation, "My location", async _ => await ShowMyLocation(Globe, 60_000)));
        controls.Children.Add(MapButton(Ic.ZoomIn, "Zoom in (+)", _ => Globe.ZoomBy(1.6)));
        controls.Children.Add(MapButton(Ic.ZoomOut, "Zoom out (−)", _ => Globe.ZoomBy(1 / 1.6)));
        controls.Children.Add(MapButton(Ic.Map, "Switch to Maps", _ => MainWindow.Instance?.GoTo("maps")));
        root.Children.Add(controls);

        // ----- Tour player -----
        var tourRow = new DockPanel();
        var tourButtons = new StackPanel { Orientation = Orientation.Horizontal };
        tourButtons.Children.Add(SmallButton(Ic.ChevronLeft, "Previous stop", () => Step(-1)));
        _tourPlay = SmallButton(Ic.Pause, "Pause", () => TogglePause());
        tourButtons.Children.Add(_tourPlay);
        tourButtons.Children.Add(SmallButton(Ic.ChevronRight, "Next stop", () => Step(1)));
        tourButtons.Children.Add(SmallButton(Ic.Dismiss, "Stop the tour", StopTour));
        DockPanel.SetDock(tourButtons, Dock.Right);
        tourRow.Children.Add(tourButtons);
        var tourTexts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 16, 0) };
        _tourTitle = Ui.Text("", size: 13.5, weight: FontWeights.SemiBold);
        _tourStop = Ui.Text("", muted: true, size: 12);
        tourTexts.Children.Add(_tourTitle);
        tourTexts.Children.Add(_tourStop);
        tourRow.Children.Add(tourTexts);
        _tourBar = Floating(tourRow, 520).Also(b =>
        {
            b.HorizontalAlignment = HorizontalAlignment.Center; b.VerticalAlignment = VerticalAlignment.Bottom; b.Margin = new Thickness(0, 0, 0, 44);
            b.Padding = new Thickness(14, 8, 8, 8); b.Visibility = Visibility.Collapsed;
        });
        root.Children.Add(_tourBar);

        _measureHost = Floating(new ContentControl(), 330).Also(b =>
        {
            b.HorizontalAlignment = HorizontalAlignment.Left; b.VerticalAlignment = VerticalAlignment.Bottom; b.Margin = new Thickness(18, 0, 0, 44);
            b.Padding = new Thickness(16, 12, 16, 12); b.Visibility = Visibility.Collapsed; b.MaxHeight = 520;
        });
        root.Children.Add(_measureHost);
        Globe.Shapes.AddRange(DirectionsPanel.ActiveShapes);

        // ----- Status bar -----
        var status = new DockPanel { VerticalAlignment = VerticalAlignment.Bottom, Height = 28, Background = new SolidColorBrush(Color.FromArgb(0xB0, 0x04, 0x0A, 0x12)) };
        _altitude = new TextBlock { Foreground = Brushes.White, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
        DockPanel.SetDock(_altitude, Dock.Right);
        status.Children.Add(_altitude);
        _pointer = new TextBlock { Foreground = Brushes.White, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 22, 0), Opacity = 0.9 };
        DockPanel.SetDock(_pointer, Dock.Right);
        status.Children.Add(_pointer);
        _credits = new TextBlock
        {
            Foreground = new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        status.Children.Add(_credits);
        root.Children.Add(status);

        Globe.PointerMoved += p => _pointer.Text = p is GeoPoint g ? Geo.FormatCoordinates(g) : "";
        Globe.ViewChanged += UpdateAltitude;
        Globe.ViewChanged += UpdateCredits;
        Globe.SelectionChanged += ShowCard;
        Globe.SizeChanged += (_, _) => UpdateAltitude();
        Loaded += (_, _) => { UpdateAltitude(); UpdateCredits(); Globe.Focus(); };
        Unloaded += (_, _) => StopTour();

        Content = root;
        ShowTab(_tab);
        ShowCard(Globe.Selected);
    }

    public PlaceUi.SearchField SearchBox { get; }

    private readonly Border _measureHost;
    public MeasurePanel? MeasureBox { get; private set; }

    /// <summary>Opens or closes the measuring box (click the globe to add points).</summary>
    public void ToggleMeasure()
    {
        if (MeasureBox != null)
        {
            MeasureBox.Detach();
            MeasureBox = null;
            _measureHost.Visibility = Visibility.Collapsed;
            return;
        }
        StopTour();
        MeasureBox = new MeasurePanel(Globe, null, compact: true);
        var close = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(6), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Content = Ui.Icon(Ic.Dismiss, 11), ToolTip = "Stop measuring" };
        close.Click += (_, _) => ToggleMeasure();
        var grid = new Grid();
        grid.Children.Add(new ScrollViewer { Content = MeasureBox, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        grid.Children.Add(close);
        _measureHost.Child = grid;
        _measureHost.Visibility = Visibility.Visible;
    }

    /// <summary>Finds this PC's location, shows the blue dot and flies there (shared by Earth and Maps).</summary>
    internal static async Task ShowMyLocation(GeoCanvas canvas, double radius)
    {
        Toaster.Show("Finding your location…");
        try
        {
            var fix = await MyLocation.LocateAsync();
            double r = fix.AccuracyMeters > 2000 ? Math.Min(radius, 120_000) : radius;
            canvas.FlyTo(fix.Point, Math.Max(canvas.Camera.Radius, r));
            Toaster.Show(MyLocation.Describe(fix));
        }
        catch (RoutingException ex) { Toaster.Show(ex.Message); }
    }

    /// <summary>"Tours" or "Places", for the self-test.</summary>
    public string Tab => _tab;
    public Tour? PlayingTour => _tour;
    public int TourStop => _stop;
    public bool CardShown => _cardHost.Visibility == Visibility.Visible;

    // ----- Panel tabs -----

    public void ShowTab(string tab)
    {
        _tab = tab;
        var list = new StackPanel();
        if (tab == "Tours")
        {
            list.Children.Add(Ui.Wrap("Guided flights around the globe. Pick one to fly from stop to stop.", muted: true, size: 12.5).Also(t => t.Margin = new Thickness(2, 0, 2, 8)));
            foreach (var tour in Library.Tours.Concat(SamplePlaces.Tours))
            {
                var row = new DockPanel();
                var badge = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 12, 0), Background = GeoPalette.B(tour.Color) };
                badge.Child = new TextBlock { Text = tour.Glyph, Style = Ui.S("Icon"), Foreground = Brushes.White, FontSize = 17, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(badge, Dock.Left);
                row.Children.Add(badge);
                row.Children.Add(Ui.Icon(Ic.Play, 13, "Brush.Accent").Also(i => { i.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(i, Dock.Right); }));
                var texts = new StackPanel();
                texts.Children.Add(Ui.Text(tour.Title, size: 13.5, weight: FontWeights.SemiBold));
                texts.Children.Add(Ui.Wrap($"{tour.Stops.Count} stops · {tour.Summary}", muted: true, size: 12));
                row.Children.Add(texts);
                var b = new Button { Style = Ui.S("BaseButton"), Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8, 8, 8, 8) };
                System.Windows.Automation.AutomationProperties.SetName(b, "Play " + tour.Title);
                var t = tour;
                b.Click += (_, _) => PlayTour(t);
                list.Children.Add(b);
            }
            list.Children.Add(DirectionsPanel.SmallButton(Ic.Add, "New tour", () => MainWindow.Instance?.GoTo("tours")).Also(b => { b.Margin = new Thickness(0, 8, 0, 0); b.HorizontalAlignment = HorizontalAlignment.Left; }));
        }
        else
        {
            foreach (var p in SamplePlaces.All)
            {
                var target = p;
                list.Children.Add(PlaceUi.PlaceRow(p, null, () => { StopTour(); Globe.FlyTo(target); }));
            }
        }
        _panelBody.Content = list;
    }

    // ----- Place card -----

    private void ShowCard(Place? p)
    {
        if (p == null) { _cardHost.Visibility = Visibility.Collapsed; return; }
        _card.Content = PlaceUi.PlaceCard(p, "Maps", () => MainWindow.Instance?.ShowOnMap(p), () => Globe.Selected = null);
        _cardHost.Visibility = Visibility.Visible;
    }

    // ----- Tours -----

    private Tour? _tour;
    private int _stop;
    private bool _paused;
    private System.Windows.Threading.DispatcherTimer? _dwell;

    public void PlayTour(Tour tour)
    {
        StopTour();
        _tour = tour;
        _stop = 0;
        _paused = false;
        _tourBar.Visibility = Visibility.Visible;
        _tourPlay.Content = Ui.Icon(Ic.Pause, 14);
        FlyToStop();
    }

    private void FlyToStop()
    {
        if (_tour == null) return;
        var place = _tour.Stops[_stop];
        _tourTitle.Text = _tour.Title;
        _tourStop.Text = $"Stop {_stop + 1} of {_tour.Stops.Count}: {place.Name}";
        _dwell?.Stop();
        Globe.FlyTo(place, () =>
        {
            if (_tour == null || _paused || SelfTest.IsRunning || Screenshots.IsRunning) return;
            _dwell = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            _dwell.Tick += (_, _) => { _dwell?.Stop(); if (_tour != null && !_paused) Step(1); };
            _dwell.Start();
        });
    }

    public void Step(int delta)
    {
        if (_tour == null) return;
        int next = _stop + delta;
        if (next >= _tour.Stops.Count) { Toaster.Show($"That's the end of \"{_tour.Title}\"."); StopTour(); return; }
        _stop = Math.Max(0, next);
        FlyToStop();
    }

    private void TogglePause()
    {
        if (_tour == null) return;
        _paused = !_paused;
        _tourPlay.Content = Ui.Icon(_paused ? Ic.Play : Ic.Pause, 14);
        _tourPlay.ToolTip = _paused ? "Play" : "Pause";
        if (_paused) { _dwell?.Stop(); Globe.StopFlight(); }
        else FlyToStop();
    }

    public void StopTour()
    {
        _dwell?.Stop();
        _tour = null;
        _tourBar.Visibility = Visibility.Collapsed;
    }

    // ----- Controls -----

    private void ResetView()
    {
        StopTour();
        Globe.Selected = null;
        var c = Globe.Camera.Center;
        Globe.FlyTo(new GeoPoint(c.Lon, 20), Math.Min(Globe.ActualWidth, Globe.ActualHeight) * 0.36);
    }

    private readonly Random _random = new();

    private void FeelingLucky()
    {
        StopTour();
        var choices = SamplePlaces.All.Where(p => p != Globe.Selected).ToList();
        var p = choices[_random.Next(choices.Count)];
        Globe.FlyTo(p);
        Toaster.Show($"Flying to {p.Name}.");
    }

    private void StyleMenu(Button anchor)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        foreach (var style in new[] { MapStyle.Satellite, MapStyle.Clouds, MapStyle.NightLights, MapStyle.Default, MapStyle.Terrain, MapStyle.Simple })
        {
            var item = new MenuItem { Header = TileLayers.Name(style), IsCheckable = true, IsChecked = style == Globe.WorldStyle };
            var st = style;
            item.Click += (_, _) => SetStyle(st);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        foreach (var item in LayerToggles(() => { Globe.InvalidateVisual(); UpdateCredits(); })) menu.Items.Add(item);
        var labels = new MenuItem { Header = "GlobeHawk's city and sea names", IsCheckable = true, IsChecked = Globe.ShowLabels };
        labels.Click += (_, _) => Globe.ShowLabels = !Globe.ShowLabels;
        menu.Items.Add(labels);
        menu.Items.Add(new Separator());
        var more = new MenuItem { Header = "Layers & imagery…" };
        more.Click += (_, _) => MainWindow.Instance?.GoTo("layers");
        menu.Items.Add(more);
        menu.IsOpen = true;
    }

    /// <summary>Earth's imagery style (saved for next time).</summary>
    public void SetStyle(MapStyle style)
    {
        Globe.WorldStyle = style;
        App.Settings.EarthStyle = style.ToString();
        App.Settings.Save();
        UpdateCredits();
    }

    /// <summary>The overlay switches shared by Earth's and Maps' menus. Ones that need a key open Layers &amp; imagery
    /// when there's no key yet.</summary>
    internal static IEnumerable<MenuItem> LayerToggles(Action changed)
    {
        var s = App.Settings;
        MenuItem Toggle(string header, bool on, Action<bool> set, string? keyName = null)
        {
            bool hasKey = keyName == null || s.Key(keyName) != null;
            var item = new MenuItem { Header = hasKey ? header : header + " (add a free key…)", IsCheckable = hasKey, IsChecked = hasKey && on };
            item.Click += (_, _) =>
            {
                if (!hasKey) { MainWindow.Instance?.GoTo("layers"); return; }
                set(!on);
                s.Save();
                changed();
            };
            return item;
        }
        yield return Toggle("Borders and roads (on satellite)", s.ShowBorders, v => s.ShowBorders = v);
        yield return Toggle("Place names (on satellite)", s.ShowPlaceNames, v => s.ShowPlaceNames = v);
        yield return Toggle("Live traffic", s.ShowTraffic, v => s.ShowTraffic = v, "TomTom");
        yield return Toggle("Wildfires", s.ShowFires, v => s.ShowFires = v, "FIRMS");
    }

    private void UpdateCredits()
    {
        string credits = Globe.Attribution;
        _credits.Text = credits.Length > 0 ? credits : "GlobeHawk's built-in world (works offline)";
    }

    private void UpdateAltitude()
    {
        if (Globe.ActualHeight > 0) _altitude.Text = "Camera " + Geo.FormatAltitude(Globe.Camera.AltitudeMeters(Globe.ActualHeight));
    }

    public bool HandleKeyDown(KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox) return false;
        if (e.Key == Key.R && Keyboard.Modifiers == ModifierKeys.None) { ResetView(); return true; }
        if (e.Key == Key.G && Keyboard.Modifiers == ModifierKeys.None) { Globe.ShowGrid = !Globe.ShowGrid; return true; }
        if (e.Key == Key.Escape && _tour != null) { StopTour(); return true; }
        return false;
    }

    // ----- Builders -----

    /// <summary>A floating panel over the globe.</summary>
    internal static Border Floating(UIElement child, double width)
    {
        var b = new Border { Style = Ui.S("Card"), Padding = new Thickness(12), Width = width, Child = child };
        b.Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 4, Opacity = 0.3 };
        return b;
    }

    /// <summary>A round floating map button.</summary>
    internal static Button MapButton(string glyph, string tip, Action<Button> click)
    {
        var b = new Button { Style = Ui.S("GhostButton"), Width = 40, Height = 40, Padding = new Thickness(0), Margin = new Thickness(6, 0, 0, 6), ToolTip = tip, Content = Ui.Icon(glyph, 17) };
        b.Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 2, Opacity = 0.25 };
        System.Windows.Automation.AutomationProperties.SetName(b, tip);
        b.Click += (_, _) => click(b);
        return b;
    }

    private static Button SmallButton(string glyph, string tip, Action click)
    {
        var b = new Button { Style = Ui.S("BaseButton"), Width = 36, Height = 36, Padding = new Thickness(0), ToolTip = tip, Content = Ui.Icon(glyph, 14) };
        System.Windows.Automation.AutomationProperties.SetName(b, tip);
        b.Click += (_, _) => click();
        return b;
    }
}

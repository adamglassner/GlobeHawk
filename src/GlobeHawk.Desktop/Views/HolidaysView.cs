using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GlobeHawk.Models;
using GlobeHawk.Services;

namespace GlobeHawk.Views;

/// <summary>
/// World holidays: every 2026 public holiday, religious holiday and observance for 242 countries and territories.
/// Search and filter (recognition, continent) the places on a world map or globe with real borders and in a list,
/// then click one for its flag, status, live local time in each of its time zones, facts and its holidays in three
/// sections (official, religious, observances), each color-coded by faith and opening to say what it celebrates, its
/// traditions and its history.
/// </summary>
public sealed class HolidaysView : UserControl
{
    /// <summary>Kept between visits so the map stays where you left it.</summary>
    private static readonly Camera SharedCamera = new() { Center = new GeoPoint(10, 20), Radius = 150 };
    private static bool _useGlobe;
    private static string? _lastSelected;

    private readonly CountryLayer _layer = new();
    public MapCanvas Map { get; }
    public GlobeCanvas Globe { get; }
    private readonly ContentControl _canvasHost = new() { Focusable = false };
    private readonly TextBox _search;
    private readonly WrapPanel _list = new();
    private readonly TextBlock _countLine;
    private readonly ContentControl _panel = new() { Focusable = false };
    private readonly ScrollViewer _panelScroll;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly List<(TimeZoneInfo Zone, TextBlock Time, TextBlock Day, Run Offset)> _clockRows = [];
    private TextBlock? _yourTime;

    private string _recognition = "all";
    private string _continent = "All";
    private string _query = "";

    public HolidayCountry? Selected { get; private set; }

    public HolidaysView()
    {
        _layer.IsShown = Matches;
        Map = new MapCanvas(SharedCamera) { Countries = _layer, Pins = [], ShowLabels = false, ShowScaleBar = false };
        Globe = new GlobeCanvas(SharedCamera) { Countries = _layer, Pins = [], ShowLabels = false, WorldStyle = MapStyle.Default };
        foreach (GeoCanvas c in new GeoCanvas[] { Map, Globe }) c.CountryClicked += country => Select(country, fly: false);

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition());
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(440) });

        // ===== Left: header, filters, map, list =====
        var left = new Grid { Margin = new Thickness(24, 20, 20, 18) };
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 240 });
        left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(210) });

        // Header
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var headerRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _search = new TextBox { Width = 300, Padding = new Thickness(34, 8, 10, 8), FontSize = 13.5 };
        System.Windows.Automation.AutomationProperties.SetName(_search, "Search by country name");
        var searchGrid = new Grid();
        searchGrid.Children.Add(_search);
        var hint = Ui.Text($"Search {HolidayData.Countries.Count} countries & territories…", muted: true);
        hint.IsHitTestVisible = false;
        hint.Margin = new Thickness(36, 0, 0, 0);
        hint.VerticalAlignment = VerticalAlignment.Center;
        searchGrid.Children.Add(hint);
        searchGrid.Children.Add(Ui.Icon(Ic.Search, 15, "Brush.TextMuted").Also(i => { i.HorizontalAlignment = HorizontalAlignment.Left; i.Margin = new Thickness(12, 0, 0, 0); i.IsHitTestVisible = false; }));
        _search.TextChanged += (_, _) =>
        {
            hint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _query = _search.Text.Trim().ToLowerInvariant();
            ApplyFilters();
        };
        _search.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { var first = HolidayData.Countries.FirstOrDefault(Matches); if (first != null) Select(first, fly: true); e.Handled = true; }
            if (e.Key == Key.Escape) { _search.Text = ""; e.Handled = true; }
        };
        headerRight.Children.Add(searchGrid);
        var viewToggle = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0) };
        foreach (var (label, globe) in new[] { ("Map", false), ("Globe", true) })
        {
            var rb = new RadioButton { Style = Ui.S("ChipRadio"), GroupName = "HolidayView" + GetHashCode(), IsChecked = globe == _useGlobe, Margin = new Thickness(0, 0, 6, 0) };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = globe ? Ic.Globe : Ic.Map, Style = Ui.S("Icon"), FontSize = 13, Margin = new Thickness(0, 0, 6, 0) });
            row.Children.Add(new TextBlock { Text = label });
            rb.Content = row;
            var g = globe;
            rb.Checked += (_, _) => ShowGlobe(g);
            System.Windows.Automation.AutomationProperties.SetName(rb, label);
            viewToggle.Children.Add(rb);
        }
        headerRight.Children.Add(viewToggle);
        DockPanel.SetDock(headerRight, Dock.Right);
        header.Children.Add(headerRight);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "World holidays", Style = Ui.S("PageTitle"), FontSize = 24 });
        titles.Children.Add(new TextBlock { Text = $"Every {HolidayData.Year} public holiday, religious holiday and observance, for every country and faith", Style = Ui.S("Muted"), Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        header.Children.Add(titles);
        left.Children.Add(header.At(0, 0));

        // Filters
        var filters = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        var pills = new WrapPanel();
        foreach (var (key, label) in new[] { ("all", "All places"), ("recognized", "Recognized"), ("unrecognized", "Unrecognized & territories") })
        {
            var rb = new RadioButton { Style = Ui.S("ChipRadio"), Content = label, GroupName = "Recognition" + GetHashCode(), IsChecked = key == _recognition };
            var k = key;
            rb.Checked += (_, _) => { _recognition = k; ApplyFilters(); };
            pills.Children.Add(rb);
        }
        pills.Children.Add(new Border { Width = 1, Height = 22, Margin = new Thickness(4, 0, 12, 8) }.Also(b => b.SetResourceReference(Border.BackgroundProperty, "Brush.Border")));
        foreach (var c in new[] { "All" }.Concat(HolidayData.Continents))
        {
            var rb = new RadioButton { Style = Ui.S("ChipRadio"), Content = c == "All" ? "All continents" : c, GroupName = "Continent" + GetHashCode(), IsChecked = c == _continent };
            var k = c;
            rb.Checked += (_, _) => { _continent = k; ApplyFilters(); };
            pills.Children.Add(rb);
        }
        filters.Children.Add(pills);
        _countLine = Ui.Text("", muted: true, size: 12.5);
        filters.Children.Add(_countLine);
        left.Children.Add(filters.At(0, 1));

        // Map card
        var mapGrid = new Grid { ClipToBounds = true };
        mapGrid.Children.Add(_canvasHost);
        var mapHint = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(12), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Opacity = 0.92, IsHitTestVisible = false };
        mapHint.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        mapHint.Child = Ui.Text("Click a country · drag to pan · scroll to zoom · double-click zooms in", muted: true, size: 12);
        mapGrid.Children.Add(mapHint);
        var zoom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 10, 10, 0) };
        zoom.Children.Add(ZoomButton("−", "Zoom out", () => Current.ZoomBy(1 / 1.55)));
        zoom.Children.Add(ZoomButton("Reset", "Reset zoom", ResetView));
        zoom.Children.Add(ZoomButton("+", "Zoom in", () => Current.ZoomBy(1.6)));
        mapGrid.Children.Add(zoom);
        var mapCard = new Border { Style = Ui.S("Card"), Padding = new Thickness(0), Child = mapGrid, Margin = new Thickness(0, 0, 0, 14), ClipToBounds = true };
        mapCard.SizeChanged += (_, _) => mapGrid.Clip = new RectangleGeometry(new Rect(0, 0, mapCard.ActualWidth, mapCard.ActualHeight), 14, 14);
        left.Children.Add(mapCard.At(0, 2));

        // Country list
        var listScroll = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Padding = new Thickness(10) };
        left.Children.Add(new Border { Style = Ui.S("Card"), Padding = new Thickness(0), Child = listScroll }.At(0, 3));
        root.Children.Add(left.At(0));

        // ===== Right: details panel =====
        var panelDock = new DockPanel();
        var notes = DataNotes();
        DockPanel.SetDock(notes, Dock.Bottom);
        panelDock.Children.Add(notes);
        _panelScroll = new ScrollViewer { Content = _panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Padding = new Thickness(22, 22, 22, 16) };
        panelDock.Children.Add(_panelScroll);
        var panelHost = new Border { BorderThickness = new Thickness(1, 0, 0, 0), Child = panelDock };
        panelHost.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        panelHost.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        root.Children.Add(panelHost.At(1));

        Content = root;
        ShowGlobe(_useGlobe);
        ApplyFilters();
        _panel.Content = EmptyPanel();

        _clock.Tick += (_, _) => TickClocks();
        EventHandler themeChanged = (_, _) => { if (Selected != null) Select(Selected, fly: false, keepScroll: true); };
        Loaded += (_, _) => { _clock.Start(); App.ThemeChanged += themeChanged; };
        Unloaded += (_, _) => { _clock.Stop(); App.ThemeChanged -= themeChanged; };

        var start = (_lastSelected != null ? HolidayData.Find(_lastSelected) : null) ?? HolidayData.Find("US");
        if (start != null) Select(start, fly: false);
    }

    /// <summary>The map or globe, whichever is showing.</summary>
    public GeoCanvas Current => _useGlobe ? Globe : Map;
    public bool ShowingGlobe => _useGlobe;

    public void ShowGlobe(bool globe)
    {
        _useGlobe = globe;
        _canvasHost.Content = globe ? Globe : Map;
        if (globe && SharedCamera.Radius < 200) SharedCamera.Set(SharedCamera.Center, 280);
        Current.InvalidateVisual();
    }

    private void ResetView()
    {
        if (_useGlobe) Globe.FlyTo(new GeoPoint(SharedCamera.Center.Lon, 20), Math.Min(Globe.ActualWidth, Globe.ActualHeight) * 0.42);
        else Map.FlyTo(new GeoPoint(10, 20), Math.Max(80, Map.ActualWidth / (2 * Math.PI)));
    }

    private static Button ZoomButton(string text, string tip, Action click)
    {
        var b = new Button { Style = Ui.S("GhostButton"), MinWidth = 36, Height = 34, Padding = new Thickness(text.Length > 1 ? 12 : 0, 0, text.Length > 1 ? 12 : 0, 0), Margin = new Thickness(6, 0, 0, 0), ToolTip = tip };
        b.Content = new TextBlock { Text = text, FontSize = text.Length > 1 ? 13 : 18, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
        b.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, ShadowDepth = 1, Opacity = 0.2 };
        System.Windows.Automation.AutomationProperties.SetName(b, tip);
        b.Click += (_, _) => click();
        return b;
    }

    // ===== Filters and the list =====

    public bool Matches(HolidayCountry c)
    {
        if (_recognition != "all" && c.Group != _recognition) return false;
        if (_continent != "All" && c.Continent != _continent) return false;
        if (_query.Length > 0 && !c.Name.ToLowerInvariant().Contains(_query)) return false;
        return true;
    }

    /// <summary>Sets the filters (self-test): recognition "all", "recognized" or "unrecognized"; a continent or "All"; search text.</summary>
    public void SetFilters(string recognition, string continent, string query)
    {
        _recognition = recognition;
        _continent = continent;
        _search.Text = query; // updates _query and the list
        ApplyFilters();
    }

    public int ShownCount { get; private set; }

    private void ApplyFilters()
    {
        var visible = HolidayData.Countries.Where(Matches).ToList();
        ShownCount = visible.Count;
        _countLine.Text = $"{visible.Count} of {HolidayData.Countries.Count} places shown — click one for its flag, facts, live local time & {HolidayData.Year} holidays";
        _list.Children.Clear();
        if (visible.Count == 0)
            _list.Children.Add(Ui.Wrap("No places match those filters. Try clearing the search or picking another continent.", muted: true).Also(t => t.Margin = new Thickness(8)));
        foreach (var c in visible) _list.Children.Add(ListButton(c));
        Current.InvalidateVisual();
    }

    private Button ListButton(HolidayCountry c)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Flag(c, 24, 18, 4).Also(f => f.Margin = new Thickness(0, 0, 9, 0)));
        row.Children.Add(new TextBlock { Text = c.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 150 });
        var b = new Button { Style = Ui.S("BaseButton"), Content = row, Width = 214, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 4, 4), Tag = c, ToolTip = c.Name };
        if (c == Selected) b.SetResourceReference(BackgroundProperty, "Brush.AccentSoft");
        System.Windows.Automation.AutomationProperties.SetName(b, c.Name);
        b.Click += (_, _) => Select(c, fly: true);
        return b;
    }

    // ===== Selecting a place =====

    /// <summary>Shows a place's details. <paramref name="fly"/> also moves the map or globe to it.</summary>
    public void Select(HolidayCountry c, bool fly, bool keepScroll = false)
    {
        Selected = c;
        _lastSelected = c.Key;
        _layer.Selected = c;
        foreach (var b in _list.Children.OfType<Button>())
        {
            if (b.Tag == c) b.SetResourceReference(BackgroundProperty, "Brush.AccentSoft");
            else b.ClearValue(BackgroundProperty);
        }
        double offset = _panelScroll.VerticalOffset;
        _panel.Content = Details(c);
        if (keepScroll) _panelScroll.ScrollToVerticalOffset(offset); else _panelScroll.ScrollToTop();
        if (fly) Current.FlyTo(c.Center, _useGlobe ? Math.Max(c.ViewRadius, 300) : c.ViewRadius);
        Current.InvalidateVisual();
        TickClocks();
    }

    private static FrameworkElement EmptyPanel()
    {
        var sp = new StackPanel { Margin = new Thickness(4, 10, 4, 0) };
        sp.Children.Add(new TextBlock { Text = "Pick a country", FontSize = 18, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8) }.Also(t => t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text")));
        sp.Children.Add(Ui.Wrap($"Click any country on the map, search above, or choose from the list. You'll get its flag, capital, population, languages, currency, recognition status, its live local time — and every observed public holiday in {HolidayData.Year}. Click any holiday to read what it celebrates, its traditions, and its history.", muted: true, lineHeight: 20));
        return sp;
    }

    private FrameworkElement Details(HolidayCountry c)
    {
        _openItem = null;
        _items.Clear();
        var sp = new StackPanel();
        bool dark = App.IsDark;

        // Flag hero
        var hero = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        var flag = Flag(c, 84, 63, 8);
        flag.Margin = new Thickness(0, 0, 16, 0);
        DockPanel.SetDock(flag, Dock.Left);
        hero.Children.Add(flag);
        var heroText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        heroText.Children.Add(new TextBlock { Text = c.Name, FontSize = 22, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap }
            .Also(t => { t.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont"); t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text"); }));
        var badges = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        badges.Children.Add(Badge(c.Status, accent: true));
        badges.Children.Add(Badge(c.Continent, accent: false));
        heroText.Children.Add(badges);
        hero.Children.Add(heroText);
        sp.Children.Add(hero);

        // Live local time
        sp.Children.Add(TimeBox(c));

        // Facts
        var facts = new Grid { Margin = new Thickness(0, 14, 0, 6) };
        facts.ColumnDefinitions.Add(new ColumnDefinition());
        facts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        facts.ColumnDefinitions.Add(new ColumnDefinition());
        (string, string)[] items =
        [
            ("Capital", c.Capital ?? "—"), ("Population", HolidayData.FormatPopulation(c.Population)),
            ("Region", c.Region ?? c.Continent), ("Continent", c.Continent),
            ("Languages", c.Languages.Count > 0 ? string.Join(", ", c.Languages) : "—"), ("Currency", c.Currency ?? "—"),
        ];
        for (int i = 0; i < items.Length; i++)
        {
            if (i % 2 == 0) facts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var box = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 10), Margin = new Thickness(0, 0, 0, 10) };
            box.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");
            var inner = new StackPanel();
            inner.Children.Add(Ui.Text(items[i].Item1.ToUpperInvariant(), muted: true, size: 10.5, weight: FontWeights.Bold));
            inner.Children.Add(Ui.Wrap(items[i].Item2, size: 13.5).Also(t => { t.FontWeight = FontWeights.SemiBold; t.Margin = new Thickness(0, 3, 0, 0); }));
            box.Child = inner;
            facts.Children.Add(box.At(i % 2 == 0 ? 0 : 2, i / 2));
        }
        sp.Children.Add(facts);

        // Holidays header
        var head = new DockPanel { Margin = new Thickness(0, 6, 0, 4) };
        head.Children.Add(Ui.Text($"{c.HolidayCount} days", muted: true, size: 13, weight: FontWeights.Bold).Also(t => { DockPanel.SetDock(t, Dock.Right); t.VerticalAlignment = VerticalAlignment.Bottom; }));
        head.Children.Add(new TextBlock { Text = $"Holidays & celebrations · {HolidayData.Year}", Style = Ui.S("CardTitle"), FontSize = 17 });
        sp.Children.Add(head);
        var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 0, 0, 10), LineHeight = 19 };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextMuted");
        hint.Inlines.Add(new Run("Three sections below — official days off, religious days off, and beloved observances that are "));
        hint.Inlines.Add(new Bold(new Run("not")));
        hint.Inlines.Add(new Run(" days off. "));
        hint.Inlines.Add(new Bold(new Run("Click any holiday")));
        hint.Inlines.Add(new Run(" for what it celebrates, its traditions, and its history."));
        sp.Children.Add(hint);

        var next = c.NextOfficial(DateOnly.FromDateTime(DateTime.Now));
        if (next != null)
        {
            var nb = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 6) };
            nb.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
            var t = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13.5 };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text");
            t.Inlines.Add(new Run("Next official holiday: "));
            t.Inlines.Add(new Bold(new Run(next.Name)));
            t.Inlines.Add(new Run(" — " + next.Date.ToString("dddd, MMMM d", HolidayData.English)));
            nb.Child = t;
            sp.Children.Add(nb);
        }

        if (c.HolidayCount == 0)
        {
            sp.Children.Add(Ui.Wrap($"No public holidays are listed for this place in the {HolidayData.Year} datasets — it is uninhabited or its holidays follow its administering country. Try its parent country (for example, Australia for its island territories).", muted: true, lineHeight: 19).Also(t => t.Margin = new Thickness(0, 10, 0, 0)));
        }
        else
        {
            sp.Children.Add(Section("Public holidays",
                $"Official public holidays — government-recognized days off work and school in {c.Name}. These are the national, civic and cultural days on the official {HolidayData.Year} calendar.",
                c.Public, c, dark, "No secular public holidays are listed for 2026 here — most official days off in this place are religious, in the next section."));
            sp.Children.Add(Section("Religious holidays",
                $"Official public holidays with a religious origin — faith celebrations that are also recognized days off in {c.Name}. Each one shows its religion's symbol and is color-coded by religion — Christian, Islam, Jewish, Hindu, Buddhist, Sikh, Jain, Shinto, Wicca & Pagan, Taoist & Chinese folk, Bahá'í, Zoroastrian, Rastafari, Indigenous, Confucian and Latter-day Saint traditions are all covered — see the color key under this text. Religious observances in the next section use the same symbols and colors.",
                c.Religious, c, dark, "No religious public holidays are listed for 2026 here — faith celebrations in this place appear as observances in the next section instead."));
            sp.Children.Add(Section("Other observances & celebrations",
                $"Widely celebrated in {c.Name} but NOT official public holidays — no day off, yet marked by the communities who keep them. This is where the wider faith calendar lives: Shinto festivals in Japan, Sikh gurpurabs, Hindu festivals, the Wiccan & Pagan Wheel of the Year (Imbolc, Beltane, Samhain, Yule…), Taoist & Chinese folk festivals, Bahá'í holy days, Zoroastrian Navroz, Rastafari holy days, Confucian and Indigenous observances — plus favorites like Easter Sunday, Valentine's Day and Halloween in the USA. Dates are for 2026; lunar calendars and local custom can shift some by a day.",
                c.Observances, c, dark, "No extra observances are listed for this place yet."));
        }
        return sp;
    }

    private static Border Badge(string text, bool accent)
    {
        var b = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0, 0, 6, 4) };
        b.SetResourceReference(Border.BackgroundProperty, accent ? "Brush.AccentSoft" : "Brush.SurfaceAlt");
        b.Child = new TextBlock { Text = text, FontSize = 11.5, FontWeight = FontWeights.Bold }.Also(t => t.SetResourceReference(TextBlock.ForegroundProperty, accent ? "Brush.Accent" : "Brush.TextMuted"));
        return b;
    }

    /// <summary>The flag image, or the place's code on a tile when there's no flag.</summary>
    private static FrameworkElement Flag(HolidayCountry c, double width, double height, double radius)
    {
        var border = new Border { Width = width, Height = height, CornerRadius = new CornerRadius(radius), ClipToBounds = true, BorderThickness = new Thickness(1) };
        border.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        if (c.FlagUri != null)
        {
            try
            {
                var img = new BitmapImage();
                img.BeginInit();
                img.UriSource = new Uri(c.FlagUri);
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.EndInit();
                border.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill };
                RenderOptions.SetBitmapScalingMode(border, BitmapScalingMode.HighQuality);
                return border;
            }
            catch { /* fall back to the code */ }
        }
        border.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        border.Child = new TextBlock
        {
            Text = c.Code is "—" ? "—" : c.Code, FontWeight = FontWeights.Bold, FontSize = Math.Max(9, height * 0.36),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        }.Also(t => t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Accent"));
        return border;
    }

    // ===== Local time =====

    private FrameworkElement TimeBox(HolidayCountry c)
    {
        _clockRows.Clear();
        var box = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 12, 14, 12) };
        box.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");
        var sp = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        head.Children.Add(new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 8, 0), Fill = GeoPalette.B("#22C55E"), VerticalAlignment = VerticalAlignment.Center });
        head.Children.Add(Ui.Text($"Local time now · {(c.Zones.Count > 1 ? c.Zones.Count + " time zones" : "time zone")}", muted: true, size: 12, weight: FontWeights.Bold));
        sp.Children.Add(head);
        if (c.Zones.Count == 0)
        {
            sp.Children.Add(Ui.Text("No standard time zone", size: 13.5, weight: FontWeights.SemiBold));
            sp.Children.Add(Ui.Wrap("This territory has no permanent population or official zone in the IANA database.", muted: true, size: 12));
        }
        foreach (var tz in c.Zones)
        {
            var row = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
            var right = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
            var time = new TextBlock { Text = "—", FontSize = 17, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Right };
            time.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text");
            time.SetValue(TextOptions.TextFormattingModeProperty, TextFormattingMode.Display);
            var day = Ui.Text("", muted: true, size: 11.5).Also(t => t.HorizontalAlignment = HorizontalAlignment.Right);
            right.Children.Add(time);
            right.Children.Add(day);
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(right);
            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            names.Children.Add(Ui.Text(ZoneLabel(tz), size: 13.5, weight: FontWeights.SemiBold));
            var sub = new TextBlock { FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextMuted");
            var offset = new Run("");
            sub.Inlines.Add(new Run(tz + " · "));
            sub.Inlines.Add(offset);
            names.Children.Add(sub);
            row.Children.Add(names);
            sp.Children.Add(row);
            var zone = FindZone(tz);
            if (zone != null) _clockRows.Add((zone, time, day, offset));
            else
            {
                time.Text = "—";
                day.Text = "Not available on this PC";
            }
        }
        _yourTime = Ui.Wrap("", muted: true, size: 11.5).Also(t => t.Margin = new Thickness(0, 8, 0, 0));
        sp.Children.Add(_yourTime);
        box.Child = sp;
        return box;
    }

    /// <summary>"America/Argentina/Buenos_Aires" → "Argentina / Buenos Aires"</summary>
    public static string ZoneLabel(string tz) => string.Join(" / ", tz.Split('/').Skip(1)).Replace('_', ' ');

    private static readonly Dictionary<string, string> ZoneAliases = new()
    {
        ["Europe/Kyiv"] = "Europe/Kiev", ["America/Nuuk"] = "America/Godthab", ["Asia/Yangon"] = "Asia/Rangoon",
        ["Pacific/Kanton"] = "Pacific/Enderbury", ["Asia/Ho_Chi_Minh"] = "Asia/Saigon", ["Asia/Kathmandu"] = "Asia/Katmandu",
        ["Asia/Kolkata"] = "Asia/Calcutta", ["Atlantic/Faroe"] = "Atlantic/Faeroe", ["Pacific/Chuuk"] = "Pacific/Truk",
        ["Pacific/Pohnpei"] = "Pacific/Ponape", ["America/Argentina/Buenos_Aires"] = "America/Buenos_Aires",
    };

    private static readonly Dictionary<string, TimeZoneInfo?> ZoneCache = new();

    /// <summary>Finds an IANA time zone on this PC (directly, through an older alias or through Windows' own zone).</summary>
    public static TimeZoneInfo? FindZone(string iana)
    {
        if (ZoneCache.TryGetValue(iana, out var cached)) return cached;
        TimeZoneInfo? zone = null;
        foreach (var id in new[] { iana, ZoneAliases.GetValueOrDefault(iana) })
        {
            if (id == null || zone != null) continue;
            try { zone = TimeZoneInfo.FindSystemTimeZoneById(id); } catch { }
            if (zone == null && TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out var win))
                try { zone = TimeZoneInfo.FindSystemTimeZoneById(win); } catch { }
        }
        ZoneCache[iana] = zone;
        return zone;
    }

    /// <summary>"GMT-5", "GMT+5:30", "GMT"</summary>
    public static string OffsetLabel(TimeSpan offset)
    {
        if (offset == TimeSpan.Zero) return "GMT";
        string sign = offset < TimeSpan.Zero ? "-" : "+";
        var a = offset.Duration();
        return "GMT" + sign + a.Hours + (a.Minutes != 0 ? ":" + a.Minutes.ToString("00") : "");
    }

    private void TickClocks()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var (zone, time, day, offset) in _clockRows)
        {
            var local = TimeZoneInfo.ConvertTime(now, zone);
            time.Text = local.ToString("h:mm:ss tt", HolidayData.English);
            day.Text = local.ToString("dddd, MMMM d, yyyy", HolidayData.English);
            offset.Text = OffsetLabel(local.Offset);
        }
        if (_yourTime != null)
        {
            var mine = DateTimeOffset.Now;
            string name = TimeZoneInfo.Local.Id;
            if (TimeZoneInfo.TryConvertWindowsIdToIanaId(name, out var iana)) name = iana;
            _yourTime.Text = $"Your time: {mine.ToString("h:mm:ss tt", HolidayData.English)} · {mine.ToString("dddd, MMMM d, yyyy", HolidayData.English)} ({name.Replace('_', ' ')})";
        }
    }

    // ===== Holiday sections =====

    private Border? _openItem;

    private FrameworkElement Section(string title, string description, IReadOnlyList<Holiday> items, HolidayCountry c, bool dark, string emptyMessage)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 18, 0, 0) };
        var head = new DockPanel();
        head.Children.Add(Ui.Text(items.Count == 1 ? "1 day" : $"{items.Count} days", muted: true, size: 13, weight: FontWeights.Bold).Also(t => { DockPanel.SetDock(t, Dock.Right); t.VerticalAlignment = VerticalAlignment.Bottom; }));
        head.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.Bold }.Also(t => t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text")));
        sp.Children.Add(head);
        sp.Children.Add(Ui.Wrap(description, muted: true, size: 12.5, lineHeight: 18).Also(t => t.Margin = new Thickness(0, 4, 0, 0)));
        if (items.Count == 0)
        {
            sp.Children.Add(Ui.Wrap(emptyMessage, muted: true, size: 13, lineHeight: 19).Also(t => t.Margin = new Thickness(0, 8, 0, 0)));
            return sp;
        }

        // Color key: each faith in this section once, in order of first appearance.
        var faiths = items.Where(h => h.Faith != null).Select(h => h.Faith!).Distinct().ToList();
        if (faiths.Count > 0)
        {
            var legend = new WrapPanel { Margin = new Thickness(0, 9, 0, 0) };
            legend.Children.Add(Ui.Text("Color key", muted: true, size: 11.5, weight: FontWeights.Bold).Also(t => { t.Margin = new Thickness(0, 0, 8, 6); t.VerticalAlignment = VerticalAlignment.Center; }));
            foreach (var f in faiths) legend.Children.Add(FaithBadge(f, dark).Also(b => b.Margin = new Thickness(0, 0, 6, 6)));
            sp.Children.Add(legend);
        }

        var list = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var h in items) list.Children.Add(HolidayItem(h, c, dark));
        sp.Children.Add(list);
        return sp;
    }

    private static readonly FontFamily SymbolFont = new("Segoe UI Symbol, Segoe UI Emoji, Nirmala UI, Microsoft YaHei UI, Segoe UI");

    private static Border FaithBadge(Faith f, bool dark)
    {
        var col = f.Colors(dark);
        var b = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 2, 9, 3), BorderThickness = new Thickness(1), Background = GeoPalette.B(col.Soft), BorderBrush = GeoPalette.B(col.Solid), VerticalAlignment = VerticalAlignment.Center };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock { Text = f.Symbol, FontFamily = SymbolFont, FontSize = 11.5, Foreground = GeoPalette.B(col.Ink), Margin = new Thickness(0, 0, 4, 0) });
        row.Children.Add(new TextBlock { Text = f.Label, FontSize = 11, FontWeight = FontWeights.Bold, Foreground = GeoPalette.B(col.Ink) });
        b.Child = row;
        return b;
    }

    private static Border FaithIcon(Faith f, bool dark, double size)
    {
        var col = f.Colors(dark);
        return new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = GeoPalette.B(col.Solid),
            Child = new TextBlock { Text = f.Symbol, FontFamily = SymbolFont, FontSize = size * 0.56, Foreground = GeoPalette.B(col.BadgeInk), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
    }

    /// <summary>A holiday row that opens (one at a time) to show its story.</summary>
    private Border HolidayItem(Holiday h, HolidayCountry c, bool dark)
    {
        // Faith holidays get a stripe in their faith's color down the left side.
        var item = new Border { CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 0, 8), BorderThickness = new Thickness(h.Faith != null ? 4 : 0, 0, 0, 0) };
        item.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");
        if (h.Faith != null) item.BorderBrush = GeoPalette.B(h.Faith.Colors(dark).Solid);
        _items.Add((h, item));
        var stack = new StackPanel();

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var chip = new Border { Width = 46, CornerRadius = new CornerRadius(10), Padding = new Thickness(0, 5, 0, 6), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top };
        chip.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        var chipText = new StackPanel();
        chipText.Children.Add(new TextBlock { Text = h.Date.Day.ToString(), FontSize = 18, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center }.Also(t => t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Accent")));
        chipText.Children.Add(new TextBlock { Text = h.Date.ToString("MMM", HolidayData.English), FontSize = 11, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center }.Also(t => t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Accent")));
        chip.Child = chipText;
        grid.Children.Add(chip.At(0));

        var text = new StackPanel();
        var nameRow = new WrapPanel();
        if (h.Faith != null) nameRow.Children.Add(FaithIcon(h.Faith, dark, 24).Also(i => i.Margin = new Thickness(0, 0, 7, 3)));
        nameRow.Children.Add(new TextBlock { Text = h.Name, FontSize = 14.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 3) }
            .Also(t => t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text")));
        if (h.Faith != null) nameRow.Children.Add(FaithBadge(h.Faith, dark).Also(b => b.Margin = new Thickness(0, 0, 6, 3)));
        if (h.IsObservance)
        {
            var obs = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(0, 0, 0, 3), VerticalAlignment = VerticalAlignment.Center };
            obs.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
            obs.Child = Ui.Text("Observance", muted: true, size: 11, weight: FontWeights.Bold);
            nameRow.Children.Add(obs);
        }
        text.Children.Add(nameRow);
        if (h.LocalName != null) text.Children.Add(Ui.Wrap(h.LocalName, muted: true, size: 12.5).Also(t => t.FontStyle = FontStyles.Italic));
        text.Children.Add(Ui.Text(h.LongDate, muted: true, size: 12));
        var tapHint = Ui.Text("Click for its story ▾", size: 11.5, weight: FontWeights.SemiBold, brushKey: "Brush.Accent").Also(t => t.Margin = new Thickness(0, 3, 0, 0));
        text.Children.Add(tapHint);
        grid.Children.Add(text.At(1));

        var chevron = Ui.Icon(Ic.ChevronDown, 12, "Brush.TextMuted").Also(i => { i.VerticalAlignment = VerticalAlignment.Top; i.Margin = new Thickness(8, 6, 0, 0); });
        grid.Children.Add(chevron.At(2));

        var button = new Button { Style = Ui.S("BaseButton"), Content = grid, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 10, 12, 10) };
        System.Windows.Automation.AutomationProperties.SetName(button, $"{h.Name}, {h.LongDate}");
        stack.Children.Add(button);

        var detail = new ContentControl { Visibility = Visibility.Collapsed, Focusable = false, Margin = new Thickness(14, 0, 14, 14) };
        stack.Children.Add(detail);
        item.Child = stack;
        item.Tag = (Action<bool>)(open =>
        {
            if (open && detail.Content == null) detail.Content = Story(h, c, dark);
            detail.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            chevron.Text = open ? Ic.ChevronUp : Ic.ChevronDown;
            tapHint.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
            if (open) item.SetResourceReference(Border.BackgroundProperty, "Brush.Surface"); else item.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");
        });
        button.Click += (_, _) => Toggle(item);
        return item;
    }

    private void Toggle(Border item)
    {
        bool open = _openItem != item;
        if (_openItem?.Tag is Action<bool> close) close(false);
        _openItem = null;
        if (open && item.Tag is Action<bool> show) { show(true); _openItem = item; }
    }

    private readonly List<(Holiday Holiday, Border Item)> _items = [];

    /// <summary>Opens (or closes, if it's open) the first holiday with this name, like clicking it. Returns false if
    /// it isn't in the panel.</summary>
    public bool ToggleHoliday(string name)
    {
        foreach (var (h, item) in _items)
            if (h.Name == name)
            {
                Toggle(item);
                return true;
            }
        return false;
    }

    public bool HolidayOpen => _openItem != null;
    /// <summary>How many holiday rows the panel shows (self-test).</summary>
    public int HolidayRows => _items.Count;

    private static FrameworkElement Story(Holiday h, HolidayCountry c, bool dark)
    {
        var sp = new StackPanel();
        var e = h.Explainer;
        var type = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 4, 10, 5), HorizontalAlignment = HorizontalAlignment.Left, BorderThickness = new Thickness(1) };
        if (h.Faith != null)
        {
            var col = h.Faith.Colors(dark);
            type.Background = GeoPalette.B(col.Soft);
            type.BorderBrush = GeoPalette.B(col.Solid);
            type.Child = new TextBlock { Text = h.Faith.Symbol + " " + (e.Type.Length > 0 ? e.Type : "Observance"), FontFamily = SymbolFont, FontSize = 12, FontWeight = FontWeights.Bold, Foreground = GeoPalette.B(col.Ink), TextWrapping = TextWrapping.Wrap };
        }
        else
        {
            type.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
            type.SetResourceReference(Border.BorderBrushProperty, "Brush.AccentSoft");
            type.Child = new TextBlock { Text = e.Type.Length > 0 ? e.Type : "Observance", FontSize = 12, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap }.Also(t => t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Accent"));
        }
        sp.Children.Add(type);

        if (h.Faith != null)
        {
            var col = h.Faith.Colors(dark);
            var rel = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(10), Margin = new Thickness(0, 12, 0, 0), Background = GeoPalette.B(col.Soft) };
            var row = new DockPanel();
            row.Children.Add(FaithIcon(h.Faith, dark, 32).Also(i => { i.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(i, Dock.Left); }));
            row.Children.Add(new TextBlock
            {
                Text = $"Religion: {h.Faith.Label} — this holiday is color-coded {h.Faith.Label} everywhere it appears in the list.",
                TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.Bold, FontSize = 13, Foreground = GeoPalette.B(col.Ink), VerticalAlignment = VerticalAlignment.Center,
            });
            rel.Child = row;
            sp.Children.Add(rel);
        }
        if (h.IsObservance)
        {
            var note = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 9, 10, 9), Margin = new Thickness(0, 12, 0, 0) };
            note.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");
            var row = new DockPanel();
            row.Children.Add(Ui.Icon(Ic.Pin, 14, "Brush.Accent").Also(i => { i.Margin = new Thickness(0, 1, 8, 0); i.VerticalAlignment = VerticalAlignment.Top; DockPanel.SetDock(i, Dock.Left); }));
            row.Children.Add(Ui.Wrap($"Not an official public holiday in {c.Name} — people celebrate it, but it is not a day off work or school.", size: 13).Also(t => t.FontWeight = FontWeights.SemiBold));
            note.Child = row;
            sp.Children.Add(note);
        }
        void Part(string title, string body)
        {
            if (body.Length == 0) return;
            sp.Children.Add(Ui.Text(title, size: 13.5, weight: FontWeights.Bold).Also(t => t.Margin = new Thickness(0, 14, 0, 3)));
            sp.Children.Add(Ui.Wrap(body, size: 13, lineHeight: 19));
        }
        Part("What it celebrates", e.About);
        Part("Traditions", e.Traditions);
        Part("History & meaning", e.History);
        sp.Children.Add(Ui.Wrap($"Observed in {c.Name} · {h.LongDate}" + (h.LocalName != null ? $" · Local name: {h.LocalName}" : ""), muted: true, size: 12).Also(t => t.Margin = new Thickness(0, 12, 0, 0)));
        return sp;
    }

    // ===== Data notes =====

    private static FrameworkElement DataNotes()
    {
        var border = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(22, 8, 22, 10) };
        border.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        var sp = new StackPanel();
        var notes = Ui.Wrap(HolidayData.Notes, muted: true, size: 11.5, lineHeight: 17);
        var notesScroll = new ScrollViewer { MaxHeight = 200, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 4, 0, 2), Focusable = false, Content = notes, Visibility = Visibility.Collapsed };
        var toggle = new Button { Style = Ui.S("LinkButton"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(0), FontSize = 12, Content = "About this data ▾" };
        toggle.Click += (_, _) =>
        {
            bool show = notesScroll.Visibility != Visibility.Visible;
            notesScroll.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            toggle.Content = show ? "About this data ▴" : "About this data ▾";
        };
        sp.Children.Add(toggle);
        sp.Children.Add(notesScroll);
        var credit = new TextBlock { FontSize = 11.5, Margin = new Thickness(0, 4, 0, 0) };
        var link = new Hyperlink(new Run("© OpenStreetMap contributors")) { NavigateUri = new Uri("https://www.openstreetmap.org/copyright") };
        link.SetResourceReference(TextElement.ForegroundProperty, "Brush.Accent");
        link.RequestNavigate += (_, e) =>
        {
            try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); } catch { Toaster.Show("Couldn't open the browser."); }
            e.Handled = true;
        };
        credit.Inlines.Add(link);
        credit.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextMuted");
        sp.Children.Add(credit);
        border.Child = sp;
        return border;
    }

    public bool HandleKeyDown(KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox) return false;
        if (e.Key == Key.Escape && _openItem != null) { Toggle(_openItem); return true; }
        if (e.Key == Key.G && Keyboard.Modifiers == ModifierKeys.None) { ShowGlobe(!_useGlobe); return true; }
        return false;
    }

    /// <summary>The live clock rows for the selected place (self-test).</summary>
    public int ClockCount => _clockRows.Count;
    public string? FirstClockText => _clockRows.Count > 0 ? _clockRows[0].Time.Text : null;
}

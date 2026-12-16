using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using GlobeHawk.Models;
using GlobeHawk.Services;

namespace GlobeHawk.Views;

/// <summary>Home: greeting with a slowly turning globe and quick actions, the sample tours, saved lists, what's in this
/// preview and what's coming next.</summary>
public sealed class HomeView : UserControl
{
    public GlobeCanvas HeroGlobe { get; }

    public HomeView()
    {
        HeroGlobe = new GlobeCanvas(new Camera { Center = new GeoPoint(-60, 22), Radius = 92 })
        {
            Width = 210, Height = 210, ShowSpace = false, ShowLabels = false, ShowLabeledPlaces = false, IsHitTestVisible = false, Pins = [], AutoSpin = 6,
        };

        var root = new StackPanel();
        root.Children.Add(Hero());

        root.Children.Add(SectionHeader("Tours", "Open Earth", () => MainWindow.Instance?.GoTo("earth")));
        var tours = new UniformGrid { Columns = SamplePlaces.Tours.Count, Margin = new Thickness(0, 0, -14, 22) };
        foreach (var t in SamplePlaces.Tours) tours.Children.Add(TourCard(t).Also(c => c.Margin = new Thickness(0, 0, 14, 0)));
        root.Children.Add(tours);

        var mid = new Grid { Margin = new Thickness(0, 0, 0, 18) };
        mid.ColumnDefinitions.Add(new ColumnDefinition());
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        mid.ColumnDefinitions.Add(new ColumnDefinition());
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        mid.ColumnDefinitions.Add(new ColumnDefinition());
        mid.Children.Add(SavedCard().At(0));
        mid.Children.Add(WorksCard().At(2));
        mid.Children.Add(NextCard().At(4));
        root.Children.Add(mid);
        Content = root;
    }

    private FrameworkElement Hero()
    {
        var hero = new Border { CornerRadius = new CornerRadius(18), Padding = new Thickness(30, 18, 30, 18), Margin = new Thickness(0, 0, 0, 26), ClipToBounds = true };
        hero.SetResourceReference(Border.BackgroundProperty, "Brush.Hero");
        var dock = new DockPanel();

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(HeroAction(Ic.Globe, "Earth", () => MainWindow.Instance?.GoTo("earth")));
        actions.Children.Add(HeroAction(Ic.Map, "Maps", () => MainWindow.Instance?.GoTo("maps")));
        actions.Children.Add(HeroAction(Ic.CalendarStar, "World holidays", () => MainWindow.Instance?.GoTo("holidays")));
        actions.Children.Add(HeroAction(Ic.Sparkle, "I'm feeling lucky", () =>
        {
            var p = SamplePlaces.All[new Random().Next(SamplePlaces.All.Count)];
            MainWindow.Instance?.ShowOnEarth(p);
            Toaster.Show($"Flying to {p.Name}.");
        }));
        DockPanel.SetDock(actions, Dock.Right);
        dock.Children.Add(actions);

        DockPanel.SetDock(HeroGlobe, Dock.Left);
        HeroGlobe.Margin = new Thickness(-20, -10, 18, -10);
        dock.Children.Add(HeroGlobe);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        int hour = DateTime.Now.Hour;
        string greeting = hour < 12 ? "Good morning" : hour < 17 ? "Good afternoon" : "Good evening";
        var title = new TextBlock { Text = greeting, FontSize = 30, FontWeight = FontWeights.Bold };
        title.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
        title.SetResourceReference(TextBlock.ForegroundProperty, "Brush.HeroText");
        text.Children.Add(title);
        text.Children.Add(Ui.Text($"{DateTime.Now:dddd, MMMM d}", size: 14, brushKey: "Brush.HeroMuted").Also(t => t.Margin = new Thickness(0, 6, 0, 0)));
        text.Children.Add(Ui.Wrap($"Where to today? {SamplePlaces.All.Count} sample places, {SamplePlaces.Tours.Count} tours and {WorldData.Cities.Count} cities to explore.", size: 13)
            .Also(t => { t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.HeroMuted"); t.Margin = new Thickness(0, 3, 0, 0); }));
        dock.Children.Add(text);
        hero.Child = dock;
        return hero;
    }

    private static Button HeroAction(string glyph, string label, Action click)
    {
        var b = new Button { Style = Ui.S("BaseButton"), Width = 104, Padding = new Thickness(8, 12, 8, 10), Margin = new Thickness(8, 0, 0, 0) };
        b.SetResourceReference(BackgroundProperty, "Brush.SidebarCard");
        var sp = new StackPanel();
        sp.Children.Add(Ui.Icon(glyph, 22, "Brush.Highlight").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center));
        sp.Children.Add(Ui.Wrap(label, size: 12.5).Also(t => { t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.HeroText"); t.TextAlignment = TextAlignment.Center; t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 7, 0, 0); }));
        b.Content = sp;
        b.Click += (_, _) => click();
        System.Windows.Automation.AutomationProperties.SetName(b, label);
        return b;
    }

    private static DockPanel SectionHeader(string title, string? link, Action? onLink)
    {
        var dock = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        if (link != null)
        {
            var b = new Button { Style = Ui.S("LinkButton"), Content = link };
            b.Click += (_, _) => onLink?.Invoke();
            DockPanel.SetDock(b, Dock.Right);
            dock.Children.Add(b);
        }
        dock.Children.Add(new TextBlock { Text = title, Style = Ui.S("CardTitle"), VerticalAlignment = VerticalAlignment.Center });
        return dock;
    }

    private static Button TourCard(Tour t)
    {
        var sp = new StackPanel();
        var banner = new Grid { Height = 96 };
        var color = GeoPalette.C(t.Color);
        banner.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(13, 13, 0, 0),
            Background = new LinearGradientBrush(color, Color.FromRgb((byte)(color.R * 0.4), (byte)(color.G * 0.4), (byte)(color.B * 0.5)), 30),
        });
        banner.Children.Add(new TextBlock { Text = t.Glyph, Style = Ui.S("Icon"), FontSize = 34, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 0, 0) });
        var play = new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(19), Background = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
        play.Child = new TextBlock { Text = Ic.Play, Style = Ui.S("Icon"), FontSize = 16, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        banner.Children.Add(play);
        sp.Children.Add(banner);
        var body = new StackPanel { Margin = new Thickness(16, 12, 16, 14) };
        body.Children.Add(Ui.Text(t.Title, size: 14.5, weight: FontWeights.SemiBold));
        body.Children.Add(Ui.Wrap(t.Summary, muted: true, size: 12.5).Also(x => { x.Margin = new Thickness(0, 4, 0, 6); x.Height = 36; }));
        body.Children.Add(Ui.Text($"{t.Stops.Count} stops · {string.Join(", ", t.Stops.Take(3).Select(s => s.Name))}…", muted: true, size: 11.5));
        sp.Children.Add(body);
        var card = new Border { Style = Ui.S("Card"), Padding = new Thickness(0), Child = sp };
        var b = new Button { Style = Ui.S("CardButton"), Content = card };
        System.Windows.Automation.AutomationProperties.SetName(b, "Play " + t.Title);
        b.Click += (_, _) => MainWindow.Instance?.PlayOnEarth(t);
        return b;
    }

    private static Button Row(string glyph, string title, string subtitle, string right, Action click, string? color = null)
    {
        var b = new Button { Style = Ui.S("BaseButton"), HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(-10, 0, -10, 0) };
        var row = new DockPanel();
        var icon = Ui.Icon(glyph, 16, color == null ? "Brush.Accent" : null);
        if (color != null) icon.Foreground = GeoPalette.B(color);
        icon.Margin = new Thickness(0, 0, 11, 0);
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        row.Children.Add(Ui.Text(right, muted: true, size: 12).Also(x => { x.Margin = new Thickness(10, 0, 0, 0); DockPanel.SetDock(x, Dock.Right); }));
        var texts = new StackPanel();
        texts.Children.Add(Ui.Text(title, size: 13.5));
        texts.Children.Add(Ui.Text(subtitle, muted: true, size: 11.5));
        row.Children.Add(texts);
        b.Content = row;
        b.Click += (_, _) => click();
        System.Windows.Automation.AutomationProperties.SetName(b, title);
        return b;
    }

    private static FrameworkElement SavedCard()
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.Bookmark, "Saved", null, new Button { Style = Ui.S("LinkButton"), Content = "All" }
            .Also(b => b.Click += (_, _) => MainWindow.Instance?.GoTo("saved"))));
        foreach (var l in Library.Lists)
        {
            var target = l;
            sp.Children.Add(Row(l.Glyph, l.Name, l.Note, $"{l.Places.Count}", () => MainWindow.Instance?.ShowListOnMap(target), l.Color));
        }
        return Ui.Card(sp);
    }

    private static FrameworkElement WorksCard()
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.Check, "Get around"));
        if (Library.Home is { } home)
            sp.Children.Add(Row(Ic.Home, "Directions home", home.Address.Length > 0 ? home.Address : "Your home", "", () => MainWindow.Instance?.DirectionsTo(home.AsPlace())));
        sp.Children.Add(Row(Ic.Directions, "Directions", "Drive, walk, bike or fly, with every turn", "", () => MainWindow.Instance?.GoTo("directions")));
        sp.Children.Add(Row(Ic.Food, "Explore nearby", "Restaurants, coffee, gas, EV charging and more", "", () => MainWindow.Instance?.GoTo("nearby")));
        sp.Children.Add(Row(Ic.StreetView, "Street View", "Street-level and nearby photos", "", () => MainWindow.Instance?.StreetViewAt(MainWindow.Instance.Camera.Center)));
        sp.Children.Add(Row(Ic.Ruler, "Measure & draw", "Distance, area and elevation", "", () => MainWindow.Instance?.GoTo("measure")));
        sp.Children.Add(Row(Ic.Search, "Search", "Any address, business or place", "", () => MainWindow.Instance?.FocusSearch()));
        sp.Children.Add(Row(Ic.CalendarStar, "World holidays", "Every 2026 holiday for 242 places and every faith", "", () => MainWindow.Instance?.GoTo("holidays")));
        return Ui.Card(sp);
    }

    private static FrameworkElement NextCard()
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.Folder, "Yours"));
        sp.Children.Add(Row(Ic.Tag, "Labeled places", Library.Labels.Count == 0 ? "Set Home, Work and your own names" : string.Join(", ", Library.SortedLabels.Select(l => l.Label).Take(4)), $"{Library.Labels.Count}", () => MainWindow.Instance?.GoTo("saved")));
        sp.Children.Add(Row(Ic.Folder, "Projects", "Placemarks, paths and shapes; KML, KMZ, GPX", $"{Library.Projects.Count}", () => MainWindow.Instance?.GoTo("projects")));
        sp.Children.Add(Row(Ic.Tour, "Tours", "Guided tours and your own", $"{Library.Tours.Count + SamplePlaces.Tours.Count}", () => MainWindow.Instance?.GoTo("tours")));
        sp.Children.Add(Row(Ic.Timeline, "Timeline", "Where you've been, private to this PC", $"{Library.Visits.Count}", () => MainWindow.Instance?.GoTo("timeline")));
        sp.Children.Add(Row(Ic.Offline, "Offline maps", "Use GlobeHawk without the internet", "", () => MainWindow.Instance?.GoTo("offline")));
        sp.Children.Add(Row(Ic.Layers, "Layers & imagery", "Streets, satellite, clouds, terrain and more", "", () => MainWindow.Instance?.GoTo("layers")));
        return Ui.Card(sp);
    }
}

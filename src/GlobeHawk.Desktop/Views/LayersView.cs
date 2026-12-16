using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using GlobeHawk.Models;
using GlobeHawk.Services;

namespace GlobeHawk.Views;

/// <summary>Layers &amp; imagery: pick the look of Earth and Maps, switch overlays on and off, paste optional free
/// keys for extra layers, and see or clear the downloaded map cache.</summary>
public sealed class LayersView : UserControl
{
    private static readonly MapStyle[] Styles =
        [MapStyle.Satellite, MapStyle.Default, MapStyle.Terrain, MapStyle.Transit, MapStyle.Biking, MapStyle.Clouds, MapStyle.NightLights, MapStyle.Simple];

    private readonly StackPanel _root = new();
    private TextBlock? _cacheText;

    public LayersView()
    {
        Content = _root;
        Build();
    }

    private static AppSettings S => App.Settings;

    public void Build()
    {
        _root.Children.Clear();

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 22) };
        var tile = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 16, 0) };
        tile.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        tile.Child = Ui.Icon(Ic.Layers, 24, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center);
        header.Children.Add(tile);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "Layers & imagery", Style = Ui.S("PageTitle") });
        titles.Children.Add(new TextBlock { Text = "Choose how Earth and Maps look, what's drawn on top, and add free keys for extra layers.", Style = Ui.S("Muted"), FontSize = 14, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
        header.Children.Add(titles);
        _root.Children.Add(header);

        // ----- Styles -----
        _root.Children.Add(new TextBlock { Text = "MAP STYLES", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 0, 0, 10) });
        var grid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, -14, 12) };
        foreach (var style in Styles) grid.Children.Add(StyleCard(style).Also(c => c.Margin = new Thickness(0, 0, 14, 14)));
        _root.Children.Add(grid);

        // ----- Overlays -----
        _root.Children.Add(new TextBlock { Text = "ON TOP OF THE MAP", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 4, 0, 10) });
        var overlays = new StackPanel();
        overlays.Children.Add(Toggle("Borders and roads", "Country and state borders, coastlines and major roads over satellite, clouds and night lights.", S.ShowBorders, v => S.ShowBorders = v));
        overlays.Children.Add(Toggle("Place names", "Country, city and sea names over satellite, clouds and night lights.", S.ShowPlaceNames, v => S.ShowPlaceNames = v));
        overlays.Children.Add(Toggle("Live traffic", "Traffic speeds on roads, updated every few minutes. Needs a free TomTom key.", S.ShowTraffic, v => S.ShowTraffic = v, "TomTom"));
        overlays.Children.Add(Toggle("Wildfires", "Fires and hot spots seen by NASA satellites in the last day. Needs a free NASA FIRMS map key.", S.ShowFires, v => S.ShowFires = v, "FIRMS"));
        overlays.Children.Add(Toggle("Latitude and longitude grid (Earth)", "Lines every 15° on the globe.", S.ShowGrid, v => S.ShowGrid = v));
        _root.Children.Add(Ui.Card(overlays).Also(c => c.Margin = new Thickness(0, 0, 0, 22)));

        // ----- Keys -----
        _root.Children.Add(new TextBlock { Text = "OPTIONAL FREE KEYS", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 0, 0, 6) });
        _root.Children.Add(Ui.Wrap("Everything else works without an account. These services give a free key for personal use; paste one in to switch its layer on. Keys stay on this PC.", muted: true, size: 12.5).Also(t => t.Margin = new Thickness(0, 0, 0, 10)));
        var keys = new StackPanel();
        foreach (var (name, unlocks, signUp) in TileSources.Keys) keys.Children.Add(KeyRow(name, unlocks, signUp));
        _root.Children.Add(Ui.Card(keys).Also(c => c.Margin = new Thickness(0, 0, 0, 22)));

        // ----- Cache -----
        _root.Children.Add(new TextBlock { Text = "DOWNLOADED MAPS", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 0, 0, 10) });
        var cache = new DockPanel();
        var clear = new Button { Style = Ui.S("GhostButton"), Content = "Clear downloaded maps", VerticalAlignment = VerticalAlignment.Center };
        clear.Click += (_, _) =>
        {
            TileService.ClearMemory();
            TileService.ClearDisk();
            UpdateCache();
            Toaster.Show("Downloaded maps cleared. They'll download again as you look around.");
        };
        DockPanel.SetDock(clear, Dock.Right);
        cache.Children.Add(clear);
        var info = new StackPanel();
        _cacheText = Ui.Text("", size: 13.5, weight: FontWeights.SemiBold);
        info.Children.Add(_cacheText);
        info.Children.Add(Ui.Wrap("Maps you look at are kept on this PC so they open faster and still show without the internet. Streets refresh every week; clouds every day.", muted: true, size: 12.5).Also(t => t.Margin = new Thickness(0, 4, 16, 0)));
        cache.Children.Add(info);
        _root.Children.Add(Ui.Card(cache).Also(c => c.Margin = new Thickness(0, 0, 0, 18)));
        UpdateCache();

        _root.Children.Add(Ui.Wrap("Map data © OpenStreetMap contributors. Imagery courtesy of NASA GIBS / EOSDIS. Terrain © OpenTopoMap (CC-BY-SA). Transit © ÖPNVKarte / memomaps. Biking © CyclOSM.", muted: true, size: 11.5));
    }

    public string CacheText => _cacheText?.Text ?? "";

    private void UpdateCache()
    {
        if (_cacheText == null) return;
        long bytes = TileService.CacheSize();
        string size = bytes < 1024 * 1024 ? $"{bytes / 1024.0:0} KB" : bytes < 1024L * 1024 * 1024 ? $"{bytes / 1024.0 / 1024:0.0} MB" : $"{bytes / 1024.0 / 1024 / 1024:0.00} GB";
        _cacheText.Text = $"{size} of maps on this PC · {TileService.Downloads:N0} downloaded this session";
    }

    private FrameworkElement StyleCard(MapStyle style)
    {
        var source = TileLayers.BaseFor(style);
        bool onEarth = S.EarthStyle == style.ToString(), onMaps = S.MapStyle == style.ToString();
        var sp = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        if (onEarth || onMaps)
        {
            var using_ = Ui.Chip(onEarth && onMaps ? "On Earth and Maps" : onEarth ? "On Earth" : "On Maps");
            DockPanel.SetDock(using_, Dock.Right);
            head.Children.Add(using_);
        }
        head.Children.Add(new TextBlock { Text = TileLayers.Name(style), Style = Ui.S("CardTitle") });
        sp.Children.Add(head);
        string about = source?.Description ?? "GlobeHawk's own simple world. Works with no internet at all.";
        sp.Children.Add(Ui.Wrap(about, muted: true, size: 12.5).Also(t => t.MinHeight = 36));
        if (style == MapStyle.Satellite && S.Key("MapTiler") == null)
            sp.Children.Add(Ui.Text("Add a free MapTiler key below for street-level detail.", size: 12, brushKey: "Brush.Accent").Also(t => { t.TextWrapping = TextWrapping.Wrap; t.Margin = new Thickness(0, 4, 0, 0); }));
        if (source?.Daily == true)
            sp.Children.Add(Ui.Text($"Imagery from {TileSource.ImageryDate}", muted: true, size: 12).Also(t => t.Margin = new Thickness(0, 4, 0, 0)));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        var earth = new Button { Style = Ui.S(onEarth ? "PrimaryButton" : "GhostButton"), Content = "Use on Earth", Margin = new Thickness(0, 0, 8, 0) };
        earth.Click += (_, _) => { S.EarthStyle = style.ToString(); S.Save(); Build(); Toaster.Show($"Earth now shows {TileLayers.Name(style)}."); };
        buttons.Children.Add(earth);
        var maps = new Button { Style = Ui.S(onMaps ? "PrimaryButton" : "GhostButton"), Content = "Use on Maps" };
        maps.Click += (_, _) => { S.MapStyle = style.ToString(); S.Save(); Build(); Toaster.Show($"Maps now shows {TileLayers.Name(style)}."); };
        buttons.Children.Add(maps);
        sp.Children.Add(buttons);
        return Ui.Card(sp);
    }

    private FrameworkElement Toggle(string title, string about, bool on, Action<bool> set, string? keyName = null)
    {
        bool hasKey = keyName == null || S.Key(keyName) != null;
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
        var box = new CheckBox { IsChecked = on && hasKey, IsEnabled = hasKey, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(box, title);
        box.Click += (_, _) => { set(box.IsChecked == true); S.Save(); };
        DockPanel.SetDock(box, Dock.Right);
        row.Children.Add(box);
        var texts = new StackPanel();
        texts.Children.Add(Ui.Text(title, size: 13.5, weight: FontWeights.SemiBold));
        texts.Children.Add(Ui.Wrap(hasKey ? about : about + " Add the key below to switch it on.", muted: true, size: 12.5));
        row.Children.Add(texts);
        return row;
    }

    private FrameworkElement KeyRow(string name, string unlocks, string signUp)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 6, 0, 10) };
        var head = new DockPanel();
        var get = new Button { Style = Ui.S("LinkButton"), Content = "Get a free key ↗", Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        get.Click += (_, _) => Open(signUp);
        DockPanel.SetDock(get, Dock.Right);
        head.Children.Add(get);
        head.Children.Add(Ui.Text(name, size: 13.5, weight: FontWeights.SemiBold));
        sp.Children.Add(head);
        sp.Children.Add(Ui.Wrap(unlocks, muted: true, size: 12.5).Also(t => t.Margin = new Thickness(0, 2, 0, 6)));

        var line = new DockPanel();
        var status = Ui.Text(S.Key(name) != null ? "Saved" : "", size: 12, brushKey: "Brush.Accent").Also(t => { t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(10, 0, 0, 0); t.MinWidth = 46; });
        DockPanel.SetDock(status, Dock.Right);
        line.Children.Add(status);
        var box = new TextBox { Text = S.Key(name) ?? "", Padding = new Thickness(10, 7, 10, 7), FontFamily = new System.Windows.Media.FontFamily("Consolas") };
        System.Windows.Automation.AutomationProperties.SetName(box, name + " key");
        void Save()
        {
            string value = box.Text.Trim();
            if ((S.Key(name) ?? "") == value) return;
            if (value.Length == 0) S.ApiKeys.Remove(name); else S.ApiKeys[name] = value;
            S.Save();
            TileService.ClearMemory();
            status.Text = value.Length == 0 ? "Removed" : "Saved";
            Toaster.Show(value.Length == 0 ? $"{name} key removed." : $"{name} key saved. Its layer is ready to switch on.");
            Dispatcher.BeginInvoke(Build, System.Windows.Threading.DispatcherPriority.Background);
        }
        box.LostKeyboardFocus += (_, _) => Save();
        box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Save(); };
        line.Children.Add(box);
        sp.Children.Add(line);
        return sp;
    }

    private static void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { Toaster.Show("Couldn't open the browser."); }
    }
}

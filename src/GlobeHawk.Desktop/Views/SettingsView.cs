using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using GlobeHawk.Models;
using GlobeHawk.Services;

namespace GlobeHawk.Views;

/// <summary>Settings: appearance, units, start page, maps and keys, location and photos, your data (export,
/// reset) and About.</summary>
public sealed class SettingsView : UserControl
{
    private readonly StackPanel _root = new();

    public SettingsView()
    {
        Content = _root;
        Build();
    }

    private static AppSettings S => App.Settings;

    private void Build()
    {
        _root.Children.Clear();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 20) };
        var tile = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 16, 0) };
        tile.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        tile.Child = Ui.Icon(Ic.Settings, 24, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center);
        header.Children.Add(tile);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "Settings", Style = Ui.S("PageTitle") });
        titles.Children.Add(new TextBlock { Text = "How GlobeHawk looks and works. Everything is saved on this PC.", Style = Ui.S("Muted"), FontSize = 14, Margin = new Thickness(0, 4, 0, 0) });
        header.Children.Add(titles);
        _root.Children.Add(header);

        Section("APPEARANCE");
        var look = new StackPanel();
        look.Children.Add(Choice("Theme", [("System", AppTheme.System), ("Light", AppTheme.Light), ("Dark", AppTheme.Dark)], S.Theme, v => App.SetThemePreference(v)));
        look.Children.Add(Choice("Units", [("Miles and feet", "imperial"), ("Kilometers and meters", "metric")], S.Metric ? "metric" : "imperial", v => SetMetric(v == "metric")));
        look.Children.Add(Choice("Open GlobeHawk on", [("Home", "home"), ("Earth", "earth"), ("Maps", "maps"), ("The page I was on", "last")], S.StartPage, v => { S.StartPage = v; S.Save(); }));
        _root.Children.Add(Ui.Card(look).Also(c => c.Margin = new Thickness(0, 0, 0, 18)));

        Section("MAPS");
        var maps = new StackPanel();
        maps.Children.Add(Link("Map styles, overlays and free keys", "Streets, satellite, terrain, traffic, wildfires, Street View key…", () => MainWindow.Instance?.GoTo("layers")));
        maps.Children.Add(Link("Offline maps", "Work offline, save satellite imagery for an area, saved maps", () => MainWindow.Instance?.GoTo("offline")));
        maps.Children.Add(Toggle("Photos on place cards", "Freely licensed photos taken nearby, from Wikimedia Commons.", S.PlacePhotos, v => { S.PlacePhotos = v; S.Save(); }));
        _root.Children.Add(Ui.Card(maps).Also(c => c.Margin = new Thickness(0, 0, 0, 18)));

        Section("PRIVACY");
        var privacy = new StackPanel();
        privacy.Children.Add(Toggle("Rough location when Windows location is off", "My location asks Windows first. If that's off, it can guess your city from your internet address (ipwho.is). Turn this off to only use Windows location.", S.LocationFallback, v => { S.LocationFallback = v; S.Save(); }));
        privacy.Children.Add(Ui.Wrap("Your lists, projects, tours and Timeline stay on this PC. GlobeHawk only sends what it needs to the map, search, directions, places, photo and elevation services when you use them (the area you're looking at, what you search for, the start and end of a route). No account, no tracking, no ads.", muted: true, size: 12.5).Also(t => t.Margin = new Thickness(0, 8, 0, 0)));
        _root.Children.Add(Ui.Card(privacy).Also(c => c.Margin = new Thickness(0, 0, 0, 18)));

        Section("YOUR DATA");
        var data = new StackPanel();
        data.Children.Add(Ui.Text($"{Library.Labels.Count} labeled places · {Library.Lists.Count} lists · {Library.Projects.Count} projects · {Library.Tours.Count} tours · {Library.Visits.Count:N0} Timeline visits", size: 13));
        data.Children.Add(Ui.Text(Library.FilePath, muted: true, size: 11.5).Also(t => t.Margin = new Thickness(0, 2, 0, 8)));
        var buttons = new WrapPanel();
        buttons.Children.Add(DirectionsPanel.SmallButton(Ic.Export, "Back up everything…", Backup));
        buttons.Children.Add(DirectionsPanel.SmallButton(Ic.FolderOpen, "Show the folder", () => Open(Path.GetDirectoryName(Library.FilePath)!)));
        buttons.Children.Add(DirectionsPanel.SmallButton(Ic.Reset, "Start over…", () =>
        {
            if (!ShareUi.Confirm("Delete all your lists, projects, tours and Timeline, and start again with the sample lists? Back up first if you might want them. This can't be undone.")) return;
            Library.Reset();
            Build();
            Toaster.Show("Started over with the sample lists.");
        }));
        data.Children.Add(buttons);
        _root.Children.Add(Ui.Card(data).Also(c => c.Margin = new Thickness(0, 0, 0, 18)));

        Section("ABOUT");
        var about = new StackPanel();
        about.Children.Add(Ui.Text($"GlobeHawk {App.VersionText}", size: 14, weight: FontWeights.SemiBold));
        about.Children.Add(Ui.Wrap("Earth and maps for Windows from Bytehawk Studio.", muted: true, size: 12.5));
        about.Children.Add(Ui.Wrap("Map data © OpenStreetMap contributors (ODbL) · imagery NASA GIBS / EOSDIS · terrain © OpenTopoMap · transit © memomaps.de · biking © CyclOSM · search Photon (komoot) and Nominatim · directions OSRM (FOSSGIS) · places Overpass API · elevation Open-Meteo · photos Wikimedia Commons and Mapillary · holidays Nager.Date · flags flag-icons (MIT) · icons Fluent UI System Icons (MIT).", muted: true, size: 11.5).Also(t => t.Margin = new Thickness(0, 8, 0, 0)));
        var links = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        links.Children.Add(new Button { Style = Ui.S("LinkButton"), Content = "GlobeHawk on GitHub ↗", Padding = new Thickness(0), Margin = new Thickness(0, 0, 16, 0) }.Also(b => b.Click += (_, _) => Open("https://github.com/adamglassner/GlobeHawk")));
        links.Children.Add(new Button { Style = Ui.S("LinkButton"), Content = "OpenStreetMap copyright ↗", Padding = new Thickness(0) }.Also(b => b.Click += (_, _) => Open("https://www.openstreetmap.org/copyright")));
        about.Children.Add(links);
        _root.Children.Add(Ui.Card(about));
    }

    public static void SetMetric(bool metric)
    {
        S.Metric = metric;
        S.Save();
        Geo.Metric = metric;
        Toaster.Show(metric ? "Showing kilometers and meters." : "Showing miles and feet.");
    }

    private void Section(string text) => _root.Children.Add(new TextBlock { Text = text, Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 0, 0, 8) });

    private FrameworkElement Choice(string label, (string Text, string Value)[] options, string current, Action<string> set)
    {
        var row = new DockPanel { Margin = new Thickness(0, 4, 0, 8) };
        row.Children.Add(Ui.Text(label, size: 13.5, weight: FontWeights.SemiBold).Also(t => { t.Width = 170; t.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(t, Dock.Left); }));
        var chips = new WrapPanel();
        string group = label + GetHashCode();
        foreach (var (text, value) in options)
        {
            var rb = new RadioButton { Style = Ui.S("ChipRadio"), Content = text, GroupName = group, IsChecked = value == current };
            var v = value;
            rb.Checked += (_, _) => set(v);
            chips.Children.Add(rb);
        }
        row.Children.Add(chips);
        return row;
    }

    private static FrameworkElement Toggle(string title, string about, bool on, Action<bool> set)
    {
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
        var box = new CheckBox { IsChecked = on, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(box, title);
        box.Click += (_, _) => set(box.IsChecked == true);
        DockPanel.SetDock(box, Dock.Right);
        row.Children.Add(box);
        var texts = new StackPanel();
        texts.Children.Add(Ui.Text(title, size: 13.5, weight: FontWeights.SemiBold));
        texts.Children.Add(Ui.Wrap(about, muted: true, size: 12.5));
        row.Children.Add(texts);
        return row;
    }

    private static FrameworkElement Link(string title, string about, Action click)
    {
        var row = new DockPanel();
        row.Children.Add(Ui.Icon(Ic.ChevronRight, 13, "Brush.TextMuted").Also(i => { DockPanel.SetDock(i, Dock.Right); i.VerticalAlignment = VerticalAlignment.Center; }));
        var texts = new StackPanel();
        texts.Children.Add(Ui.Text(title, size: 13.5, weight: FontWeights.SemiBold));
        texts.Children.Add(Ui.Text(about, muted: true, size: 12.5));
        row.Children.Add(texts);
        var b = new Button { Style = Ui.S("BaseButton"), Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8, 8, 8, 8), Margin = new Thickness(-8, 0, -8, 4) };
        b.Click += (_, _) => click();
        return b;
    }

    private static void Backup()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { FileName = $"GlobeHawk backup {DateTime.Now:yyyy-MM-dd}.json", Filter = "GlobeHawk backup|*.json", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
        if (dlg.ShowDialog() != true) return;
        try { File.WriteAllText(dlg.FileName, Library.ExportJson()); Toaster.Show($"Saved {Path.GetFileName(dlg.FileName)}."); }
        catch (Exception ex) { Toaster.Show("Couldn't save the backup: " + ex.Message); }
    }

    private static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch { Toaster.Show("Couldn't open that."); }
    }
}

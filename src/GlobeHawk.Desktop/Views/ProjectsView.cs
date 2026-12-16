using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using GlobeHawk.Models;
using GlobeHawk.Services;

namespace GlobeHawk.Views;

/// <summary>
/// Projects (like Google Earth's): collections of placemarks, paths and shapes. Draw them on the map, name and
/// describe them, color them, see each path's length and each shape's area, open KML, KMZ and GPX files as
/// projects, save projects as KML/KMZ/GPX, and fly a project's placemarks as a tour.
/// </summary>
public sealed class ProjectsView : UserControl
{
    public MapCanvas Map { get; }
    private readonly ContentControl _panel = new() { Focusable = false };
    public Project? Current { get; private set; }
    public ProjectItem? SelectedItem { get; private set; }
    public ItemKind? Tool { get; private set; }
    private ProjectItem? _draft;
    private TextBlock? _toolHint;

    private static readonly string[] Colors = ["#E0464E", "#1A73E8", "#1E8E5A", "#E8A317", "#8B5CF6", "#E8710A", "#0E8FA8", "#5F6368"];

    public ProjectsView(Camera camera)
    {
        Map = new MapCanvas(camera);
        if (Enum.TryParse<MapStyle>(App.Settings.MapStyle, out var style)) Map.WorldStyle = style;
        Map.Pins = [];
        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(392) });
        root.ColumnDefinitions.Add(new ColumnDefinition());
        var panelHost = new Border { BorderThickness = new Thickness(0, 0, 1, 0), Child = new ScrollViewer { Content = _panel, Padding = new Thickness(18), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false } };
        panelHost.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        panelHost.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        root.Children.Add(panelHost.At(0));
        var mapArea = new Grid();
        mapArea.Children.Add(Map);
        var controls = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 18, 40) };
        controls.Children.Add(EarthView.MapButton(Ic.ZoomIn, "Zoom in (+)", _ => Map.ZoomBy(2)));
        controls.Children.Add(EarthView.MapButton(Ic.ZoomOut, "Zoom out (−)", _ => Map.ZoomBy(0.5)));
        controls.Children.Add(EarthView.MapButton(Ic.Share, "Share or print this view", b => ShareUi.ViewMenu(b, Map)));
        mapArea.Children.Add(controls);
        root.Children.Add(mapArea.At(1));
        Content = root;

        Map.MapClicked += OnMapClicked;
        Map.SelectionChanged += p =>
        {
            if (Current == null || p == null || !p.Id.StartsWith("item:")) return;
            var item = Current.Items.FirstOrDefault(i => "item:" + i.Id == p.Id);
            if (item != null && item != SelectedItem) Select(item, fly: false);
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && Tool != null) { FinishTool(); e.Handled = true; }
            else if (e.Key == Key.Enter && Tool != null && Keyboard.FocusedElement is not TextBox) { FinishTool(); e.Handled = true; }
        };
        ShowList();
    }

    // ----- The list of projects -----

    public void ShowList()
    {
        StopTool();
        Current = null;
        SelectedItem = null;
        Map.Shapes.Clear();
        Map.Pins = [];
        Map.InvalidateVisual();
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = "Projects", Style = Ui.S("PageTitle") });
        sp.Children.Add(Ui.Wrap("Placemarks, paths and shapes you draw or open from KML, KMZ and GPX files. Kept on this PC.", muted: true, size: 13).Also(t => t.Margin = new Thickness(0, 4, 0, 14)));
        var buttons = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
        buttons.Children.Add(DirectionsPanel.SmallButton(Ic.Add, "New project", () => { if (ShareUi.Ask("New project", "Name the project", "My project", "Create") is string n) Open(Library.NewProject(n)); }));
        buttons.Children.Add(DirectionsPanel.SmallButton(Ic.FolderOpen, "Open KML, KMZ or GPX…", () => { if (ShareUi.OpenFile(FileFilter, "Open a project file") is string path) ImportFile(path); }));
        sp.Children.Add(buttons);
        if (Library.Projects.Count == 0)
            sp.Children.Add(Ui.Card(Ui.Wrap("No projects yet. Make one and draw on the map, or open a KML/KMZ from Google Earth or My Maps, or a GPX track from a GPS or fitness app.", muted: true, size: 13)));
        foreach (var p in Library.Projects.ToList())
        {
            var row = new DockPanel();
            row.Children.Add(Ui.Icon(Ic.Folder, 18, "Brush.Accent").Also(i => { i.Margin = new Thickness(0, 0, 12, 0); DockPanel.SetDock(i, Dock.Left); }));
            var texts = new StackPanel();
            texts.Children.Add(Ui.Text(p.Name, size: 13.5, weight: FontWeights.SemiBold).Also(t => t.TextTrimming = TextTrimming.CharacterEllipsis));
            int marks = p.Items.Count(i => i.Kind == ItemKind.Placemark), paths = p.Items.Count(i => i.Kind == ItemKind.Path), shapes = p.Items.Count(i => i.Kind == ItemKind.Shape);
            texts.Children.Add(Ui.Text($"{marks} placemarks · {paths} paths · {shapes} shapes", muted: true, size: 12));
            row.Children.Add(texts);
            var b = new Button { Style = Ui.S("CardButton"), Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 8) };
            var target = p;
            b.Click += (_, _) => Open(target);
            sp.Children.Add(b);
        }
        _panel.Content = sp;
    }

    public const string FileFilter = "Map files (KML, KMZ, GPX)|*.kml;*.kmz;*.gpx|All files|*.*";

    /// <summary>Opens a KML, KMZ or GPX file as a new project.</summary>
    public Project? ImportFile(string path)
    {
        try
        {
            var project = GeoFiles.Import(path);
            Library.Projects.Insert(0, project);
            Library.Save();
            Open(project);
            Toaster.Show($"Opened {project.Name}: {project.Items.Count} items.");
            return project;
        }
        catch (Exception ex)
        {
            Toaster.Show("Couldn't open that file: " + ex.Message);
            return null;
        }
    }

    // ----- One project -----

    public void Open(Project p)
    {
        StopTool();
        Current = p;
        SelectedItem = null;
        Redraw();
        ShowProject();
        Fit();
    }

    private void Fit()
    {
        if (Current == null) return;
        var pts = Current.Items.SelectMany(i => i.Points).ToList();
        if (pts.Count == 0) return;
        if (pts.Count > 400) pts = pts.Where((_, i) => i % (pts.Count / 400 + 1) == 0).ToList();
        var (center, radius) = MapCanvas.FitView(pts, Math.Max(120, Map.ActualWidth - 140), Math.Max(120, Map.ActualHeight - 140));
        Map.FlyTo(center, Math.Min(radius, 4_000_000));
    }

    /// <summary>Puts the project's paths and shapes on the map, and its placemarks as pins.</summary>
    public void Redraw()
    {
        Map.Shapes.Clear();
        if (Current == null) { Map.Pins = []; Map.InvalidateVisual(); return; }
        foreach (var it in Current.Items.Where(i => i.Kind != ItemKind.Placemark))
            Map.Shapes.Add(new GeoShape { Points = it.Points, Color = it.Color, Width = it == SelectedItem ? 6 : 4, Closed = it.Kind == ItemKind.Shape, Fill = it.Kind == ItemKind.Shape, Dots = it == SelectedItem });
        if (_draft != null)
            Map.Shapes.Add(new GeoShape { Points = _draft.Points, Color = _draft.Color, Width = 3, Dots = true, Dashed = true, Closed = _draft.Kind == ItemKind.Shape && _draft.Points.Count > 2, Fill = _draft.Kind == ItemKind.Shape });
        Map.Pins = Current.Items.Where(i => i.Kind == ItemKind.Placemark && i.Points.Count > 0).Select(i => i.AsPlace()).ToList();
        if (SelectedItem?.Kind == ItemKind.Placemark) Map.Selected = Map.Pins.FirstOrDefault(p => p.Id == "item:" + SelectedItem.Id);
        Map.InvalidateVisual();
    }

    private void ShowProject()
    {
        var p = Current!;
        var sp = new StackPanel();
        sp.Children.Add(DirectionsPanel.BackLink("All projects", ShowList));
        var name = new TextBox { Text = p.Name, FontSize = 18, FontWeight = FontWeights.SemiBold, Padding = new Thickness(8, 5, 8, 5) };
        System.Windows.Automation.AutomationProperties.SetName(name, "Project name");
        name.LostKeyboardFocus += (_, _) => { if (name.Text.Trim().Length > 0 && name.Text.Trim() != p.Name) { p.Name = name.Text.Trim(); Library.Save(); } };
        sp.Children.Add(name);
        var desc = new TextBox { Text = p.Description, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 6, 0, 0), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 44 };
        System.Windows.Automation.AutomationProperties.SetName(desc, "Project description");
        desc.LostKeyboardFocus += (_, _) => { if (desc.Text != p.Description) { p.Description = desc.Text; Library.Save(); } };
        sp.Children.Add(Ui.Text("Description", muted: true, size: 11.5).Also(t => t.Margin = new Thickness(0, 8, 0, 0)));
        sp.Children.Add(desc);

        sp.Children.Add(new TextBlock { Text = "ADD", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 14, 0, 6) });
        var tools = new WrapPanel();
        tools.Children.Add(DirectionsPanel.SmallButton(Ic.Pin, "Placemark", () => StartTool(ItemKind.Placemark)));
        tools.Children.Add(DirectionsPanel.SmallButton(Ic.Route, "Path", () => StartTool(ItemKind.Path)));
        tools.Children.Add(DirectionsPanel.SmallButton(Ic.Shapes, "Shape", () => StartTool(ItemKind.Shape)));
        tools.Children.Add(DirectionsPanel.SmallButton(Ic.Import, "From a file…", () =>
        {
            if (ShareUi.OpenFile(FileFilter, "Add items from a file") is not string path) return;
            try { var other = GeoFiles.Import(path); p.Items.AddRange(other.Items); Library.Save(); Redraw(); ShowProject(); Fit(); Toaster.Show($"Added {other.Items.Count} items."); }
            catch (Exception ex) { Toaster.Show("Couldn't open that file: " + ex.Message); }
        }));
        sp.Children.Add(tools);
        _toolHint = Ui.Wrap("", size: 12.5).Also(t => { t.Margin = new Thickness(0, 4, 0, 0); t.Visibility = Visibility.Collapsed; t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Accent"); });
        sp.Children.Add(_toolHint);
        UpdateToolHint();

        sp.Children.Add(new TextBlock { Text = $"{p.Items.Count} ITEMS", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 14, 0, 6) });
        foreach (var it in p.Items.ToList())
        {
            var row = new DockPanel();
            var dot = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = GeoPalette.B(it.Color), Margin = new Thickness(0, 0, 10, 0) };
            dot.Child = new TextBlock { Text = it.Glyph, Style = Ui.S("Icon"), Foreground = Brushes.White, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(dot, Dock.Left);
            row.Children.Add(dot);
            var texts = new StackPanel();
            texts.Children.Add(Ui.Text(it.Name.Length > 0 ? it.Name : "(no name)", size: 13, weight: FontWeights.SemiBold).Also(t => t.TextTrimming = TextTrimming.CharacterEllipsis));
            texts.Children.Add(Ui.Text(it.Measure, muted: true, size: 11.5));
            row.Children.Add(texts);
            var b = new Button { Style = Ui.S("BaseButton"), Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(-8, 0, -8, 0) };
            if (it == SelectedItem) b.SetResourceReference(Control.BackgroundProperty, "Brush.AccentSoft");
            var target = it;
            b.Click += (_, _) => Select(target, fly: true);
            sp.Children.Add(b);
            if (it == SelectedItem) sp.Children.Add(ItemEditor(it));
        }

        sp.Children.Add(new TextBlock { Text = "PROJECT", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 16, 0, 6) });
        var more = new WrapPanel();
        more.Children.Add(DirectionsPanel.SmallButton(Ic.Export, "Save as KML, KMZ or GPX…", () => ShareUi.ExportItems(p.Name, p.Items, p.Description)));
        more.Children.Add(DirectionsPanel.SmallButton(Ic.Tour, "Fly it on Earth", () => PlayTour()));
        more.Children.Add(DirectionsPanel.SmallButton(Ic.Bookmark, "Placemarks to a list", () =>
        {
            if (!p.Items.Any(i => i.Kind == ItemKind.Placemark)) { Toaster.Show("This project has no placemarks."); return; }
            var l = SavedView.ListFromProject(p);
            Toaster.Show($"Made the list {l.Name}.");
        }));
        more.Children.Add(DirectionsPanel.SmallButton(Ic.Delete, "Delete project", () =>
        {
            if (!ShareUi.Confirm($"Delete the project {p.Name} and its {p.Items.Count} items? This can't be undone.")) return;
            Library.Delete(p);
            ShowList();
        }));
        sp.Children.Add(more);
        _panel.Content = sp;
    }

    private FrameworkElement ItemEditor(ProjectItem it)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 4, 0, 10) };
        var name = new TextBox { Text = it.Name, Padding = new Thickness(8, 5, 8, 5) };
        System.Windows.Automation.AutomationProperties.SetName(name, "Item name");
        name.LostKeyboardFocus += (_, _) => { if (name.Text.Trim() != it.Name) { it.Name = name.Text.Trim(); Library.Save(); Redraw(); } };
        sp.Children.Add(name);
        var desc = new TextBox { Text = it.Description, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 6, 0, 0), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 40 };
        System.Windows.Automation.AutomationProperties.SetName(desc, "Item description");
        desc.LostKeyboardFocus += (_, _) => { if (desc.Text != it.Description) { it.Description = desc.Text; Library.Save(); } };
        sp.Children.Add(desc);
        var colors = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var c in Colors)
        {
            var sw = new Button { Style = Ui.S("BaseButton"), Width = 26, Height = 26, Padding = new Thickness(0), Margin = new Thickness(0, 0, 6, 0), ToolTip = "Color" };
            sw.Content = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = GeoPalette.B(c), BorderThickness = new Thickness(c == it.Color ? 3 : 0), BorderBrush = Brushes.White };
            var color = c;
            sw.Click += (_, _) => { it.Color = color; Library.Save(); Redraw(); ShowProject(); };
            colors.Children.Add(sw);
        }
        sp.Children.Add(colors);
        if (it.Kind != ItemKind.Placemark)
            sp.Children.Add(Ui.Text(it.Kind == ItemKind.Path ? $"Length {Geo.FormatDistance(Geo.PathLength(it.Points))} · {it.Points.Count} points" : $"Area {Geo.FormatArea(Geo.Area(it.Points))} · perimeter {Geo.FormatDistance(Geo.PathLength([.. it.Points, it.Points[0]]))}", muted: true, size: 12).Also(t => t.Margin = new Thickness(0, 6, 0, 0)));
        var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        actions.Children.Add(DirectionsPanel.SmallButton(Ic.Directions, "Directions", () => MainWindow.Instance?.DirectionsTo(it.AsPlace())));
        actions.Children.Add(DirectionsPanel.SmallButton(Ic.Delete, "Delete", () => { Current!.Items.Remove(it); SelectedItem = null; Library.Save(); Redraw(); ShowProject(); }));
        sp.Children.Add(actions);
        return sp;
    }

    public void Select(ProjectItem item, bool fly)
    {
        SelectedItem = item;
        Redraw();
        ShowProject();
        if (!fly || item.Points.Count == 0) return;
        if (item.Kind == ItemKind.Placemark) Map.FlyTo(item.Points[0], Math.Max(Map.Camera.Radius, 200_000));
        else
        {
            var (center, radius) = MapCanvas.FitView(item.Points, Math.Max(120, Map.ActualWidth - 140), Math.Max(120, Map.ActualHeight - 140));
            Map.FlyTo(center, Math.Min(radius, 6_000_000));
        }
    }

    private void PlayTour()
    {
        if (Current == null) return;
        var stops = Current.Items.Where(i => i.Points.Count > 0).Select(i => i.AsPlace()).ToList();
        if (stops.Count == 0) { Toaster.Show("Add something to the project first."); return; }
        MainWindow.Instance?.PlayOnEarth(new Tour { Title = Current.Name, Summary = Current.Description, Glyph = Ic.Folder, Color = "#0F7C93", Stops = stops });
    }

    // ----- Drawing -----

    /// <summary>Starts adding a placemark (one click), a path or a shape (click each point, then Finish).</summary>
    public void StartTool(ItemKind kind)
    {
        if (Current == null) return;
        StopTool();
        Tool = kind;
        Map.Selected = null;
        Map.MeasureMode = true;
        if (kind != ItemKind.Placemark)
            _draft = new ProjectItem { Kind = kind, Color = kind == ItemKind.Path ? "#1A73E8" : "#1E8E5A", Name = kind == ItemKind.Path ? $"Path {Current.Items.Count(i => i.Kind == ItemKind.Path) + 1}" : $"Shape {Current.Items.Count(i => i.Kind == ItemKind.Shape) + 1}" };
        ShowProject();
        Map.Focus();
    }

    private void UpdateToolHint()
    {
        if (_toolHint == null) return;
        _toolHint.Visibility = Tool == null ? Visibility.Collapsed : Visibility.Visible;
        _toolHint.Text = Tool switch
        {
            ItemKind.Placemark => "Click the map where the placemark goes. Esc to cancel.",
            ItemKind.Path => $"Click each point of the path ({_draft?.Points.Count ?? 0} so far, {Geo.FormatDistance(Geo.PathLength(_draft?.Points ?? []))}). Enter or Finish when done, Esc to stop.",
            ItemKind.Shape => $"Click each corner of the shape ({_draft?.Points.Count ?? 0} so far). Enter or Finish when done, Esc to stop.",
            _ => "",
        };
        if (Tool is ItemKind.Path or ItemKind.Shape && _toolHint.Parent is StackPanel sp && sp.Children.OfType<Button>().All(b => b.Tag as string != "finish"))
        {
            int at = sp.Children.IndexOf(_toolHint) + 1;
            var finish = DirectionsPanel.SmallButton(Ic.Check, "Finish", FinishTool).Also(b => { b.Tag = "finish"; b.HorizontalAlignment = HorizontalAlignment.Left; });
            sp.Children.Insert(at, finish);
        }
    }

    private void OnMapClicked(GeoPoint at)
    {
        if (Current == null || Tool == null) return;
        if (Tool == ItemKind.Placemark)
        {
            var item = new ProjectItem { Kind = ItemKind.Placemark, Name = $"Placemark {Current.Items.Count(i => i.Kind == ItemKind.Placemark) + 1}", Points = [at] };
            Current.Items.Add(item);
            StopTool();
            Library.Save();
            SelectedItem = item;
            Redraw();
            ShowProject();
            return;
        }
        _draft!.Points.Add(at);
        Redraw();
        UpdateToolHint();
    }

    /// <summary>Adds a point while drawing (the same as clicking the map there).</summary>
    public void ClickAt(GeoPoint at) => OnMapClicked(at);

    /// <summary>Keeps the path or shape being drawn (if it has enough points) and stops drawing.</summary>
    public void FinishTool()
    {
        var draft = _draft;
        var kind = Tool;
        StopTool();
        if (Current != null && draft != null && draft.Points.Count >= (kind == ItemKind.Shape ? 3 : 2))
        {
            Current.Items.Add(draft);
            Library.Save();
            SelectedItem = draft;
        }
        else if (draft != null && draft.Points.Count > 0) Toaster.Show(kind == ItemKind.Shape ? "A shape needs at least three corners." : "A path needs at least two points.");
        Redraw();
        if (Current != null) ShowProject();
    }

    private void StopTool()
    {
        Tool = null;
        _draft = null;
        Map.MeasureMode = false;
    }
}

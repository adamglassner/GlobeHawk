using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GlobeHawk.Models;
using GlobeHawk.Services;

namespace GlobeHawk.Views;

/// <summary>Tours &amp; stories: the guided tours plus your own. Make a tour from a saved list, a project or places
/// you pick; reorder, rename and remove stops; play any tour on Earth.</summary>
public sealed class ToursView : UserControl
{
    private readonly StackPanel _root = new();
    public Tour? Editing { get; private set; }

    public ToursView()
    {
        Content = _root;
        Loaded += (_, _) => Library.Changed += Build;
        Unloaded += (_, _) => Library.Changed -= Build;
        Build();
    }

    private void Build()
    {
        _root.Children.Clear();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 20) };
        var tile = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 16, 0) };
        tile.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        tile.Child = Ui.Icon(Ic.Tour, 24, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center);
        header.Children.Add(tile);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "Tours & stories", Style = Ui.S("PageTitle") });
        titles.Children.Add(new TextBlock { Text = "Fly from stop to stop on Earth. Play a guided tour or make your own.", Style = Ui.S("Muted"), FontSize = 14, Margin = new Thickness(0, 4, 0, 0) });
        header.Children.Add(titles);
        _root.Children.Add(header);

        if (Editing != null && Library.Tours.Contains(Editing)) { _root.Children.Add(Editor(Editing)); return; }
        Editing = null;

        _root.Children.Add(new TextBlock { Text = "MAKE A TOUR FROM", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 0, 0, 8) });
        var from = new WrapPanel { Margin = new Thickness(0, 0, 0, 18) };
        foreach (var l in Library.Lists.Where(l => l.Places.Count > 0))
        {
            var list = l;
            from.Children.Add(DirectionsPanel.SmallButton(l.Glyph, l.Name, () => Edit(Library.NewTour(list.Name, list.Places))));
        }
        foreach (var p in Library.Projects.Where(p => p.Items.Count > 0).Take(6))
        {
            var project = p;
            from.Children.Add(DirectionsPanel.SmallButton(Ic.Folder, p.Name, () => Edit(Library.NewTour(project.Name, project.Items.Where(i => i.Points.Count > 0).Select(i => i.AsPlace())))));
        }
        from.Children.Add(DirectionsPanel.SmallButton(Ic.Add, "Start empty", () => Edit(Library.NewTour("My tour", []))));
        _root.Children.Add(from);

        if (Library.Tours.Count > 0)
        {
            _root.Children.Add(new TextBlock { Text = "YOUR TOURS", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 0, 0, 8) });
            foreach (var t in Library.Tours.ToList()) _root.Children.Add(TourRow(t, mine: true));
        }
        _root.Children.Add(new TextBlock { Text = "GUIDED TOURS", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 16, 0, 8) });
        foreach (var t in SamplePlaces.Tours) _root.Children.Add(TourRow(t, mine: false));
    }

    private FrameworkElement TourRow(Tour t, bool mine)
    {
        var row = new DockPanel();
        var badge = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 14, 0), Background = GeoPalette.B(t.Color) };
        badge.Child = new TextBlock { Text = t.Glyph, Style = Ui.S("Icon"), Foreground = Brushes.White, FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(badge, Dock.Left);
        row.Children.Add(badge);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var play = new Button { Style = Ui.S("PrimaryButton"), Content = "Play", Margin = new Thickness(8, 0, 0, 0), IsEnabled = t.Stops.Count > 0 };
        play.Click += (_, _) => MainWindow.Instance?.PlayOnEarth(t);
        if (mine)
        {
            var edit = new Button { Style = Ui.S("GhostButton"), Content = "Edit", Margin = new Thickness(8, 0, 0, 0) };
            edit.Click += (_, _) => Edit(t);
            buttons.Children.Add(edit);
        }
        else
        {
            var copy = new Button { Style = Ui.S("GhostButton"), Content = "Copy and edit", Margin = new Thickness(8, 0, 0, 0) };
            copy.Click += (_, _) => Edit(Library.NewTour(t.Title + " (copy)", t.Stops));
            buttons.Children.Add(copy);
        }
        buttons.Children.Add(play);
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(Ui.Text(t.Title, size: 14, weight: FontWeights.SemiBold));
        texts.Children.Add(Ui.Wrap($"{t.Stops.Count} stops{(t.Summary.Length > 0 ? " · " + t.Summary : "")}", muted: true, size: 12.5));
        row.Children.Add(texts);
        return Ui.Card(row, new Thickness(14)).Also(c => c.Margin = new Thickness(0, 0, 0, 10));
    }

    /// <summary>Opens a tour of yours for editing.</summary>
    public void Edit(Tour t)
    {
        Editing = t;
        Build();
    }

    private FrameworkElement Editor(Tour t)
    {
        var sp = new StackPanel();
        sp.Children.Add(DirectionsPanel.BackLink("All tours", () => { Editing = null; Build(); }));
        var title = new TextBox { Text = t.Title, FontSize = 18, FontWeight = FontWeights.SemiBold, Padding = new Thickness(8, 5, 8, 5), MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 320 };
        System.Windows.Automation.AutomationProperties.SetName(title, "Tour title");
        title.LostKeyboardFocus += (_, _) => { if (title.Text.Trim().Length > 0 && title.Text.Trim() != t.Title) { t.Title = title.Text.Trim(); Library.Save(); } };
        sp.Children.Add(title);
        var summary = new TextBox { Text = t.Summary, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 8, 0, 14), MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 320, TextWrapping = TextWrapping.Wrap };
        System.Windows.Automation.AutomationProperties.SetName(summary, "Tour description");
        summary.LostKeyboardFocus += (_, _) => { if (summary.Text != t.Summary) { t.Summary = summary.Text; Library.Save(); } };
        sp.Children.Add(summary);

        int i = 0;
        foreach (var stop in t.Stops.ToList())
        {
            int index = i++;
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var tools = new StackPanel { Orientation = Orientation.Horizontal };
            tools.Children.Add(IconButton(Ic.ChevronUp, "Move up", index > 0, () => Move(t, index, -1)));
            tools.Children.Add(IconButton(Ic.ChevronDown, "Move down", index < t.Stops.Count - 1, () => Move(t, index, 1)));
            tools.Children.Add(IconButton(Ic.Dismiss, "Remove this stop", true, () => { t.Stops.RemoveAt(index); Library.Save(); }));
            DockPanel.SetDock(tools, Dock.Right);
            row.Children.Add(tools);
            row.Children.Add(PlaceUi.PlaceRow(stop, null, () => MainWindow.Instance?.ShowOnEarth(stop), index + 1));
            sp.Children.Add(row);
        }
        if (t.Stops.Count == 0) sp.Children.Add(Ui.Wrap("No stops yet. Add places from your lists below.", muted: true));

        sp.Children.Add(new TextBlock { Text = "ADD STOPS FROM YOUR LISTS", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 16, 0, 6) });
        var add = new WrapPanel();
        foreach (var p in Library.Lists.SelectMany(l => l.Places).GroupBy(p => p.Id).Select(g => g.First()).Where(p => !t.Stops.Any(s => Library.Same(s, p))).Take(30))
        {
            var place = p;
            add.Children.Add(DirectionsPanel.SmallButton(Ic.Add, p.Name, () => { t.Stops.Add(place); Library.Save(); }));
        }
        sp.Children.Add(add);

        var actions = new WrapPanel { Margin = new Thickness(0, 16, 0, 0) };
        var play = new Button { Style = Ui.S("PrimaryButton"), Content = "Play on Earth", Margin = new Thickness(0, 0, 8, 0), IsEnabled = t.Stops.Count > 0 };
        play.Click += (_, _) => MainWindow.Instance?.PlayOnEarth(t);
        actions.Children.Add(play);
        actions.Children.Add(DirectionsPanel.SmallButton(Ic.Export, "Save as KML…", () => ShareUi.ExportItems(t.Title, GeoFiles.FromPlaces(t.Stops), t.Summary)));
        actions.Children.Add(DirectionsPanel.SmallButton(Ic.Delete, "Delete tour", () => { if (ShareUi.Confirm($"Delete the tour {t.Title}?")) { Editing = null; Library.Delete(t); } }));
        sp.Children.Add(actions);
        return sp;
    }

    private static void Move(Tour t, int index, int by)
    {
        int to = index + by;
        if (to < 0 || to >= t.Stops.Count) return;
        (t.Stops[index], t.Stops[to]) = (t.Stops[to], t.Stops[index]);
        Library.Save();
    }

    private static Button IconButton(string glyph, string tip, bool enabled, Action click)
    {
        var b = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(7), Content = Ui.Icon(glyph, 12), ToolTip = tip, IsEnabled = enabled, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(b, tip);
        b.Click += (_, _) => click();
        return b;
    }
}

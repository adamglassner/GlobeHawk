using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using GlobeHawk.Models;
using GlobeHawk.Services;

namespace GlobeHawk.Views;

/// <summary>Saved: your lists (Favorites, Want to go, trips…) as cards, each with a small map of its places.
/// Click a place to open it on Maps, open the whole list on Maps, or fly it as a tour on Earth.</summary>
public sealed class SavedView : UserControl
{
    private readonly UniformGrid _cards;
    private string _filter = "All";

    public SavedView()
    {
        var root = new StackPanel();

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
        var newList = Ui.SoonButton("Making new lists", Ic.Add, "New list", "PrimaryButton");
        DockPanel.SetDock(newList, Dock.Right);
        newList.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(newList);
        var tile = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 16, 0) };
        tile.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        tile.Child = Ui.Icon(Ic.Bookmark, 24, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center);
        header.Children.Add(tile);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "Saved", Style = Ui.S("PageTitle") });
        titles.Children.Add(new TextBlock { Text = ModuleCatalog.Saved.Tagline, Style = Ui.S("Muted"), FontSize = 14, Margin = new Thickness(0, 4, 0, 0) });
        header.Children.Add(titles);
        root.Children.Add(header);

        var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        foreach (var name in new[] { "All" }.Concat(SamplePlaces.Lists.Select(l => l.Name)))
        {
            var rb = new RadioButton { Style = Ui.S("ChipRadio"), Content = name, GroupName = "SavedFilter" + GetHashCode(), IsChecked = name == _filter };
            var n = name;
            rb.Checked += (_, _) => SetFilter(n);
            chips.Children.Add(rb);
        }
        root.Children.Add(chips);

        _cards = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, -16, 0) };
        root.Children.Add(_cards);

        root.Children.Add(Ui.Wrap("These are sample lists for the preview. Saving your own places, sharing lists and syncing them between devices are coming soon.", muted: true, size: 12.5)
            .Also(t => t.Margin = new Thickness(0, 6, 0, 0)));
        Content = root;
        Build();
    }

    public IEnumerable<SavedList> Shown => _filter == "All" ? SamplePlaces.Lists : SamplePlaces.Lists.Where(l => l.Name == _filter);

    public void SetFilter(string name)
    {
        _filter = name;
        Build();
    }

    private void Build()
    {
        _cards.Children.Clear();
        _cards.Columns = Shown.Count() == 1 ? 1 : 2;
        foreach (var l in Shown) _cards.Children.Add(ListCard(l).Also(c => c.Margin = new Thickness(0, 0, 16, 16)));
    }

    private static FrameworkElement ListCard(SavedList l)
    {
        var sp = new StackPanel();

        // Mini map fitted to the list's places
        var camera = new Camera();
        var map = new MapCanvas(camera) { Pins = l.Places, IsHitTestVisible = false, Height = 180, ShowLabels = false };
        map.SizeChanged += (_, _) => FitInstant(map, l.Places);
        var mapFrame = new Border { CornerRadius = new CornerRadius(12), ClipToBounds = true, Margin = new Thickness(0, 0, 0, 14), Child = map };
        mapFrame.Clip = null;
        mapFrame.SizeChanged += (_, _) => mapFrame.Clip = new RectangleGeometry(new Rect(0, 0, mapFrame.ActualWidth, mapFrame.ActualHeight), 12, 12);
        sp.Children.Add(mapFrame);

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var badge = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(18), Margin = new Thickness(0, 0, 12, 0), Background = GeoPalette.B(l.Color) };
        badge.Child = new TextBlock { Text = l.Glyph, Style = Ui.S("Icon"), Foreground = Brushes.White, FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(badge, Dock.Left);
        head.Children.Add(badge);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = l.Name, Style = Ui.S("CardTitle") });
        titles.Children.Add(Ui.Text($"{l.Places.Count} places · {l.Note}", muted: true, size: 12.5));
        head.Children.Add(titles);
        sp.Children.Add(head);

        int n = 1;
        foreach (var p in l.Places)
        {
            var target = p;
            sp.Children.Add(PlaceUi.PlaceRow(p, null, () => MainWindow.Instance?.ShowOnMap(target), l.IsTrip ? n++ : null).Also(b => b.Margin = new Thickness(-8, 0, -8, 0)));
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        var open = new Button { Style = Ui.S("GhostButton"), Margin = new Thickness(0, 0, 8, 0) };
        open.Content = IconLabel(Ic.Map, "Open in Maps");
        open.Click += (_, _) => MainWindow.Instance?.ShowListOnMap(l);
        buttons.Children.Add(open);
        var fly = new Button { Style = Ui.S("GhostButton"), Margin = new Thickness(0, 0, 8, 0) };
        fly.Content = IconLabel(Ic.Tour, "Fly it on Earth");
        fly.Click += (_, _) => MainWindow.Instance?.PlayOnEarth(new Tour { Title = l.Name, Summary = l.Note, Glyph = l.Glyph, Color = l.Color, Stops = l.Places });
        buttons.Children.Add(fly);
        buttons.Children.Add(Ui.SoonButton("Sharing lists", Ic.Share, "Share"));
        sp.Children.Add(buttons);
        return Ui.Card(sp, new Thickness(16));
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
        double minX = places.Min(p => Geo.Mercator(p.Point).X), maxX = places.Max(p => Geo.Mercator(p.Point).X);
        double minY = places.Min(p => Geo.Mercator(p.Point).Y), maxY = places.Max(p => Geo.Mercator(p.Point).Y);
        var center = Geo.InverseMercator((minX + maxX) / 2, (minY + maxY) / 2 - 0.02 * (maxY - minY));
        double w = Math.Max(60, map.ActualWidth - 70), h = Math.Max(60, map.ActualHeight - 60);
        double world = Math.Min(w / Math.Max(1e-6, maxX - minX), h / Math.Max(1e-6, maxY - minY));
        map.Camera.Set(center, Math.Min(world / (2 * Math.PI), 20_000));
        map.InvalidateVisual();
    }
}

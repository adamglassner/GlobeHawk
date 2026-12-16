using System.Windows;
using System.Windows.Controls;
using GlobeHawk.Models;
using GlobeHawk.Services;

namespace GlobeHawk.Views;

/// <summary>Maps' Explore nearby panel: pick a category and see what's around the middle of the map, nearest
/// first, as pins and a list; click one for its card (hours, phone, website, Directions).</summary>
public sealed class NearbyPanel : UserControl
{
    private readonly MapCanvas _map;
    private readonly StackPanel _results = new();
    private readonly Dictionary<string, RadioButton> _chips = new();
    private CancellationTokenSource? _cts;

    public NearbyCategory? Category { get; private set; }
    public List<Place> Found { get; private set; } = [];
    public string Message { get; private set; } = "";

    public NearbyPanel(MapCanvas map, Action back)
    {
        _map = map;
        var root = new StackPanel();
        root.Children.Add(DirectionsPanel.BackLink("Maps", back));
        root.Children.Add(new TextBlock { Text = "Explore nearby", FontSize = 19, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 4) }.Also(t => { t.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont"); t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text"); }));
        root.Children.Add(Ui.Wrap("Places around the middle of the map. Move the map and press Search this area.", muted: true, size: 12.5).Also(t => t.Margin = new Thickness(0, 0, 0, 10)));
        var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        foreach (var cat in Nearby.Categories)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Ui.Icon(cat.Glyph, 13, "Brush.Accent").Also(i => i.Margin = new Thickness(0, 0, 6, 0)));
            row.Children.Add(new TextBlock { Text = cat.Label, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center });
            var rb = new RadioButton { Style = Ui.S("ChipRadio"), Content = row, GroupName = "Nearby" + GetHashCode() };
            System.Windows.Automation.AutomationProperties.SetName(rb, cat.Label);
            var c = cat;
            rb.Checked += (_, _) => { if (Category != c) _ = Search(c); };
            _chips[cat.Key] = rb;
            chips.Children.Add(rb);
        }
        root.Children.Add(chips);
        root.Children.Add(DirectionsPanel.SmallButton(Ic.Search, "Search this area", () => { if (Category != null) _ = Search(Category); }).Also(b => b.HorizontalAlignment = HorizontalAlignment.Left));
        root.Children.Add(_results);
        Content = root;
        Show("Pick what you're looking for.");
        Unloaded += (_, _) => _cts?.Cancel();
    }

    /// <summary>Searches around the middle of the map for a category.</summary>
    public Task Search(NearbyCategory cat)
    {
        Category = cat;
        if (_chips.TryGetValue(cat.Key, out var rb) && rb.IsChecked != true) rb.IsChecked = true;
        return Run(cat);
    }

    private async Task Run(NearbyCategory cat)
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        var center = _map.Camera.Center;
        // Search about as far as half the map's width, within reason.
        double radius = Math.Clamp(_map.Camera.MetersPerPixel * Math.Max(200, _map.ActualWidth) / 2, 400, 20_000);
        if (_map.ZoomLevel < 10)
        {
            Show("Zoom in to a town or neighborhood first (the search covers up to 12 miles around the middle of the map).");
            return;
        }
        Show($"Looking for {cat.Label.ToLowerInvariant()} nearby…");
        try
        {
            var found = await Nearby.SearchAsync(cat, center, radius, cts.Token);
            if (cts.IsCancellationRequested) return;
            Found = found;
            _map.Selected = null;
            _map.Pins = found;
            _map.InvalidateVisual();
            ShowList(cat, radius);
        }
        catch (OperationCanceledException) { }
        catch (RoutingException ex) { if (!cts.IsCancellationRequested) Show(ex.Message); }
    }

    private void Show(string text)
    {
        Message = text;
        _results.Children.Clear();
        _results.Children.Add(Ui.Wrap(text, muted: true, size: 13).Also(t => t.Margin = new Thickness(0, 8, 0, 0)));
    }

    private void ShowList(NearbyCategory cat, double radius)
    {
        Message = "";
        _results.Children.Clear();
        if (Found.Count == 0)
        {
            Show($"No {cat.Label.ToLowerInvariant()} found within {Geo.FormatDistance(radius)} on OpenStreetMap. Zoom out a little or move the map and search again.");
            return;
        }
        _results.Children.Add(new TextBlock { Text = $"{Found.Count} {cat.Label.ToUpperInvariant()} WITHIN {Geo.FormatDistance(radius).ToUpperInvariant()}", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 10, 0, 6) });
        foreach (var p in Found)
        {
            var target = p;
            var row = PlaceUi.PlaceRow(p, null, () => { _map.Selected = target; _map.FlyTo(target); }).Also(b => b.Margin = new Thickness(-8, 0, -8, 0));
            _results.Children.Add(row);
        }
        _results.Children.Add(Ui.Wrap("Places from OpenStreetMap (Overpass API). Hours and details are added by volunteers, so check before you go.", muted: true, size: 11.5).Also(t => t.Margin = new Thickness(0, 10, 0, 0)));
    }
}

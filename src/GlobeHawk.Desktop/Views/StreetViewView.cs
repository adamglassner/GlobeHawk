using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GlobeHawk.Models;
using GlobeHawk.Services;

namespace GlobeHawk.Views;

/// <summary>
/// Street View: street-level photos from Mapillary (with a free Mapillary key) at a spot: step forward and back
/// along the photo sequence, jump to nearby photos, click the small map to look somewhere else. Without a key (or
/// where Mapillary has no photos), it shows freely licensed photos taken nearby from Wikimedia Commons.
/// </summary>
public sealed class StreetViewView : UserControl
{
    private readonly Border _image = new() { CornerRadius = new CornerRadius(12), ClipToBounds = true };
    private readonly TextBlock _caption, _sub;
    private readonly StackPanel _info = new();
    private readonly WrapPanel _thumbs = new();
    public MapCanvas MiniMap { get; }
    private CancellationTokenSource? _cts;

    public GeoPoint Point { get; private set; }
    public List<GeoPhoto> Shown { get; private set; } = [];
    public int Index { get; private set; } = -1;
    public bool Street { get; private set; }
    public string Message { get; private set; } = "";

    public StreetViewView(GeoPoint at)
    {
        Point = at;
        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition());
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(360) });

        var main = new Grid { Margin = new Thickness(18) };
        _image.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");
        main.Children.Add(_image);
        var bar = new DockPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12) };
        var nav = new StackPanel { Orientation = Orientation.Horizontal };
        nav.Children.Add(EarthView.MapButton(Ic.ChevronLeft, "Back (left arrow)", _ => Step(-1)));
        nav.Children.Add(EarthView.MapButton(Ic.ChevronRight, "Forward (right arrow)", _ => Step(1)));
        nav.Children.Add(EarthView.MapButton(Ic.Map, "Back to the map", _ => MainWindow.Instance?.ShowPointOnMap(Point)));
        DockPanel.SetDock(nav, Dock.Right);
        bar.Children.Add(nav);
        var captionBox = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 6, 12, 6), Background = new SolidColorBrush(Color.FromArgb(0xA0, 0, 0, 0)), HorizontalAlignment = HorizontalAlignment.Left };
        var caps = new StackPanel();
        _caption = new TextBlock { Foreground = Brushes.White, FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        _sub = new TextBlock { Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)), FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis };
        caps.Children.Add(_caption);
        caps.Children.Add(_sub);
        captionBox.Child = caps;
        bar.Children.Add(captionBox);
        main.Children.Add(bar);
        root.Children.Add(main.At(0));

        var side = new StackPanel { Margin = new Thickness(0, 18, 18, 18) };
        side.Children.Add(new TextBlock { Text = "Street View", Style = Ui.S("PageTitle"), FontSize = 24 });
        MiniMap = new MapCanvas(new Camera()) { Height = 240, Pins = [], ShowLabels = false, ShowLabeledPlaces = false, Margin = new Thickness(0, 10, 0, 6) };
        if (Enum.TryParse<MapStyle>(App.Settings.MapStyle, out var style)) MiniMap.WorldStyle = style;
        MiniMap.MeasureMode = true;
        MiniMap.MapClicked += p => _ = LoadAsync(p);
        var frame = new Border { CornerRadius = new CornerRadius(10), ClipToBounds = true, Child = MiniMap };
        side.Children.Add(frame);
        side.Children.Add(Ui.Text("Click the small map to look somewhere else.", muted: true, size: 11.5));
        side.Children.Add(_info);
        side.Children.Add(_thumbs);
        root.Children.Add(new ScrollViewer { Content = side, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }.At(1));
        Content = root;
        Focusable = true;
        KeyDown += (_, e) => { if (e.Key == Key.Left) { Step(-1); e.Handled = true; } else if (e.Key == Key.Right) { Step(1); e.Handled = true; } };
        Loaded += (_, _) => { Focus(); MiniMap.Camera.Set(Point, 1_500_000); _ = LoadAsync(Point); };
        Unloaded += (_, _) => _cts?.Cancel();
    }

    public Task? Pending { get; private set; }

    /// <summary>Finds street-level photos (or, failing that, nearby photos) at a point.</summary>
    public Task LoadAsync(GeoPoint at) => Pending = Load(at);

    private async Task Load(GeoPoint at)
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        Point = at;
        MiniMap.Camera.Set(at, Math.Max(MiniMap.Camera.Radius, 400_000));
        MiniMap.Pins = [new Place { Id = "sv", Name = "Here", Area = "", Lat = at.Lat, Lon = at.Lon, Kind = PlaceKind.Address }];
        MiniMap.InvalidateVisual();
        SetInfo("Looking for photos here…");
        string? key = App.Settings.Key("Mapillary");
        List<GeoPhoto>? street = null;
        string why;
        if (key != null)
        {
            street = await Photos.StreetAsync(at, key, 150, cts.Token);
            if (street is { Count: 0 }) street = await Photos.StreetAsync(at, key, 600, cts.Token);
            why = street == null ? "Couldn't reach Mapillary (check your internet connection, or that the key is right)." : street.Count == 0 ? "Mapillary has no street-level photos here yet." : "";
        }
        else why = "Street-level photos come from Mapillary and need a free Mapillary key (Layers & imagery). Until then, here are photos taken nearby.";
        if (cts.IsCancellationRequested) return;
        if (street is { Count: > 0 })
        {
            Street = true;
            Shown = street;
            Show(0);
            Message = "";
            Thumbs();
            return;
        }
        Street = false;
        var nearby = await Photos.NearAsync(at, 1500, 24, cts.Token);
        if (cts.IsCancellationRequested) return;
        Shown = nearby;
        Message = why + (nearby.Count == 0 ? " No photos were found nearby either; try somewhere busier." : "");
        if (nearby.Count > 0) Show(0); else { _image.Child = null; _image.Background = null; _caption.Text = "No photos here"; _sub.Text = Geo.FormatCoordinates(at); }
        Thumbs();
    }

    private void SetInfo(string text)
    {
        _info.Children.Clear();
        _info.Children.Add(Ui.Wrap(text, muted: true, size: 12.5).Also(t => t.Margin = new Thickness(0, 12, 0, 0)));
    }

    public void Show(int index)
    {
        if (index < 0 || index >= Shown.Count) return;
        Index = index;
        var ph = Shown[index];
        try
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.UriSource = new Uri(Street ? ph.FullUrl : ph.ThumbUrl.Replace("/480px-", "/1280px-"));
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.EndInit();
            _image.Child = new Image { Source = img, Stretch = Stretch.Uniform };
        }
        catch { _image.Child = null; }
        _caption.Text = Street ? $"Facing {(ph.Heading is double h ? Photos.Compass(h) : "?")} · {ph.Taken?.ToString("MMMM yyyy") ?? "date unknown"}" : ph.Title;
        _sub.Text = $"{(Street ? "Mapillary" : "Wikimedia Commons")} · {ph.Credit}{(ph.License.Length > 0 ? " · " + ph.License : "")} · {index + 1} of {Shown.Count}";
        MiniMap.Pins = [new Place { Id = "sv", Name = "Photo", Area = "", Lat = ph.At.Lat, Lon = ph.At.Lon, Kind = PlaceKind.Address }];
        MiniMap.InvalidateVisual();
        _info.Children.Clear();
        if (Message.Length > 0) _info.Children.Add(Ui.Wrap(Message, size: 12.5).Also(t => { t.Margin = new Thickness(0, 12, 0, 0); t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Accent"); }));
        _info.Children.Add(Ui.Text(Geo.FormatCoordinates(ph.At), muted: true, size: 12).Also(t => t.Margin = new Thickness(0, 10, 0, 0)));
        var open = new Button { Style = Ui.S("LinkButton"), Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left, Content = Street ? "Open on Mapillary ↗" : "Open on Wikimedia Commons ↗" };
        open.Click += (_, _) => { try { Process.Start(new ProcessStartInfo(ph.PageUrl) { UseShellExecute = true }); } catch { } };
        _info.Children.Add(open);
        if (!Street && App.Settings.Key("Mapillary") == null)
            _info.Children.Add(DirectionsPanel.SmallButton(Ic.Layers, "Add a Mapillary key", () => MainWindow.Instance?.GoTo("layers")).Also(b => { b.HorizontalAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(0, 8, 0, 0); }));
    }

    /// <summary>Forward or back: along the same photo sequence when there is one, otherwise through the list.</summary>
    public void Step(int by)
    {
        if (Shown.Count == 0) return;
        var cur = Shown[Math.Max(0, Index)];
        if (Street && cur.Sequence != null)
        {
            var seq = Shown.Where(p => p.Sequence == cur.Sequence).OrderBy(p => p.Taken).ToList();
            int i = seq.IndexOf(cur) + by;
            if (i >= 0 && i < seq.Count) { Show(Shown.IndexOf(seq[i])); return; }
        }
        Show(((Index + by) % Shown.Count + Shown.Count) % Shown.Count);
    }

    private void Thumbs()
    {
        _thumbs.Children.Clear();
        _thumbs.Margin = new Thickness(0, 12, 0, 0);
        foreach (var (ph, i) in Shown.Take(18).Select((p, i) => (p, i)))
        {
            var b = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(0), Margin = new Thickness(0, 0, 6, 6), Width = 102, Height = 70, ToolTip = ph.Title };
            try
            {
                var bi = new BitmapImage();
                bi.BeginInit(); bi.UriSource = new Uri(ph.ThumbUrl); bi.DecodePixelWidth = 200; bi.CacheOption = BitmapCacheOption.OnLoad; bi.EndInit();
                b.Content = new Border { CornerRadius = new CornerRadius(6), Width = 102, Height = 70, Background = new ImageBrush(bi) { Stretch = Stretch.UniformToFill } };
            }
            catch { continue; }
            int index = i;
            b.Click += (_, _) => Show(index);
            _thumbs.Children.Add(b);
        }
    }
}

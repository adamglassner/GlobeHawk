using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GlobeHawk.Models;
using GlobeHawk.Services;

namespace GlobeHawk.Views;

/// <summary>
/// Measure &amp; draw on a map or the globe: click to add points for a distance (a path), or switch to Area to
/// close the shape. Shows the length, area and perimeter as you go, each point's elevation and the climb along the
/// path (from Open-Meteo), with Undo, Clear and Copy.
/// </summary>
public sealed class MeasurePanel : UserControl
{
    private readonly GeoCanvas _canvas;
    private readonly GeoShape _shapeLine;
    private GeoShape _shape;
    private readonly TextBlock _big, _small;
    private readonly StackPanel _details = new();
    private readonly RadioButton _pathButton, _areaButton;
    private CancellationTokenSource? _cts;

    public List<GeoPoint> Points { get; } = [];
    public bool IsArea { get; private set; }
    public double Length => Geo.PathLength(IsArea && Points.Count > 2 ? [.. Points, Points[0]] : Points);
    public double AreaSqMeters => IsArea ? Geo.Area(Points) : 0;
    public string Summary => _big.Text;

    public MeasurePanel(GeoCanvas canvas, Action? back, bool compact = false)
    {
        _canvas = canvas;
        _shapeLine = _shape = new GeoShape { Points = Points, Color = "#E8710A", Width = 3, Dots = true };
        var root = new StackPanel();
        if (back != null) root.Children.Add(DirectionsPanel.BackLink("Maps", back));
        root.Children.Add(new TextBlock { Text = "Measure & draw", FontSize = compact ? 15 : 19, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 4) }.Also(t => { t.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont"); t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text"); }));
        root.Children.Add(Ui.Wrap("Click the map to add points. Drag to move the map as usual.", muted: true, size: 12.5).Also(t => t.Margin = new Thickness(0, 0, 0, 10)));

        var modes = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        _pathButton = new RadioButton { Style = Ui.S("ChipRadio"), Content = "Distance", GroupName = "Measure" + GetHashCode(), IsChecked = true };
        _areaButton = new RadioButton { Style = Ui.S("ChipRadio"), Content = "Area", GroupName = "Measure" + GetHashCode() };
        _pathButton.Checked += (_, _) => SetArea(false);
        _areaButton.Checked += (_, _) => SetArea(true);
        modes.Children.Add(_pathButton);
        modes.Children.Add(_areaButton);
        root.Children.Add(modes);

        _big = new TextBlock { FontSize = compact ? 20 : 24, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap };
        _big.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text");
        _small = Ui.Wrap("", muted: true, size: 12.5);
        root.Children.Add(_big);
        root.Children.Add(_small);

        var tools = new WrapPanel { Margin = new Thickness(0, 10, 0, 6) };
        tools.Children.Add(DirectionsPanel.SmallButton(Ic.Undo, "Undo", Undo));
        tools.Children.Add(DirectionsPanel.SmallButton(Ic.Delete, "Clear", Clear));
        tools.Children.Add(DirectionsPanel.SmallButton(Ic.Mountain, "Elevation", async () => await LoadElevation()));
        tools.Children.Add(DirectionsPanel.SmallButton(Ic.Copy, "Copy", () =>
        {
            try { Clipboard.SetText(AsText()); Toaster.Show("Measurement copied."); }
            catch { Toaster.Show("Couldn't copy right now. Try again."); }
        }));
        root.Children.Add(tools);
        root.Children.Add(_details);
        Content = root;

        canvas.Shapes.Add(_shape);
        canvas.MeasureMode = true;
        canvas.MapClicked += Add;
        Unloaded += (_, _) => Detach();
        Update();
    }

    /// <summary>Stops measuring and takes the shape off the map.</summary>
    public void Detach()
    {
        _cts?.Cancel();
        _canvas.MapClicked -= Add;
        _canvas.MeasureMode = false;
        _canvas.Shapes.Remove(_shape);
        _canvas.InvalidateVisual();
    }

    public void Add(GeoPoint p)
    {
        Points.Add(p);
        Update();
    }

    public void Undo()
    {
        if (Points.Count > 0) Points.RemoveAt(Points.Count - 1);
        Update();
    }

    public void Clear()
    {
        Points.Clear();
        Update();
    }

    public void SetArea(bool area)
    {
        IsArea = area;
        if ((area ? _areaButton : _pathButton).IsChecked != true) (area ? _areaButton : _pathButton).IsChecked = true;
        _canvas.Shapes.Remove(_shape);
        _shape = area ? new GeoShape { Points = Points, Color = "#E8710A", Width = 3, Dots = true, Closed = true, Fill = true } : _shapeLine;
        _canvas.Shapes.Add(_shape);
        Update();
    }

    private void Update()
    {
        _details.Children.Clear();
        if (Points.Count == 0)
        {
            _big.Text = IsArea ? "Click three or more points" : "Click two or more points";
            _small.Text = IsArea ? "The shape closes itself; the area updates as you add corners." : "Each click adds a point to the path.";
        }
        else if (IsArea)
        {
            _big.Text = Points.Count < 3 ? "Add more corners" : Geo.FormatArea(AreaSqMeters);
            _small.Text = $"Perimeter {Geo.FormatDistance(Length)} ({Length / 1000:N2} km) · {Points.Count} corners";
        }
        else
        {
            _big.Text = Points.Count < 2 ? "Add another point" : Geo.FormatDistance(Length);
            _small.Text = $"{Length / 1000:N2} km · {Points.Count} points" + (Points.Count > 1 ? $" · last leg {Geo.FormatDistance(Geo.Distance(Points[^2], Points[^1]))}" : "");
        }
        _canvas.InvalidateVisual();
    }

    private async Task LoadElevation()
    {
        if (Points.Count == 0) { Toaster.Show("Add a point first."); return; }
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        _details.Children.Clear();
        _details.Children.Add(Ui.Text("Looking up elevation…", muted: true, size: 12.5));
        var samples = !IsArea && Points.Count > 1 ? Elevation.Sample(Points, 60) : new List<GeoPoint>();
        var heights = await Elevation.LookupAsync(Points.Take(40).ToList(), cts.Token);
        double[]? profile = samples.Count > 0 ? await Elevation.LookupAsync(samples, cts.Token) : null;
        if (cts.IsCancellationRequested) return;
        _details.Children.Clear();
        if (heights == null) { _details.Children.Add(Ui.Wrap("Couldn't reach the elevation service (Open-Meteo). Check your internet connection.", muted: true, size: 12.5)); return; }
        ShowElevation(heights, profile);
    }

    /// <summary>Shows each point's height and, for a path, the climb and a small profile.</summary>
    public void ShowElevation(double[] heights, double[]? profile)
    {
        _details.Children.Clear();
        if (profile is { Length: > 1 })
        {
            double up = 0, down = 0;
            for (int i = 1; i < profile.Length; i++) { double d = profile[i] - profile[i - 1]; if (d > 0) up += d; else down -= d; }
            _details.Children.Add(Ui.Text($"Climb {Geo.FormatHeight(up)} · descent {Geo.FormatHeight(down)}", size: 13, weight: FontWeights.SemiBold).Also(t => t.Margin = new Thickness(0, 4, 0, 2)));
            _details.Children.Add(Ui.Text($"Highest {Elevation.FormatHeight(profile.Max())} · lowest {Elevation.FormatHeight(profile.Min())}", muted: true, size: 12));
            _details.Children.Add(Profile(profile));
        }
        _details.Children.Add(new TextBlock { Text = "POINTS", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 8, 0, 4) });
        for (int i = 0; i < Math.Min(heights.Length, Points.Count); i++)
            _details.Children.Add(Ui.Text($"{i + 1}.  {Geo.FormatCoordinates(Points[i])}  ·  {Elevation.FormatHeight(heights[i])}", size: 12));
        _details.Children.Add(Ui.Wrap("Elevation from Open-Meteo (Copernicus 90 m terrain).", muted: true, size: 11).Also(t => t.Margin = new Thickness(0, 6, 0, 0)));
    }

    private static FrameworkElement Profile(double[] h)
    {
        const double W = 320, H = 70;
        double min = h.Min(), max = Math.Max(h.Max(), min + 1);
        var geo = new StreamGeometry();
        using (var c = geo.Open())
        {
            c.BeginFigure(new Point(0, H), true, true);
            for (int i = 0; i < h.Length; i++) c.LineTo(new Point(i * W / (h.Length - 1), H - (h[i] - min) / (max - min) * (H - 6)), true, false);
            c.LineTo(new Point(W, H), true, false);
        }
        geo.Freeze();
        var path = new System.Windows.Shapes.Path { Data = geo, Stretch = Stretch.Fill, Height = H, Margin = new Thickness(0, 6, 0, 0), StrokeThickness = 1.5 };
        path.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Brush.AccentSoft");
        path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Brush.Accent");
        return path;
    }

    public string AsText()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(IsArea ? $"Area: {_big.Text} ({_small.Text})" : $"Distance: {_big.Text} ({_small.Text})");
        int n = 1;
        foreach (var p in Points) sb.AppendLine($"{n++}. {Geo.FormatCoordinates(p, 5)}");
        return sb.ToString();
    }
}

using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GlobeHawk.Models;
using GlobeHawk.Services;

namespace GlobeHawk.Views;

/// <summary>Sharing and printing: links anyone can open (OpenStreetMap), coordinates, a picture of the view and
/// printing, for a view, a place or a list.</summary>
public static class ShareUi
{
    private static string F(double v, int d = 5) => v.ToString("F" + d, CultureInfo.InvariantCulture);

    /// <summary>An OpenStreetMap link to a point at a zoom level (opens in any browser, with a marker).</summary>
    public static string Link(GeoPoint p, double zoom, bool marker = true) =>
        $"https://www.openstreetmap.org/{(marker ? $"?mlat={F(p.Lat)}&mlon={F(p.Lon)}" : "")}#map={Math.Clamp((int)Math.Round(zoom), 1, 19)}/{F(p.Lat)}/{F(p.Lon)}";

    /// <summary>Web map zoom for a camera radius (Earth radius in pixels).</summary>
    public static double ZoomFor(double radius) => Math.Log2(2 * Math.PI * radius / 256);

    public static string Coordinates(GeoPoint p) => $"{F(p.Lat, 6)}, {F(p.Lon, 6)}";

    public static bool Copy(string text, string what)
    {
        try { Clipboard.SetText(text); Toaster.Show($"{what} copied."); return true; }
        catch { Toaster.Show("Couldn't copy right now. Try again."); return false; }
    }

    /// <summary>The Share menu for a map or the globe.</summary>
    public static void ViewMenu(FrameworkElement anchor, GeoCanvas canvas)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Add(string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        var center = canvas.Camera.Center;
        double zoom = ZoomFor(canvas.Camera.Radius);
        Add("Copy link to this view", () => Copy(Link(center, zoom, marker: false), "Link"));
        Add("Copy coordinates of the center", () => Copy(Coordinates(center), "Coordinates"));
        menu.Items.Add(new Separator());
        Add("Save as picture…", () => SaveImageAs(canvas, "GlobeHawk view"));
        Add("Copy picture", () => { try { Clipboard.SetImage(Snapshot(canvas)); Toaster.Show("Picture copied."); } catch { Toaster.Show("Couldn't copy the picture."); } });
        Add("Print…   Ctrl+P", () => Print(canvas, "GlobeHawk"));
        menu.IsOpen = true;
    }

    /// <summary>The Share menu for a place.</summary>
    public static void PlaceMenu(FrameworkElement anchor, Place p)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Add(string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Add("Copy link", () => Copy(p.OsmUrl ?? Link(p.Point, Math.Min(18, ZoomFor(p.ViewRadius))), "Link"));
        Add("Copy coordinates", () => Copy(Coordinates(p.Point), "Coordinates"));
        Add("Copy name and address", () => Copy($"{p.Name}\n{p.Area}\n{Coordinates(p.Point)}", "Address"));
        Add("Save as KML (for Google Earth)…", () => ExportItems(p.Name, GeoFiles.FromPlaces([p])));
        menu.IsOpen = true;
    }

    /// <summary>Renders an element to a picture at screen resolution × 2.</summary>
    public static BitmapSource Snapshot(FrameworkElement e, double scale = 2)
    {
        int w = Math.Max(1, (int)(e.ActualWidth * scale)), h = Math.Max(1, (int)(e.ActualHeight * scale));
        var bmp = new RenderTargetBitmap(w, h, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, e.ActualWidth, e.ActualHeight));
            dc.DrawRectangle(new VisualBrush(e), null, new Rect(0, 0, e.ActualWidth, e.ActualHeight));
        }
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    public static void SavePng(FrameworkElement e, string path)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(Snapshot(e)));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    private static void SaveImageAs(FrameworkElement e, string name)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"{name} {DateTime.Now:yyyy-MM-dd h.mm tt}.png", Filter = "PNG picture|*.png",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };
        if (dlg.ShowDialog() != true) return;
        try { SavePng(e, dlg.FileName); Toaster.Show($"Saved {Path.GetFileName(dlg.FileName)}."); }
        catch (Exception ex) { Toaster.Show("Couldn't save the picture: " + ex.Message); }
    }

    /// <summary>Prints an element scaled to fit the page, with a title.</summary>
    public static void Print(FrameworkElement e, string title)
    {
        var dlg = new PrintDialog();
        if (dlg.ShowDialog() != true) return;
        try
        {
            double pw = dlg.PrintableAreaWidth, ph = dlg.PrintableAreaHeight;
            var img = Snapshot(e);
            double margin = 48, top = 80;
            double scale = Math.Min((pw - 2 * margin) / e.ActualWidth, (ph - top - margin) / e.ActualHeight);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                var face = new Typeface("Segoe UI Semibold");
                dc.DrawText(new FormattedText(title, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, 18, Brushes.Black, 1), new Point(margin, 32));
                dc.DrawText(new FormattedText($"Printed {DateTime.Now:MMMM d, yyyy h:mm tt} · Map data © OpenStreetMap contributors · imagery NASA GIBS", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 9, Brushes.Gray, 1), new Point(margin, 56));
                dc.DrawImage(img, new Rect(margin, top, e.ActualWidth * scale, e.ActualHeight * scale));
            }
            dlg.PrintVisual(visual, title);
            Toaster.Show("Sent to the printer.");
        }
        catch (Exception ex) { Toaster.Show("Couldn't print: " + ex.Message); }
    }

    /// <summary>Asks where to save, then writes KML, KMZ or GPX.</summary>
    public static void ExportItems(string name, IEnumerable<ProjectItem> items, string description = "")
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName = SafeName(name), Filter = "KML (Google Earth)|*.kml|KMZ (zipped KML)|*.kmz|GPX (GPS and fitness apps)|*.gpx",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog() != true) return;
        try { GeoFiles.Export(dlg.FileName, name, items, description); Toaster.Show($"Saved {Path.GetFileName(dlg.FileName)}."); }
        catch (Exception ex) { Toaster.Show("Couldn't save the file: " + ex.Message); }
    }

    public static string SafeName(string name)
    {
        var clean = new string(name.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.' ? c : ' ').ToArray()).Trim();
        return clean.Length > 0 ? clean : "GlobeHawk";
    }

    /// <summary>A simple question with a text box (names for lists, projects and tours). Null if cancelled.</summary>
    public static string? Ask(string title, string prompt, string initial = "", string ok = "OK")
    {
        if (SelfTest.IsRunning || Screenshots.IsRunning) return initial;
        var win = new Window
        {
            Title = title, Width = 420, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = Application.Current.MainWindow, ShowInTaskbar = false,
        };
        win.SetResourceReference(Control.BackgroundProperty, "Brush.Surface");
        var sp = new StackPanel { Margin = new Thickness(22) };
        sp.Children.Add(Ui.Text(prompt, size: 13.5, weight: FontWeights.SemiBold).Also(t => t.Margin = new Thickness(0, 0, 0, 10)));
        var box = new TextBox { Text = initial, Padding = new Thickness(10, 7, 10, 7) };
        sp.Children.Add(box);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var cancel = new Button { Style = Ui.S("GhostButton"), Content = "Cancel", IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        var okButton = new Button { Style = Ui.S("PrimaryButton"), Content = ok, IsDefault = true };
        okButton.Click += (_, _) => { win.DialogResult = true; };
        buttons.Children.Add(cancel);
        buttons.Children.Add(okButton);
        sp.Children.Add(buttons);
        win.Content = sp;
        win.Loaded += (_, _) => { box.Focus(); box.SelectAll(); SystemTheme.ApplyTitleBar(win, App.IsDark); };
        return win.ShowDialog() == true ? box.Text.Trim() : null;
    }

    /// <summary>Yes/no confirmation (deleting things). Always yes in automated runs.</summary>
    public static bool Confirm(string message, string title = "GlobeHawk") =>
        SelfTest.IsRunning || Screenshots.IsRunning ||
        MessageBox.Show(Application.Current.MainWindow, message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    /// <summary>Asks for a file to open. Null if cancelled.</summary>
    public static string? OpenFile(string filter, string title)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = filter, Title = title };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }
}

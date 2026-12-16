using System.Windows;
using System.Windows.Controls;
using GlobeHawk.Models;
using GlobeHawk.Services;

namespace GlobeHawk.Views;

/// <summary>
/// Offline maps: everything you look at is kept on this PC, "Work offline" uses only those saved maps, and
/// satellite imagery (NASA, which allows it) can be saved for a whole area ahead of time. Street, terrain, transit
/// and biking maps can't be downloaded in bulk under their providers' rules, so those are kept as you view them.
/// </summary>
public sealed class OfflineView : UserControl
{
    private readonly StackPanel _root = new();
    private CancellationTokenSource? _cts;
    private ProgressBar? _bar;
    private TextBlock? _status;

    public static readonly TileSource[] Downloadable = [TileSources.BlueMarble, TileSources.NightLights, TileSources.Borders, TileSources.Labels];

    public OfflineView()
    {
        Content = _root;
        Unloaded += (_, _) => _cts?.Cancel();
        Build();
    }

    public string StatusText => _status?.Text ?? "";

    private void Build()
    {
        _root.Children.Clear();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 20) };
        var tile = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 16, 0) };
        tile.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        tile.Child = Ui.Icon(Ic.Offline, 24, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center);
        header.Children.Add(tile);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "Offline maps", Style = Ui.S("PageTitle") });
        titles.Children.Add(new TextBlock { Text = "Use GlobeHawk without the internet: maps you've viewed, and satellite imagery saved ahead of time.", Style = Ui.S("Muted"), FontSize = 14, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
        header.Children.Add(titles);
        _root.Children.Add(header);

        // Work offline
        var off = new DockPanel();
        var box = new CheckBox { IsChecked = App.Settings.WorkOffline, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(box, "Work offline");
        box.Click += (_, _) => SetWorkOffline(box.IsChecked == true);
        DockPanel.SetDock(box, Dock.Right);
        off.Children.Add(box);
        var offTexts = new StackPanel();
        offTexts.Children.Add(Ui.Text("Work offline", size: 14, weight: FontWeights.SemiBold));
        offTexts.Children.Add(Ui.Wrap("Never download maps; show only what's saved on this PC (handy on a plane or a metered connection). Where nothing is saved, GlobeHawk's built-in world shows instead. Search, directions and nearby need the internet.", muted: true, size: 12.5));
        off.Children.Add(offTexts);
        _root.Children.Add(Ui.Card(off).Also(c => c.Margin = new Thickness(0, 0, 0, 18)));

        // Save an area
        _root.Children.Add(new TextBlock { Text = "SAVE AN AREA AHEAD OF TIME", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 0, 0, 8) });
        var save = new StackPanel();
        save.Children.Add(Ui.Wrap("Saves NASA satellite imagery, night lights, borders and place names for what's on screen in Earth or Maps right now (down to city detail). Move the map to where you're going first.", size: 13));
        var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(DirectionsPanel.SmallButton(Ic.Download, "Save what's on screen", async () => await SaveViewAsync()));
        buttons.Children.Add(DirectionsPanel.SmallButton(Ic.Globe, "Save the whole world (low detail)", async () => await SaveWorldAsync()));
        buttons.Children.Add(DirectionsPanel.SmallButton(Ic.Dismiss, "Stop", () => _cts?.Cancel()));
        save.Children.Add(buttons);
        _bar = new ProgressBar { Height = 6, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
        save.Children.Add(_bar);
        _status = Ui.Wrap("", muted: true, size: 12.5).Also(t => t.Margin = new Thickness(0, 6, 0, 0));
        save.Children.Add(_status);
        save.Children.Add(Ui.Wrap("Street, terrain, transit and biking maps can't be downloaded in bulk: OpenStreetMap and the other free map servers don't allow it. Those are kept as you look at them, so browse an area once (zooming in where you'll need detail) while you're online.", muted: true, size: 12).Also(t => t.Margin = new Thickness(0, 10, 0, 0)));
        _root.Children.Add(Ui.Card(save).Also(c => c.Margin = new Thickness(0, 0, 0, 18)));

        // What's saved
        _root.Children.Add(new TextBlock { Text = "SAVED ON THIS PC", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 0, 0, 8) });
        var saved = new StackPanel();
        var sizes = TileService.CacheBySource();
        if (sizes.Count == 0) saved.Children.Add(Ui.Wrap("No maps saved yet. They're saved automatically as you look around.", muted: true, size: 12.5));
        foreach (var (name, bytes) in sizes.OrderByDescending(kv => kv.Value))
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            row.Children.Add(Ui.Text(Size(bytes), muted: true, size: 12.5).Also(t => DockPanel.SetDock(t, Dock.Right)));
            row.Children.Add(Ui.Text(name, size: 13));
            saved.Children.Add(row);
        }
        var clear = DirectionsPanel.SmallButton(Ic.Delete, "Delete saved maps…", () =>
        {
            if (!ShareUi.Confirm("Delete all saved maps from this PC? They'll download again as you look around (unless you're working offline).")) return;
            TileService.ClearDisk();
            Build();
        }).Also(b => { b.HorizontalAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(0, 10, 0, 0); });
        saved.Children.Add(Ui.Text($"Total {Size(sizes.Values.Sum())}", size: 13, weight: FontWeights.SemiBold).Also(t => t.Margin = new Thickness(0, 6, 0, 0)));
        saved.Children.Add(clear);
        _root.Children.Add(Ui.Card(saved));
    }

    private static string Size(long bytes) => bytes < 1024 * 1024 ? $"{bytes / 1024.0:N0} KB" : bytes < 1024L * 1024 * 1024 ? $"{bytes / 1048576.0:N1} MB" : $"{bytes / 1073741824.0:N2} GB";

    public void SetWorkOffline(bool on)
    {
        App.Settings.WorkOffline = on;
        App.Settings.Save();
        TileService.ClearMemory();
        Toaster.Show(on ? "Working offline: only maps saved on this PC are shown." : "Back online: maps download again.");
    }

    /// <summary>The tiles that would be saved for an area (all four layers), up to zoom 8.</summary>
    public static List<(TileSource Source, int Z, int X, int Y)> PlanArea(double west, double south, double east, double north, int maxZoom = 8)
    {
        var list = new List<(TileSource, int, int, int)>();
        foreach (var src in Downloadable)
            foreach (var t in TileService.TilesFor(west, south, east, north, 0, Math.Min(maxZoom, src.MaxZoom)))
                list.Add((src, t.Z, t.X, t.Y));
        return list;
    }

    private Task SaveViewAsync()
    {
        var cam = MainWindow.Instance?.Camera;
        if (cam == null) return Task.CompletedTask;
        // About the visible area of a 1,400 × 900 window around the camera.
        double mpp = cam.MetersPerPixel, halfW = 700 * mpp, halfH = 450 * mpp;
        double dLat = halfH / 111_320, dLon = halfW / (111_320 * Math.Max(0.05, Math.Cos(Geo.Rad(cam.Center.Lat))));
        if (dLon > 180) return SaveWorldAsync();
        return RunAsync(PlanArea(cam.Center.Lon - dLon, Math.Max(-85, cam.Center.Lat - dLat), cam.Center.Lon + dLon, Math.Min(85, cam.Center.Lat + dLat)), "this area");
    }

    private Task SaveWorldAsync() => RunAsync(PlanArea(-180, -85, 179.999, 85, 4), "the whole world");

    /// <summary>Downloads the planned tiles with a progress bar. Returns how many were saved.</summary>
    public async Task<int> RunAsync(List<(TileSource Source, int Z, int X, int Y)> plan, string what)
    {
        if (App.Settings.WorkOffline) { _status!.Text = "Turn off Work offline to save maps."; return 0; }
        if (plan.Count > 6000) { _status!.Text = $"That's {plan.Count:N0} images, too many at once. Zoom in to a smaller area first."; return 0; }
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        _bar!.Visibility = Visibility.Visible;
        _bar.Maximum = plan.Count;
        _bar.Value = 0;
        int saved = 0, done = 0;
        try
        {
            foreach (var group in plan.GroupBy(p => p.Source))
            {
                var tiles = group.Select(p => (p.Z, p.X, p.Y)).ToList();
                int before = done;
                saved += await TileService.SaveAreaAsync(group.Key, tiles, new Progress<int>(n => { _bar.Value = before + n; _status!.Text = $"Saving {what}: {before + n:N0} of {plan.Count:N0}…"; }), cts.Token);
                done += tiles.Count;
            }
            _status!.Text = $"Saved {what}: {saved:N0} new images ({plan.Count - saved:N0} were already saved or unavailable).";
        }
        catch (OperationCanceledException) { _status!.Text = $"Stopped. {saved:N0} images were saved."; }
        _bar.Visibility = Visibility.Collapsed;
        return saved;
    }
}

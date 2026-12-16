using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using GlobeHawk.Models;
using GlobeHawk.Services;

namespace GlobeHawk.Views;

/// <summary>Pieces shared by the Earth, Maps and Saved pages: the search field and the place card.</summary>
public static class PlaceUi
{
    /// <summary>A search box: sample places and cities show at once, then any address, business or place from
    /// OpenStreetMap after a short pause in typing. Enter picks the first result.</summary>
    public sealed class SearchField : Grid
    {
        private readonly TextBox _box;
        private readonly Popup _popup;
        private readonly StackPanel _results;
        private readonly Action<SearchHit> _picked;
        private readonly Func<GeoPoint?>? _near;
        private readonly System.Windows.Threading.DispatcherTimer _debounce;
        private CancellationTokenSource? _cts;
        private List<Place> _online = [];
        private string _onlineFor = "";
        private bool _searching;

        public SearchField(string placeholder, Action<SearchHit> picked, Func<GeoPoint?>? near = null)
        {
            _picked = picked;
            _near = near;
            _box = new TextBox { Padding = new Thickness(36, 9, 30, 9), FontSize = 14 };
            System.Windows.Automation.AutomationProperties.SetName(_box, placeholder);
            Children.Add(_box);
            var hint = Ui.Text(placeholder, muted: true, size: 14);
            hint.IsHitTestVisible = false;
            hint.Margin = new Thickness(38, 0, 30, 0);
            Children.Add(hint);
            Children.Add(Ui.Icon(Ic.Search, 16, "Brush.TextMuted").Also(i => { i.HorizontalAlignment = HorizontalAlignment.Left; i.Margin = new Thickness(12, 0, 0, 0); i.IsHitTestVisible = false; }));
            var clear = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(6), MinHeight = 24, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 4, 0), Visibility = Visibility.Collapsed, Content = Ui.Icon(Ic.Dismiss, 11), ToolTip = "Clear" };
            clear.Click += (_, _) => { _box.Text = ""; _box.Focus(); };
            Children.Add(clear);

            _results = new StackPanel();
            var card = new Border { Style = Ui.S("Card"), Padding = new Thickness(6), Child = new ScrollViewer { MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _results } };
            card.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Opacity = 0.22 };
            _popup = new Popup { PlacementTarget = _box, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4, Child = card };

            _debounce = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(380) };
            _debounce.Tick += async (_, _) => { _debounce.Stop(); await SearchOnlineAsync(); };

            _box.TextChanged += (_, _) =>
            {
                hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                clear.Visibility = _box.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
                _debounce.Stop();
                if (_quiet) return;
                if (_box.Text.Trim().Length >= 2 && _box.Text.Trim() != _onlineFor) { _searching = true; _debounce.Start(); }
                else _searching = false;
                ShowResults();
            };
            _box.PreviewKeyDown += async (_, e) =>
            {
                if (e.Key == Key.Escape) { _popup.IsOpen = false; e.Handled = true; return; }
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                if (_searching) { _debounce.Stop(); await SearchOnlineAsync(); }
                var first = Hits().FirstOrDefault();
                if (first != null) Pick(first);
                else Toaster.Show($"Nothing found for \"{_box.Text.Trim()}\". Check the spelling or try a nearby town.");
            };
            _box.GotKeyboardFocus += (_, _) => ShowResults();
            Unloaded += (_, _) => { _debounce.Stop(); _cts?.Cancel(); };
        }

        public string Text { get => _box.Text; set => _box.Text = value; }

        private bool _quiet;
        /// <summary>Sets the text without searching or opening the results (a stop chosen elsewhere).</summary>
        public void SetQuietly(string text)
        {
            _quiet = true;
            try { _box.Text = text; _onlineFor = text.Trim(); }
            finally { _quiet = false; }
        }
        public new void Focus() { _box.Focus(); Keyboard.Focus(_box); }
        public int ResultCount => Hits().Count();

        /// <summary>Runs the online search now (self-test, and Enter before the pause is over).</summary>
        public async Task SearchOnlineAsync()
        {
            string text = _box.Text.Trim();
            _cts?.Cancel();
            var cts = _cts = new CancellationTokenSource();
            if (text.Length < 2) { _searching = false; return; }
            _searching = true;
            ShowResults();
            try
            {
                var found = await GeoSearch.SearchAsync(text, _near?.Invoke(), cts.Token);
                if (cts.IsCancellationRequested || _box.Text.Trim() != text) return;
                _online = found;
                _onlineFor = text;
            }
            catch (OperationCanceledException) { return; }
            _searching = false;
            ShowResults();
        }

        /// <summary>Sample places and cities first, then online results (without repeating a name).</summary>
        private IEnumerable<SearchHit> Hits()
        {
            var labels = (_box.Text.Trim().Length == 0 ? Library.SortedLabels : Library.FindLabels(_box.Text))
                .Select(l => Library.LabelPlaces.FirstOrDefault(p => p.Id == "label:" + l.Id) ?? l.AsPlace())
                .Select(p => new SearchHit(p.Name, p.Area, p.Point, p.ViewRadius, p));
            if (_box.Text.Trim().Length == 0) return labels;
            var local = labels.Concat(SamplePlaces.Search(_box.Text).Take(5)).ToList();
            var names = new HashSet<string>(local.Select(h => h.Name), StringComparer.OrdinalIgnoreCase);
            var online = _onlineFor == _box.Text.Trim()
                ? _online.Where(p => names.Add(p.Name)).Select(p => new SearchHit(p.Name, p.Area, p.Point, p.ViewRadius, p))
                : Enumerable.Empty<SearchHit>();
            return local.Concat(online);
        }

        private void ShowResults()
        {
            _results.Children.Clear();
            if (_box.Text.Trim().Length == 0 && (Library.Labels.Count == 0 || !_box.IsKeyboardFocused)) { _popup.IsOpen = false; return; }
            var hits = Hits().Take(12).ToList();
            foreach (var hit in hits)
            {
                var row = new DockPanel();
                string glyph = hit.Place?.Glyph ?? Ic.Buildings;
                row.Children.Add(Ui.Icon(glyph, 16, "Brush.Accent").Also(i => { i.Margin = new Thickness(0, 0, 12, 0); DockPanel.SetDock(i, Dock.Left); }));
                var texts = new StackPanel();
                texts.Children.Add(Ui.Text(hit.Name, size: 13.5, weight: FontWeights.SemiBold).Also(t => t.TextTrimming = TextTrimming.CharacterEllipsis));
                texts.Children.Add(Ui.Text(hit.Detail, muted: true, size: 12).Also(t => t.TextTrimming = TextTrimming.CharacterEllipsis));
                row.Children.Add(texts);
                var b = new Button { Style = Ui.S("BaseButton"), Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 7, 10, 7), Width = Math.Max(300, ActualWidth - 14) };
                var h = hit;
                b.Click += (_, _) => Pick(h);
                _results.Children.Add(b);
            }
            string footer = _box.Text.Trim().Length == 0 ? "Your labeled places (set Home, Work and your own names from a place card's Save button or by right-clicking the map)"
                : _searching ? "Searching OpenStreetMap…"
                : hits.Count == 0 ? (GeoSearch.Offline ? $"No sample places or cities match \"{_box.Text.Trim()}\"." : $"Nothing found for \"{_box.Text.Trim()}\". Check the spelling, or connect to the internet to search everywhere.")
                : "Search by OpenStreetMap";
            _results.Children.Add(Ui.Wrap(footer, muted: true, size: 11.5).Also(t => { t.Margin = new Thickness(10, 6, 10, 4); t.MaxWidth = Math.Max(280, ActualWidth - 30); }));
            _popup.IsOpen = true;
        }

        private void Pick(SearchHit hit)
        {
            _popup.IsOpen = false;
            _debounce.Stop();
            _cts?.Cancel();
            _onlineFor = hit.Name;
            _box.Text = hit.Name;
            _picked(hit);
        }
    }

    /// <summary>The card for a selected place: banner, name, actions, facts, description and coordinates.
    /// <paramref name="otherView"/> is "Maps" on the Earth page and "Earth" on the Maps page.</summary>
    public static FrameworkElement PlaceCard(Place p, string otherView, Action openOther, Action? close)
    {
        var root = new StackPanel();

        // Banner: the place's color with its icon (real photos come later)
        var banner = new Grid { Height = 118 };
        var bg = new Border { CornerRadius = new CornerRadius(12) };
        var color = GeoPalette.C(p.Color);
        bg.Background = new LinearGradientBrush(color, Color.FromRgb((byte)(color.R * 0.45), (byte)(color.G * 0.45), (byte)(color.B * 0.55)), 35);
        banner.Children.Add(bg);
        banner.Children.Add(new TextBlock { Text = p.Glyph, Style = Ui.S("Icon"), FontSize = 44, Foreground = Brushes.White, Opacity = 0.92, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        var photoBox = new Border { CornerRadius = new CornerRadius(12), Visibility = Visibility.Collapsed };
        banner.Children.Add(photoBox);
        var creditText = new TextBlock { Foreground = Brushes.White, FontSize = 10.5, TextTrimming = TextTrimming.CharacterEllipsis };
        var credit = new Button
        {
            Style = Ui.S("BaseButton"), Background = new SolidColorBrush(Color.FromArgb(0x88, 0, 0, 0)), Padding = new Thickness(8, 3, 8, 3), MinHeight = 0,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8), MaxWidth = 330,
            Content = creditText, Visibility = Visibility.Collapsed, ToolTip = "Open this photo on Wikimedia Commons",
        };
        banner.Children.Add(credit);
        var strip = new WrapPanel { Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
        GeoPhoto? shown = null;
        credit.Click += (_, _) => { if (shown != null) OpenUrl(shown.PageUrl); };
        void ShowPhoto(GeoPhoto ph)
        {
            shown = ph;
            try
            {
                var img = new System.Windows.Media.Imaging.BitmapImage();
                img.BeginInit();
                img.UriSource = new Uri(ph.ThumbUrl);
                img.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                img.EndInit();
                photoBox.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill };
                photoBox.Visibility = Visibility.Visible;
                creditText.Text = $"Photo: {ph.Credit}{(ph.License.Length > 0 ? " · " + ph.License : "")} · Wikimedia Commons";
                credit.Visibility = Visibility.Visible;
            }
            catch { }
        }
        if (App.Settings.PlacePhotos && !Photos.Offline)
        {
            double radius = p.Kind switch { PlaceKind.Park or PlaceKind.Nature => 4000, PlaceKind.City => 2500, PlaceKind.Business or PlaceKind.Address => 250, _ => 600 };
            root.Loaded += async (_, _) =>
            {
                if (strip.Tag != null) return;
                strip.Tag = "loaded";
                var photos = await Photos.NearAsync(p.Point, radius, 12);
                if (photos.Count == 0) return;
                ShowPhoto(photos[0]);
                foreach (var ph in photos.Take(6))
                {
                    var thumb = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(0), Margin = new Thickness(0, 0, 6, 6), Width = 58, Height = 44, ToolTip = ph.Title };
                    try
                    {
                        var bi = new System.Windows.Media.Imaging.BitmapImage();
                        bi.BeginInit(); bi.UriSource = new Uri(ph.ThumbUrl); bi.DecodePixelWidth = 120; bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; bi.EndInit();
                        thumb.Content = new Border { CornerRadius = new CornerRadius(6), Width = 58, Height = 44, Background = new ImageBrush(bi) { Stretch = Stretch.UniformToFill } };
                    }
                    catch { continue; }
                    var target = ph;
                    thumb.Click += (_, _) => ShowPhoto(target);
                    strip.Children.Add(thumb);
                }
                strip.Visibility = strip.Children.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            };
        }
        if (close != null)
        {
            var x = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(7), MinHeight = 28, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6), Foreground = Brushes.White, Content = Ui.Icon(Ic.Dismiss, 12).Also(i => i.Foreground = Brushes.White), ToolTip = "Close" };
            System.Windows.Automation.AutomationProperties.SetName(x, "Close");
            x.Click += (_, _) => close();
            banner.Children.Add(x);
        }
        root.Children.Add(banner);
        root.Children.Add(strip);

        root.Children.Add(new TextBlock { Text = p.Name, FontSize = 20, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 2) }
            .Also(t => { t.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont"); t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text"); }));
        root.Children.Add(Ui.Wrap(p.Area, muted: true, size: 13));
        var chips = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        chips.Children.Add(Ui.Chip(p.KindText, p.Glyph).Also(c => c.Margin = new Thickness(0, 0, 6, 0)));
        if (p.Kind is not (PlaceKind.Home or PlaceKind.Work or PlaceKind.Labeled) && Library.LabelFor(p) is { } labeled)
            chips.Children.Add(Ui.Chip(labeled.Label, labeled.Glyph));
        root.Children.Add(chips);

        // Actions (Google Maps style round buttons)
        var actions = new UniformGrid { Rows = 1, Margin = new Thickness(-4, 14, -4, 4) };
        actions.Children.Add(RoundAction(Ic.Directions, "Directions", () => MainWindow.Instance?.DirectionsTo(p), primary: true));
        actions.Children.Add(RoundAction(Ic.Bookmark, Library.ListsWith(p).Any() ? "Saved" : "Save", b => SaveMenu(b, p)));
        actions.Children.Add(RoundAction(otherView == "Earth" ? Ic.Globe : Ic.Map, otherView, openOther));
        actions.Children.Add(RoundAction(Ic.Food, "Nearby", () => MainWindow.Instance?.NearbyAround(p.Point)));
        actions.Children.Add(RoundAction(Ic.Share, "Share", b => ShareUi.PlaceMenu(b, p)));
        root.Children.Add(actions);

        root.Children.Add(Ui.Separator(false));
        if (p.Facts.Length > 0)
        {
            var facts = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            facts.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            facts.ColumnDefinitions.Add(new ColumnDefinition());
            int r = 0;
            foreach (var f in p.Facts)
            {
                var parts = f.Split('|');
                facts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                facts.Children.Add(Ui.Text(parts[0], muted: true, size: 12.5).Also(t => t.Margin = new Thickness(0, 3, 14, 3)).At(0, r));
                facts.Children.Add(Ui.Text(parts.Length > 1 ? parts[1] : "", size: 12.5, weight: FontWeights.SemiBold).At(1, r));
                r++;
            }
            root.Children.Add(facts);
        }
        root.Children.Add(Ui.Wrap(p.Description, size: 13, lineHeight: 19));

        var coords = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var copy = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(7), MinHeight = 28, Content = Ui.Icon(Ic.Copy, 13), ToolTip = "Copy coordinates" };
        System.Windows.Automation.AutomationProperties.SetName(copy, "Copy coordinates");
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(Geo.FormatCoordinates(p.Point, 5)); Toaster.Show("Coordinates copied."); }
            catch { Toaster.Show("Couldn't copy right now. Try again."); }
        };
        DockPanel.SetDock(copy, Dock.Right);
        coords.Children.Add(copy);
        coords.Children.Add(Ui.Icon(Ic.Location, 14, "Brush.TextMuted").Also(i => { i.Margin = new Thickness(0, 0, 8, 0); DockPanel.SetDock(i, Dock.Left); }));
        coords.Children.Add(Ui.Text(Geo.FormatCoordinates(p.Point), muted: true, size: 12.5));
        root.Children.Add(coords);
        var more = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        var sv = new Button { Style = Ui.S("LinkButton"), Padding = new Thickness(0), Margin = new Thickness(0, 0, 16, 0), Content = "Street View here ›" };
        sv.Click += (_, _) => MainWindow.Instance?.StreetViewAt(p.Point);
        more.Children.Add(sv);
        root.Children.Add(more);
        if (p.OsmUrl is string osm)
        {
            var link = new Button { Style = Ui.S("LinkButton"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(0), Margin = new Thickness(0, 6, 0, 0), Content = "View on OpenStreetMap ↗" };
            link.Click += (_, _) =>
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(osm) { UseShellExecute = true }); }
                catch { Toaster.Show("Couldn't open the browser."); }
            };
            root.Children.Add(link);
        }
        return root;
    }

    private static void OpenUrl(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { Toaster.Show("Couldn't open the browser."); }
    }

    /// <summary>The Save menu: tick the lists the place is in, or start a new list with it.</summary>
    public static void SaveMenu(FrameworkElement anchor, Place p)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        foreach (var l in Library.Lists)
        {
            var item = new MenuItem { Header = l.Name, IsCheckable = true, IsChecked = Library.Contains(l, p) };
            var list = l;
            item.Click += (_, _) => Toaster.Show(Library.Toggle(list, p) ? $"Saved to {list.Name}." : $"Removed from {list.Name}.");
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        foreach (var item in LabelItems(p)) menu.Items.Add(item);
        menu.Items.Add(new Separator());
        var add = new MenuItem { Header = "New list…" };
        add.Click += (_, _) =>
        {
            if (ShareUi.Ask("New list", "Name the new list", "My places") is string name)
            {
                var l = Library.NewList(name);
                Library.Toggle(l, p);
                Toaster.Show($"Saved to {l.Name}.");
            }
        };
        menu.Items.Add(add);
        menu.IsOpen = true;
    }

    /// <summary>Menu items to label a place: Home, Work, a name of your own, or take the label off.</summary>
    public static IEnumerable<MenuItem> LabelItems(Place p)
    {
        var current = Library.LabelFor(p);
        string address = p.Kind is PlaceKind.Home or PlaceKind.Work or PlaceKind.Labeled ? p.Area
            : p.Kind == PlaceKind.Address ? p.Name + (p.Area.Length > 0 ? ", " + p.Area : "") : p.Name + (p.Area.Length > 0 ? " · " + p.Area : "");
        MenuItem Item(string header, Action click)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => click();
            return item;
        }
        void Set(PlaceLabelKind kind, string name)
        {
            var l = Library.SetLabel(kind, name, p.Point, address);
            Toaster.Show($"{p.Name} is now {(kind == PlaceLabelKind.Custom ? $"labeled \"{l.Label}\"" : "your " + l.Label.ToLowerInvariant())}.");
        }
        if (current?.Kind != PlaceLabelKind.Home) yield return Item(Library.Home == null ? "Set as Home" : "Set as Home (instead)", () => Set(PlaceLabelKind.Home, "Home"));
        if (current?.Kind != PlaceLabelKind.Work) yield return Item(Library.Work == null ? "Set as Work" : "Set as Work (instead)", () => Set(PlaceLabelKind.Work, "Work"));
        yield return Item(current == null ? "Label this place… (Parents' house, Gym…)" : "Add another label…", () =>
        {
            if (ShareUi.Ask("Label this place", $"What do you call {p.Name}?", "", "Save") is { Length: > 0 } name) Set(PlaceLabelKind.Custom, name);
        });
        if (current != null)
        {
            if (current.Kind == PlaceLabelKind.Custom)
                yield return Item($"Rename \"{current.Label}\"…", () =>
                {
                    if (ShareUi.Ask("Rename label", "New name", current.Label, "Rename") is { Length: > 0 } name) Library.Rename(current, name);
                });
            yield return Item($"Remove the \"{current.Label}\" label", () => { Library.Delete(current); Toaster.Show($"Removed the {current.Label} label."); });
        }
    }

    private static Button RoundAction(string glyph, string label, Action click, bool primary = false) => RoundAction(glyph, label, _ => click(), primary);

    private static Button RoundAction(string glyph, string label, Action<Button> click, bool primary = false)
    {
        var sp = new StackPanel();
        var circle = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(20), HorizontalAlignment = HorizontalAlignment.Center, BorderThickness = new Thickness(primary ? 0 : 1) };
        circle.SetResourceReference(Border.BackgroundProperty, primary ? "Brush.Accent" : "Brush.Surface");
        circle.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        circle.Child = Ui.Icon(glyph, 17, primary ? "Brush.AccentText" : "Brush.Accent").Also(i => { i.HorizontalAlignment = HorizontalAlignment.Center; i.VerticalAlignment = VerticalAlignment.Center; });
        sp.Children.Add(circle);
        sp.Children.Add(Ui.Text(label, size: 11.5).Also(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 5, 0, 0); t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Accent"); }));
        var b = new Button { Style = Ui.S("BaseButton"), Content = sp, Padding = new Thickness(2, 6, 2, 4) };
        System.Windows.Automation.AutomationProperties.SetName(b, label);
        b.Click += (_, _) => click(b);
        return b;
    }

    /// <summary>A compact clickable row for a place (lists, tours, saved).</summary>
    public static Button PlaceRow(Place p, string? right, Action click, int? number = null)
    {
        var row = new DockPanel();
        var badge = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 12, 0), Background = GeoPalette.B(p.Color) };
        badge.Child = number is int n
            ? new TextBlock { Text = n.ToString(), Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            : new TextBlock { Text = p.Glyph, Style = Ui.S("Icon"), Foreground = Brushes.White, FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(badge, Dock.Left);
        row.Children.Add(badge);
        if (right != null) row.Children.Add(Ui.Text(right, muted: true, size: 12).Also(t => { t.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(t, Dock.Right); }));
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(Ui.Text(p.Name, size: 13.5, weight: FontWeights.SemiBold));
        texts.Children.Add(Ui.Text(p.Area, muted: true, size: 12));
        row.Children.Add(texts);
        var b = new Button { Style = Ui.S("BaseButton"), Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8, 6, 8, 6) };
        System.Windows.Automation.AutomationProperties.SetName(b, p.Name);
        b.Click += (_, _) => click();
        return b;
    }
}

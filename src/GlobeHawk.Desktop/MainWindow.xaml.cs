using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using GlobeHawk.Models;
using GlobeHawk.Services;
using GlobeHawk.Views;

namespace GlobeHawk;

public partial class MainWindow : Window
{
    public static MainWindow? Instance { get; private set; }

    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(2.6) };

    /// <summary>Where Earth and Maps are looking; shared so switching pages keeps your place.</summary>
    public Camera Camera { get; } = new();

    public MainWindow()
    {
        InitializeComponent();
        Instance = this;
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); HideToast(); };

        var s = App.Settings;
        if (s.CameraLon is double lon && s.CameraLat is double lat && s.CameraRadius is double r && !SelfTest.IsRunning && !Screenshots.IsRunning)
            Camera.Set(new GeoPoint(lon, lat), r);

        NavList.ItemsSource = ModuleCatalog.Sidebar;
        BuildLists();

        App.ThemeChanged += OnThemeChanged;
        SourceInitialized += (_, _) => SystemTheme.ApplyTitleBar(this, App.IsDark);
        UpdateThemeButton();
        RestorePlacement();

        Loaded += async (_, _) =>
        {
            if (SelfTest.IsRunning) { Application.Current.Shutdown(await SelfTest.RunAsync(this)); return; }
            if (Screenshots.IsRunning) { Application.Current.Shutdown(await Screenshots.RunAsync(this)); return; }
        };

        GoTo(App.StartPage ?? "home");
    }

    // ----- Navigation -----

    private string? _currentKey;
    private bool _selecting;

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (_selecting) return; // GoTo is choosing the page itself
        if (sender is FrameworkElement { DataContext: ModuleInfo module } && module.Key != _currentKey)
            Show(module);
    }

    /// <summary>Selects a sidebar section (or Settings) by key. <paramref name="force"/> rebuilds the page even if it's showing.</summary>
    public void GoTo(string key, bool force = false)
    {
        var module = ModuleCatalog.Find(key) ?? ModuleCatalog.Home;
        _selecting = true;
        try
        {
            if (module == ModuleCatalog.Settings)
                foreach (var m in ModuleCatalog.Sidebar) m.IsSelected = false;
            else
                module.IsSelected = true;
        }
        finally { _selecting = false; }
        if (force || _currentKey != module.Key) Show(module);
    }

    private void Show(ModuleInfo module)
    {
        _currentKey = module.Key;
        FrameworkElement page = module.Key switch
        {
            "home" => new HomeView(),
            "earth" => new EarthView(Camera),
            "maps" => new MapsView(Camera),
            "saved" => new SavedView(),
            "holidays" => new HolidaysView(),
            "layers" => new LayersView(),
            "directions" or "nearby" or "measure" => MapsWith(module.Key),
            _ => new ComingSoonView(module),
        };
        SetPage(page);
    }

    public object? CurrentPage => PageHost.Content is ScrollViewer { Content: ContentControl { Content: var inner } } ? inner : PageHost.Content;

    private void SetPage(FrameworkElement page)
    {
        // Earth and Maps fill the window; every other page scrolls with the usual Hawkline margins.
        FrameworkElement host = page is EarthView or MapsView or HolidaysView
            ? page
            : new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(40, 32, 40, 36),
                Focusable = false,
                Content = new ContentControl { MaxWidth = 1240, Content = page, Focusable = false },
            };
        PageHost.Content = host;
        if (SelfTest.IsRunning || Screenshots.IsRunning) return;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        host.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
        PageShift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
            new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
    }

    /// <summary>Runs <paramref name="action"/> once the new page has been laid out, so flights animate.</summary>
    private void AfterLayout(Action action) => Dispatcher.BeginInvoke(action, DispatcherPriority.Loaded);

    /// <summary>Opens Earth and flies to a place.</summary>
    public void ShowOnEarth(Place place)
    {
        GoTo("earth");
        if (CurrentPage is EarthView earth)
        {
            earth.Globe.Selected = place;
            AfterLayout(() => earth.Globe.FlyTo(place));
        }
    }

    /// <summary>Opens Maps and flies to a place.</summary>
    public void ShowOnMap(Place place)
    {
        GoTo("maps");
        if (CurrentPage is MapsView maps)
        {
            maps.Map.Selected = place;
            AfterLayout(() => maps.Map.FlyTo(place));
        }
    }

    private MapsView MapsWith(string tool)
    {
        var maps = new MapsView(Camera);
        if (tool == "directions") maps.ShowDirections();
        else if (tool == "nearby") maps.ShowNearby();
        else maps.ShowMeasure();
        return maps;
    }

    /// <summary>Directions to a place (on the Maps page you're on, or a new one).</summary>
    public void DirectionsTo(Place place)
    {
        if (CurrentPage is not MapsView) GoTo("directions");
        if (CurrentPage is MapsView maps) _ = maps.ShowDirections().SetTrip(null, null, place.Name, place.Point);
    }

    /// <summary>Explore nearby around a point.</summary>
    public void NearbyAround(GeoPoint at)
    {
        if (CurrentPage is not MapsView) GoTo("nearby");
        if (CurrentPage is MapsView maps)
        {
            maps.Map.Selected = null;
            maps.ShowNearby();
            AfterLayout(() => maps.Map.FlyTo(at, Math.Max(maps.Map.Camera.Radius, 600_000)));
        }
    }

    /// <summary>Opens Maps with a saved list in the panel and every place in view.</summary>
    public void ShowListOnMap(SavedList list)
    {
        GoTo("maps");
        if (CurrentPage is MapsView maps) AfterLayout(() => maps.ShowList(list));
    }

    /// <summary>Opens Earth and plays a tour.</summary>
    public void PlayOnEarth(Tour tour)
    {
        GoTo("earth");
        if (CurrentPage is EarthView earth) AfterLayout(() => earth.PlayTour(tour));
    }

    /// <summary>Puts the cursor in the search box: Earth's if you're there, otherwise Maps'.</summary>
    public void FocusSearch()
    {
        if (CurrentPage is not EarthView and not MapsView) GoTo("maps");
        AfterLayout(() =>
        {
            if (CurrentPage is EarthView e) e.SearchBox.Focus();
            else if (CurrentPage is MapsView m) m.SearchBox.Focus();
        });
    }

    private void BuildLists()
    {
        ListsPanel.Children.Clear();
        foreach (var l in SamplePlaces.Lists)
        {
            var row = new DockPanel();
            var count = new TextBlock { Text = l.Places.Count.ToString(), FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
            count.SetResourceReference(TextBlock.ForegroundProperty, "Brush.SidebarMuted");
            DockPanel.SetDock(count, Dock.Right);
            row.Children.Add(count);
            row.Children.Add(new Border { Width = 18, Margin = new Thickness(0, 0, 12, 0), Child = Ui.Dot(l.Color, 10).Also(d => d.HorizontalAlignment = HorizontalAlignment.Center) });
            row.Children.Add(new TextBlock { Text = l.Name, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var b = new Button
            {
                Style = (Style)FindResource("SidebarButton"), Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(14, 8, 14, 8), ToolTip = $"{l.Name}: {l.Note}",
            };
            System.Windows.Automation.AutomationProperties.SetName(b, l.Name);
            var target = l;
            b.Click += (_, _) => ShowListOnMap(target);
            ListsPanel.Children.Add(b);
        }
    }

    // ----- Sidebar buttons -----

    private void New_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = NewButton, Placement = PlacementMode.Bottom };
        void Add(string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Add("New list…   Ctrl+N", () => Toaster.Soon("Making new lists"));
        Add("New project…", () => GoTo("projects"));
        Add("New tour…", () => GoTo("tours"));
        Add("Add a missing place…", () => Toaster.Soon("Adding places"));
        menu.Items.Add(new Separator());
        Add("Open KML / KMZ…   Ctrl+O", () => Toaster.Soon("Opening KML and KMZ files"));
        Add("Import GPX track…", () => Toaster.Soon("Importing GPX tracks"));
        menu.IsOpen = true;
    }

    private void AllSaved_Click(object sender, RoutedEventArgs e) => GoTo("saved");
    private void Search_Click(object sender, MouseButtonEventArgs e) => FocusSearch();
    private void Settings_Click(object sender, RoutedEventArgs e) => GoTo("settings");
    private void Theme_Click(object sender, RoutedEventArgs e) => App.SetThemePreference(App.IsDark ? AppTheme.Light : AppTheme.Dark);

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if ((CurrentPage is EarthView earth && earth.HandleKeyDown(e)) || (CurrentPage is MapsView maps && maps.HandleKeyDown(e)) ||
            (CurrentPage is HolidaysView holidays && holidays.HandleKeyDown(e)))
        {
            e.Handled = true;
            base.OnPreviewKeyDown(e);
            return;
        }
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.F: FocusSearch(); e.Handled = true; break;
                case Key.N: Toaster.Soon("Making new lists"); e.Handled = true; break;
                case Key.O: Toaster.Soon("Opening KML and KMZ files"); e.Handled = true; break;
                case Key.D1: GoTo("earth"); e.Handled = true; break;
                case Key.D2: GoTo("maps"); e.Handled = true; break;
                case Key.D3: GoTo("saved"); e.Handled = true; break;
                case Key.D4: GoTo("holidays"); e.Handled = true; break;
                case Key.P: Toaster.Soon("Printing maps"); e.Handled = true; break;
                case Key.OemComma: GoTo("settings"); e.Handled = true; break;
            }
        }
        base.OnPreviewKeyDown(e);
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        UpdateThemeButton();
        SystemTheme.ApplyTitleBar(this, App.IsDark);
    }

    private void UpdateThemeButton()
    {
        ThemeGlyph.Text = App.IsDark ? Ic.Sun : Ic.Moon;
        ThemeLabel.Text = App.IsDark ? "Light mode" : "Dark mode";
        ThemeButton.ToolTip = App.IsDark ? "Switch to light mode" : "Switch to dark mode";
    }

    // ----- Toast -----

    public void ShowToast(string message)
    {
        ToastText.Text = message;
        Toast.Visibility = Visibility.Visible;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));
        ToastShift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void HideToast()
    {
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(220));
        fade.Completed += (_, _) => { if (Toast.Opacity == 0) Toast.Visibility = Visibility.Collapsed; };
        Toast.BeginAnimation(OpacityProperty, fade);
    }

    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
    }

    // ----- Window placement -----

    private void RestorePlacement()
    {
        var s = App.Settings;
        if (s.WindowWidth is double w && s.WindowHeight is double h && s.WindowLeft is double l && s.WindowTop is double t)
        {
            if (l + 100 < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth && t >= SystemParameters.VirtualScreenTop - 10 &&
                l + w > SystemParameters.VirtualScreenLeft + 100 && t < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 100)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = l; Top = t; Width = Math.Max(w, MinWidth); Height = Math.Max(h, MinHeight);
            }
        }
        if (s.WindowMaximized) WindowState = WindowState.Maximized;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        var s = App.Settings;
        var r = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        s.WindowLeft = r.Left; s.WindowTop = r.Top; s.WindowWidth = r.Width; s.WindowHeight = r.Height;
        s.WindowMaximized = WindowState == WindowState.Maximized;
        s.CameraLon = Camera.Center.Lon; s.CameraLat = Camera.Center.Lat; s.CameraRadius = Camera.Radius;
        s.Save();
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        App.ThemeChanged -= OnThemeChanged;
        base.OnClosed(e);
        Application.Current.Shutdown();
    }
}

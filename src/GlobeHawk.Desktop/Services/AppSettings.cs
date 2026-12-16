using System.IO;
using System.Text.Json;

namespace GlobeHawk.Services;

public static class AppTheme
{
    public const string System = "System";
    public const string Light = "Light";
    public const string Dark = "Dark";
}

/// <summary>Per-user preferences saved to %AppData%\GlobeHawk\settings.json.</summary>
public sealed class AppSettings
{
    public string Theme { get; set; } = AppTheme.System;

    /// <summary>Latitude/longitude lines on the Earth page.</summary>
    public bool ShowGrid { get; set; }
    /// <summary>The Maps page's style (a MapStyle name: Default is the street map).</summary>
    public string MapStyle { get; set; } = "Default";
    /// <summary>The Earth page's imagery (a MapStyle name).</summary>
    public string EarthStyle { get; set; } = "Satellite";

    // Overlays on satellite imagery and on any map.
    public bool ShowPlaceNames { get; set; } = true;
    public bool ShowBorders { get; set; } = true;
    public bool ShowTraffic { get; set; }
    public bool ShowFires { get; set; }

    /// <summary>Kilometers and meters instead of miles and feet.</summary>
    public bool Metric { get; set; }
    /// <summary>Never download maps; show only what's already on this PC (Offline maps).</summary>
    public bool WorkOffline { get; set; }
    /// <summary>If Windows location is off, guess roughly from the internet address.</summary>
    public bool LocationFallback { get; set; } = true;
    /// <summary>Show photos (Wikimedia Commons) on place cards.</summary>
    public bool PlacePhotos { get; set; } = true;
    /// <summary>Which page GlobeHawk opens on: "last", "home", "earth" or "maps".</summary>
    public string StartPage { get; set; } = "home";
    public string? LastPage { get; set; }

    /// <summary>Directions' last travel mode (Drive, Walk, Bike, Transit, Fly).</summary>
    public string TravelMode { get; set; } = "Drive";

    /// <summary>Optional free keys for extra map sources, by name (MapTiler, TomTom, FIRMS…).</summary>
    public Dictionary<string, string> ApiKeys { get; set; } = new();

    public string? Key(string? name) =>
        name != null && ApiKeys.TryGetValue(name, out var k) && !string.IsNullOrWhiteSpace(k) ? k.Trim() : null;

    // Where you were looking when you closed GlobeHawk.
    public double? CameraLon { get; set; }
    public double? CameraLat { get; set; }
    public double? CameraRadius { get; set; }

    // Window position and size, restored on the next start.
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }

    public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GlobeHawk");
    private static string FilePath => Path.Combine(Root, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch
        {
            // Corrupt or unreadable settings fall back to defaults.
        }
        return new AppSettings();
    }

    public void Save()
    {
        if (SelfTest.IsRunning || Screenshots.IsRunning) return; // automated runs never touch real settings
        try
        {
            Directory.CreateDirectory(Root);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // Settings are a convenience; never crash over them.
        }
    }
}

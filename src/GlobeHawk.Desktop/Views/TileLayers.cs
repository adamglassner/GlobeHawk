using GlobeHawk.Models;
using GlobeHawk.Services;

namespace GlobeHawk.Views;

/// <summary>Which tiles a map style draws: a base map or imagery, plus the overlays turned on in Layers &amp; imagery.</summary>
public sealed class TileLayers
{
    public TileSource? Base { get; init; }
    public IReadOnlyList<TileSource> Overlays { get; init; } = [];

    /// <summary>GlobeHawk's own city and sea names are only drawn when the tiles have none.</summary>
    public bool HasLabels => (Base?.HasLabels ?? false) || Overlays.Any(o => o == TileSources.Labels);

    /// <summary>Credits for everything drawn, joined.</summary>
    public string Attribution => string.Join(" · ", new[] { Base }.Concat(Overlays).Where(s => s != null).Select(s => s!.Attribution).Distinct());

    public static readonly TileLayers None = new();

    public static bool IsImagery(MapStyle s) => s is MapStyle.Satellite or MapStyle.Clouds or MapStyle.NightLights;

    public static TileSource? BaseFor(MapStyle style) => style switch
    {
        MapStyle.Default => TileSources.Streets,
        MapStyle.Satellite => App.Settings.Key("MapTiler") != null ? TileSources.SatelliteHd : TileSources.BlueMarble,
        MapStyle.Terrain => TileSources.Terrain,
        MapStyle.Transit => TileSources.Transit,
        MapStyle.Biking => TileSources.Biking,
        MapStyle.Clouds => TileSources.Clouds,
        MapStyle.NightLights => TileSources.NightLights,
        _ => null,
    };

    public static TileLayers For(MapStyle style)
    {
        var s = App.Settings;
        var overlays = new List<TileSource>();
        if (IsImagery(style))
        {
            if (s.ShowBorders) overlays.Add(TileSources.Borders);
            if (s.ShowPlaceNames) overlays.Add(TileSources.Labels);
        }
        if (s.ShowTraffic && s.Key("TomTom") != null) overlays.Add(TileSources.Traffic);
        if (s.ShowFires && s.Key("FIRMS") != null) overlays.Add(TileSources.Fires);
        var b = BaseFor(style);
        return b == null && overlays.Count == 0 ? None : new TileLayers { Base = b, Overlays = overlays };
    }

    /// <summary>Display name of a style for menus.</summary>
    public static string Name(MapStyle style) => style switch
    {
        MapStyle.Default => "Streets",
        MapStyle.Satellite => App.Settings.Key("MapTiler") != null ? "Satellite HD" : "Satellite",
        MapStyle.Terrain => "Terrain",
        MapStyle.Transit => "Transit",
        MapStyle.Biking => "Biking",
        MapStyle.Clouds => "Yesterday's clouds",
        MapStyle.NightLights => "Night lights",
        _ => "Built-in (offline)",
    };
}

using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GlobeHawk.Models;

namespace GlobeHawk.Services;

/// <summary>A downloaded map tile: the image for the flat map and, made on first use, its pixels for the globe.</summary>
public sealed class Tile
{
    public required BitmapSource Image { get; init; }
    private int[]? _pixels;
    private readonly object _lock = new();

    /// <summary>256 × 256 BGRA pixels (premultiplied), for drawing the tile onto the globe.</summary>
    public int[] Pixels
    {
        get
        {
            if (_pixels != null) return _pixels;
            lock (_lock)
            {
                if (_pixels != null) return _pixels;
                BitmapSource src = Image.Format == PixelFormats.Pbgra32 ? Image : new FormatConvertedBitmap(Image, PixelFormats.Pbgra32, null, 0);
                int w = src.PixelWidth, h = src.PixelHeight;
                var px = new int[256 * 256];
                if (w == 256 && h == 256) src.CopyPixels(px, 256 * 4, 0);
                else
                {
                    // Scale odd-sized tiles (512-pixel retina tiles, for example) to 256.
                    var scaled = new TransformedBitmap(src, new ScaleTransform(256.0 / w, 256.0 / h));
                    var conv = new FormatConvertedBitmap(scaled, PixelFormats.Pbgra32, null, 0);
                    conv.CopyPixels(px, 256 * 4, 0);
                }
                _pixels = px;
                return px;
            }
        }
    }
}

/// <summary>
/// Downloads and caches map tiles. Tiles are kept on disk under %LocalAppData%\GlobeHawk\Tiles (refreshed when a
/// source's freshness runs out) and the most recently used ones in memory. Downloads identify GlobeHawk, are limited
/// per source (OpenStreetMap asks for no more than two at a time), skip tiles that scrolled out of view before their
/// turn came, and back off after failures. Nothing is ever prefetched in bulk.
/// </summary>
public static class TileService
{
    private const int MemoryLimit = 420;

    public static string CacheRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GlobeHawk", "Tiles");

    /// <summary>Raised on the UI thread (at most every 80 ms) after tiles arrive, so maps can redraw.</summary>
    public static event Action? TilesArrived;

    /// <summary>For the self-test: replaces downloading (URL → image bytes, or null for "not found").</summary>
    public static Func<string, byte[]?>? FakeDownloader { get; set; }

    /// <summary>True while the network isn't used (self-test and screenshots without a fake downloader).</summary>
    public static bool Offline => (SelfTest.IsRunning || Screenshots.IsRunning) && FakeDownloader == null;

    private static readonly HttpClient Http = MakeClient();
    private static HttpClient MakeClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd($"GlobeHawk/{App.VersionText} (Bytehawk Studio; +https://github.com/adamglassner/GlobeHawk)");
        return c;
    }

    public static HttpClient Client => Http;

    /// <summary>No tiles can be had (automated runs, or nothing has downloaded and something failed), so maps also
    /// draw GlobeHawk's built-in world underneath.</summary>
    public static bool LooksOffline => Offline || App.Settings.WorkOffline || (_downloads == 0 && _failures > 0);

    private sealed record Key(string Source, int Z, int X, int Y);

    private static readonly Dictionary<Key, Tile> Memory = new();
    private static readonly LinkedList<Key> Recent = new();
    private static readonly Dictionary<Key, LinkedListNode<Key>> RecentNodes = new();
    private static readonly object MemoryLock = new();
    private static readonly ConcurrentDictionary<Key, DateTime> Wanted = new();
    private static readonly ConcurrentDictionary<Key, DateTime> FailedUntil = new();
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new();
    private static int _downloads, _failures;

    /// <summary>Tiles downloaded and tiles that failed since GlobeHawk started (Layers page and self-test).</summary>
    public static int Downloads => _downloads;
    public static int Failures => _failures;

    /// <summary>The tile if it's ready, otherwise null (and it's fetched in the background). Safe from any thread.</summary>
    public static Tile? Get(TileSource source, int z, int x, int y)
    {
        int n = 1 << z;
        if (z < 0 || y < 0 || y >= n) return null;
        x = ((x % n) + n) % n;
        var key = new Key(source.CacheId, z, x, y);
        lock (MemoryLock)
        {
            if (Memory.TryGetValue(key, out var tile))
            {
                Touch(key);
                return tile;
            }
        }
        Request(source, key);
        return null;
    }

    /// <summary>The tile if it's already in memory; never fetches (for fallbacks while a better tile loads).</summary>
    public static Tile? Peek(TileSource source, int z, int x, int y)
    {
        int n = 1 << z;
        if (z < 0 || y < 0 || y >= n) return null;
        x = ((x % n) + n) % n;
        lock (MemoryLock) return Memory.TryGetValue(new Key(source.CacheId, z, x, y), out var t) ? t : null;
    }

    private static void Touch(Key key)
    {
        if (RecentNodes.TryGetValue(key, out var node)) { Recent.Remove(node); Recent.AddFirst(node); }
        else RecentNodes[key] = Recent.AddFirst(key);
    }

    private static void Remember(Key key, Tile tile)
    {
        lock (MemoryLock)
        {
            Memory[key] = tile;
            Touch(key);
            while (Memory.Count > MemoryLimit && Recent.Last is { } last)
            {
                Recent.RemoveLast();
                RecentNodes.Remove(last.Value);
                Memory.Remove(last.Value);
            }
        }
    }

    private static void Request(TileSource source, Key key)
    {
        var now = DateTime.UtcNow;
        if (FailedUntil.TryGetValue(key, out var until) && until > now) return;
        bool isNew = !Wanted.ContainsKey(key);
        Wanted[key] = now;
        if (!isNew) return;
        string? apiKey = App.Settings.Key(source.KeyName);
        if (source.KeyName != null && apiKey == null) { Wanted.TryRemove(key, out _); return; }
        _ = Task.Run(() => LoadAsync(source, key, apiKey));
    }

    private static string PathFor(Key key, TileSource source)
    {
        string ext = source.Url.Contains(".jp") ? "jpg" : "png";
        return Path.Combine(CacheRoot, key.Source, key.Z.ToString(), key.X.ToString(), key.Y + "." + ext);
    }

    private static async Task LoadAsync(TileSource source, Key key, string? apiKey)
    {
        try
        {
            // 1. The disk cache.
            string path = PathFor(key, source);
            byte[]? bytes = null;
            bool stale = true;
            if (!Offline && FakeDownloader == null && File.Exists(path))
            {
                try
                {
                    bytes = await File.ReadAllBytesAsync(path);
                    stale = DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > source.Freshness;
                    if (bytes.Length > 0 && Decode(bytes) is Tile cached) { Remember(key, cached); Arrived(); }
                    else bytes = null;
                }
                catch { bytes = null; }
            }
            if (!stale || Offline || App.Settings.WorkOffline) { if (bytes == null && App.Settings.WorkOffline) Fail(key); return; }

            // 2. Download, at most MaxConnections at a time per source, skipping tiles nobody looked at for a while.
            var gate = Gates.GetOrAdd(source.Id, _ => new SemaphoreSlim(source.MaxConnections));
            await gate.WaitAsync();
            try
            {
                if (Wanted.TryGetValue(key, out var last) && DateTime.UtcNow - last > TimeSpan.FromSeconds(4) && bytes == null) return;
                string url = source.UrlFor(key.Z, key.X, key.Y, apiKey);
                byte[]? fresh;
                if (FakeDownloader != null) fresh = FakeDownloader(url);
                else
                {
                    using var response = await Http.GetAsync(url);
                    fresh = response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync() : null;
                }
                if (fresh == null || fresh.Length == 0 || Decode(fresh) is not Tile tile)
                {
                    if (bytes == null) Fail(key);
                    return;
                }
                Interlocked.Increment(ref _downloads);
                Remember(key, tile);
                Arrived();
                if (FakeDownloader == null)
                {
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                        await File.WriteAllBytesAsync(path, fresh);
                    }
                    catch { /* the cache is a convenience */ }
                }
            }
            finally { gate.Release(); }
        }
        catch
        {
            Fail(key);
        }
        finally
        {
            Wanted.TryRemove(key, out _);
        }
    }

    private static void Fail(Key key)
    {
        Interlocked.Increment(ref _failures);
        FailedUntil[key] = DateTime.UtcNow.AddSeconds(45);
    }

    private static Tile? Decode(byte[] bytes)
    {
        try
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = new MemoryStream(bytes);
            img.EndInit();
            img.Freeze();
            return new Tile { Image = img };
        }
        catch { return null; }
    }

    private static int _arrivedQueued;

    private static void Arrived()
    {
        if (Interlocked.Exchange(ref _arrivedQueued, 1) == 1) return;
        var app = Application.Current;
        if (app == null) { _arrivedQueued = 0; return; }
        _ = Task.Delay(80).ContinueWith(_ => app.Dispatcher.InvokeAsync(() =>
        {
            _arrivedQueued = 0;
            TilesArrived?.Invoke();
        }, DispatcherPriority.Background));
    }

    /// <summary>Forgets tiles in memory (after a key changes, for example) so they're fetched again.</summary>
    public static void ClearMemory()
    {
        lock (MemoryLock) { Memory.Clear(); Recent.Clear(); RecentNodes.Clear(); }
        FailedUntil.Clear();
    }

    /// <summary>Size of the disk cache in bytes.</summary>
    public static long CacheSize()
    {
        try { return Directory.Exists(CacheRoot) ? new DirectoryInfo(CacheRoot).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0; }
        catch { return 0; }
    }

    public static void ClearDisk()
    {
        try { if (Directory.Exists(CacheRoot)) Directory.Delete(CacheRoot, true); } catch { /* files in use: leave them */ }
        ClearMemory();
    }

    /// <summary>Disk space used by each source's saved tiles (folder name → bytes).</summary>
    public static Dictionary<string, long> CacheBySource()
    {
        var result = new Dictionary<string, long>();
        try
        {
            if (!Directory.Exists(CacheRoot)) return result;
            foreach (var dir in new DirectoryInfo(CacheRoot).EnumerateDirectories())
            {
                string id = dir.Name;
                var src = TileSources.All.FirstOrDefault(s => id == s.Id || id.StartsWith(s.Id + "-"));
                string name = src?.Name ?? id;
                result[name] = result.GetValueOrDefault(name) + dir.EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
            }
        }
        catch { }
        return result;
    }

    /// <summary>The tiles covering an area from zoom <paramref name="minZoom"/> to <paramref name="maxZoom"/>.</summary>
    public static List<(int Z, int X, int Y)> TilesFor(double west, double south, double east, double north, int minZoom, int maxZoom)
    {
        var list = new List<(int, int, int)>();
        static double TileY(double lat, int n)
        {
            double r = Geo.Rad(Math.Clamp(lat, -Geo.MaxMercatorLat, Geo.MaxMercatorLat));
            return (1 - Math.Log(Math.Tan(r) + 1 / Math.Cos(r)) / Math.PI) / 2 * n;
        }
        for (int z = minZoom; z <= maxZoom; z++)
        {
            int n = 1 << z;
            int x0 = (int)Math.Floor((west + 180) / 360 * n), x1 = (int)Math.Floor((east + 180) / 360 * n);
            if (x1 < x0) x1 += n; // across the date line
            int y0 = Math.Clamp((int)Math.Floor(TileY(north, n)), 0, n - 1), y1 = Math.Clamp((int)Math.Floor(TileY(south, n)), 0, n - 1);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= Math.Min(x1, x0 + n - 1); x++)
                    list.Add((z, ((x % n) + n) % n, y));
        }
        return list;
    }

    /// <summary>Downloads tiles to the disk cache for use offline (only for sources whose terms allow it), a few
    /// at a time, reporting how many are done. Tiles already saved and fresh are skipped.</summary>
    public static async Task<int> SaveAreaAsync(TileSource source, IReadOnlyList<(int Z, int X, int Y)> tiles, IProgress<int>? progress, CancellationToken ct)
    {
        int done = 0, saved = 0;
        string? apiKey = App.Settings.Key(source.KeyName);
        using var gate = new SemaphoreSlim(Math.Min(4, source.MaxConnections));
        var tasks = tiles.Select(async t =>
        {
            await gate.WaitAsync(ct);
            try
            {
                var key = new Key(source.CacheId, t.Z, t.X, t.Y);
                string path = PathFor(key, source);
                if (File.Exists(path) && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < source.Freshness) return;
                string url = source.UrlFor(t.Z, t.X, t.Y, apiKey);
                byte[]? bytes;
                if (FakeDownloader != null) bytes = FakeDownloader(url);
                else
                {
                    using var response = await Http.GetAsync(url, ct);
                    bytes = response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync(ct) : null;
                }
                if (bytes == null || bytes.Length == 0) return;
                Interlocked.Increment(ref saved);
                if (FakeDownloader != null) return;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await File.WriteAllBytesAsync(path, bytes, ct);
            }
            catch (OperationCanceledException) { throw; }
            catch { }
            finally
            {
                gate.Release();
                progress?.Report(Interlocked.Increment(ref done));
            }
        }).ToList();
        await Task.WhenAll(tasks);
        return saved;
    }

    /// <summary>Web map zoom level for a world drawn <paramref name="worldWidth"/> pixels wide, limited to the source.</summary>
    public static int ZoomFor(double worldWidth, TileSource source) =>
        Math.Clamp((int)Math.Ceiling(Math.Log2(Math.Max(256, worldWidth) / 256) - 0.25), 0, source.MaxZoom);
}

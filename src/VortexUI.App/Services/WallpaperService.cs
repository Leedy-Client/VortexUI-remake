using System.Collections.Concurrent;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace VortexUI.App;

public enum SourceKind { Image, Video, Web }

/// <param name="Address">Nur bei <see cref="SourceKind.Web"/> gesetzt.</param>
public sealed record WallpaperSource(SourceKind Kind, string Path, WebAddress? Address = null)
{
    public static WallpaperSource From(string path) =>
        WebAddress.LooksLikeUrl(path) && WebAddress.ForWallpaper(path, out _) is { } address ? new(SourceKind.Web, path, address)
        : WebAddress.IsVideoFile(path) ? new(SourceKind.Video, path) : new(SourceKind.Image, path);
}

/// <summary>
/// Hintergrund in Monitorgröße, dazu ein kleines Abbild für die Farbanalyse und weichgezeichnete Fassungen für das Glas.
/// Unschärfestufen entstehen bei Bedarf im Hintergrund und bleiben dann liegen.
/// </summary>
public sealed class WallpaperFrame
{
    private const int HalfWidth = 1280;
    private readonly byte[] _half;
    private readonly int _halfHeight;
    private readonly ConcurrentDictionary<int, Lazy<Task<BitmapSource>>> _blurred = new();

    public BitmapSource Image { get; }
    public PixelMap Map { get; }

    public WallpaperFrame(BitmapSource image, double blurLevel)
    {
        Image = image;
        var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(pixels, image.PixelWidth * 4, 0);
        _halfHeight = Math.Max(1, image.PixelHeight * HalfWidth / image.PixelWidth);
        _half = Pixels.Downscale(pixels, image.PixelWidth, image.PixelHeight, HalfWidth, _halfHeight);
        var mapHeight = Math.Max(1, _halfHeight * 96 / HalfWidth);
        Map = new PixelMap(96, mapHeight, Pixels.Downscale(_half, HalfWidth, _halfHeight, 96, mapHeight));
        Compute(Step(blurLevel)).Wait();
    }

    private static int Step(double level) => (int)Math.Round(Math.Clamp(level, 0, 1) * 20);

    /// <summary>Liefert die gewünschte Stufe oder vorübergehend eine benachbarte und ruft <paramref name="ready"/> auf, sobald sie fertig ist.</summary>
    public BitmapSource Blur(double level, Action ready)
    {
        var step = Step(level);
        if (step == 0) return Image;
        var task = Compute(step);
        if (task.IsCompletedSuccessfully) return task.Result;
        var dispatcher = Dispatcher.CurrentDispatcher;
        task.ContinueWith(_ => dispatcher.BeginInvoke(ready), TaskScheduler.Default);
        return _blurred.Where(p => p.Value.IsValueCreated && p.Value.Value.IsCompletedSuccessfully).OrderBy(p => Math.Abs(p.Key - step)).Select(p => p.Value.Value.Result).FirstOrDefault() ?? Image;
    }

    private Task<BitmapSource> Compute(int step) => step == 0 ? Task.FromResult(Image) : _blurred.GetOrAdd(step, s => new(() => Task.Run(() =>
    {
        // Verkleinern plus kleiner Filter ergibt denselben Weichzeichner wie ein großer Filter auf dem vollen Bild, kostet aber nur Millisekunden.
        var sigma = Pixels.Sigma(s / 20.0) * HalfWidth / 2560;
        var width = (int)Math.Clamp(HalfWidth * 2.45 / sigma, 96, HalfWidth);
        var height = Math.Max(1, _halfHeight * width / HalfWidth);
        return Pixels.ToBitmap(Pixels.Smooth(Pixels.Downscale(_half, HalfWidth, _halfHeight, width, height), width, height), width, height);
    }))).Value;
}

/// <summary>Rechnet auf Rohdaten (BGRX, 4 Byte je Pixel). Alles läuft außerhalb des Oberflächen-Threads.</summary>
public static class Pixels
{
    /// <summary>Stärke des Weichzeichners in Pixeln, bezogen auf 2560 Pixel Breite.</summary>
    public static double Sigma(double level) => 3 + 62 * Math.Pow(level, 1.5);

    public static BitmapSource ToBitmap(byte[] data, int width, int height)
    {
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, data, width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    public static byte[] Downscale(byte[] source, int sw, int sh, int w, int h)
    {
        var result = new byte[w * h * 4];
        Parallel.For(0, h, y =>
        {
            int y0 = (int)((long)y * sh / h), y1 = Math.Max(y0 + 1, (int)((long)(y + 1) * sh / h));
            for (var x = 0; x < w; x++)
            {
                int x0 = (int)((long)x * sw / w), x1 = Math.Max(x0 + 1, (int)((long)(x + 1) * sw / w));
                int b = 0, g = 0, r = 0, n = 0;
                for (var yy = y0; yy < y1; yy++)
                    for (int i = (yy * sw + x0) * 4, end = (yy * sw + x1) * 4; i < end; i += 4) { b += source[i]; g += source[i + 1]; r += source[i + 2]; n++; }
                var o = (y * w + x) * 4;
                (result[o], result[o + 1], result[o + 2], result[o + 3]) = ((byte)(b / n), (byte)(g / n), (byte)(r / n), 255);
            }
        });
        return result;
    }

    /// <summary>Dreimal Mittelwert über fünf Pixel in beiden Richtungen ergibt nahezu eine Gauß-Kurve.</summary>
    public static byte[] Smooth(byte[] data, int w, int h)
    {
        float[] a = new float[w * h * 3], b = new float[w * h * 3];
        for (var i = 0; i < w * h; i++) for (var c = 0; c < 3; c++) a[i * 3 + c] = data[i * 4 + c];
        for (var pass = 0; pass < 3; pass++)
        {
            Parallel.For(0, h, y =>
            {
                for (var x = 0; x < w; x++)
                {
                    int m = (y * w + x) * 3, l2 = (y * w + Math.Max(0, x - 2)) * 3, l1 = (y * w + Math.Max(0, x - 1)) * 3, r1 = (y * w + Math.Min(w - 1, x + 1)) * 3, r2 = (y * w + Math.Min(w - 1, x + 2)) * 3;
                    for (var c = 0; c < 3; c++) b[m + c] = (a[l2 + c] + a[l1 + c] + a[m + c] + a[r1 + c] + a[r2 + c]) * 0.2f;
                }
            });
            Parallel.For(0, h, y =>
            {
                int t2 = Math.Max(0, y - 2) * w * 3, t1 = Math.Max(0, y - 1) * w * 3, m = y * w * 3, b1 = Math.Min(h - 1, y + 1) * w * 3, b2 = Math.Min(h - 1, y + 2) * w * 3;
                for (var x = 0; x < w * 3; x++) a[m + x] = (b[t2 + x] + b[t1 + x] + b[m + x] + b[b1 + x] + b[b2 + x]) * 0.2f;
            });
        }
        var result = new byte[w * h * 4];
        for (var i = 0; i < w * h; i++) { for (var c = 0; c < 3; c++) result[i * 4 + c] = (byte)(a[i * 3 + c] + 0.5f); result[i * 4 + 3] = 255; }
        return result;
    }

    /// <summary>Weichzeichner für das ganze Bild, danach wieder auf volle Größe gebracht.</summary>
    public static byte[] BlurFull(byte[] data, int w, int h, double level)
    {
        var sigma = Sigma(level) * w / 2560;
        var sw = (int)Math.Clamp(w * 2.45 / sigma, 64, w);
        var sh = Math.Max(1, h * sw / w);
        var small = Smooth(sw == w ? data : Downscale(data, w, h, sw, sh), sw, sh);
        if (sw == w) return small;
        var result = new byte[w * h * 4];
        Parallel.For(0, h, y =>
        {
            var fy = Math.Clamp((y + 0.5f) * sh / h - 0.5f, 0, sh - 1);
            int y0 = (int)fy, y1 = Math.Min(sh - 1, y0 + 1);
            var ty = fy - y0;
            for (var x = 0; x < w; x++)
            {
                var fx = Math.Clamp((x + 0.5f) * sw / w - 0.5f, 0, sw - 1);
                int x0 = (int)fx, x1 = Math.Min(sw - 1, x0 + 1), o = (y * w + x) * 4;
                var tx = fx - x0;
                for (var c = 0; c < 3; c++)
                {
                    float top = small[(y0 * sw + x0) * 4 + c] * (1 - tx) + small[(y0 * sw + x1) * 4 + c] * tx, bottom = small[(y1 * sw + x0) * 4 + c] * (1 - tx) + small[(y1 * sw + x1) * 4 + c] * tx;
                    // Eine Spur Rauschen verhindert sichtbare Farbstufen in dunklen Verläufen.
                    var noise = ((x * 73856093 ^ y * 19349663 ^ c * 83492791) & 255) / 255f;
                    result[o + c] = (byte)Math.Clamp(top * (1 - ty) + bottom * ty + noise, 0, 255);
                }
                result[o + 3] = 255;
            }
        });
        return result;
    }
}

/// <summary>Bildkorrektur für Standbilder. Dieselben Formeln stehen in Adjust.hlsl für Videos.</summary>
public static class ImageAdjuster
{
    public static void Apply(byte[] data, int w, int h, ImageAdjust a)
    {
        if (!a.ChangesColor) return;
        var tint = ThemeService.Parse(a.Tint, Colors.White).ToRgb();
        double add = a.Brightness * 0.45, contrast = 1 + a.Contrast, saturation = 1 + a.Saturation, strength = a.TintStrength * 0.8;
        Parallel.For(0, h, y =>
        {
            var py = (y + 0.5) / h - 0.5;
            for (var x = 0; x < w; x++)
            {
                var i = (y * w + x) * 4;
                double r = data[i + 2] / 255.0 + add, g = data[i + 1] / 255.0 + add, b = data[i] / 255.0 + add;
                r = (r - 0.5) * contrast + 0.5; g = (g - 0.5) * contrast + 0.5; b = (b - 0.5) * contrast + 0.5;
                var l = r * 0.2126 + g * 0.7152 + b * 0.0722;
                r = l + (r - l) * saturation + 0.10 * a.Warmth; g = l + (g - l) * saturation + 0.01 * a.Warmth; b = l + (b - l) * saturation - 0.10 * a.Warmth;
                if (strength > 0) { var t = l * 1.25 + 0.08; r += (tint.R * t - r) * strength; g += (tint.G * t - g) * strength; b += (tint.B * t - b) * strength; }
                if (a.Vignette > 0)
                {
                    var px = (x + 0.5) / w - 0.5;
                    var s = Math.Clamp((px * px + py * py - 0.10) / 0.42, 0, 1);
                    var v = 1 - a.Vignette * s * s * (3 - 2 * s);
                    r *= v; g *= v; b *= v;
                }
                (data[i], data[i + 1], data[i + 2]) = (Byte(b), Byte(g), Byte(r));
            }
        });
    }

    private static byte Byte(double v) => (byte)(Math.Clamp(v, 0, 1) * 255 + 0.5);
}

public sealed class WallpaperService
{
    public static readonly string[] Extensions = [".jpg", ".jpeg", ".png", ".bmp", ".webp", ".gif", ".tif", ".tiff", ".jfif"];
    /// <summary>Leer in der Mac-Fassung, sie spielt noch keine Videos ab.</summary>
    public static readonly string[] VideoExtensions = Os.IsMac ? [] : [".mp4", ".m4v", ".mov", ".wmv", ".mkv", ".webm", ".avi"];

    private readonly VortexHost _host;
    private readonly DispatcherTimer _slideshow;
    private readonly Dictionary<string, Task<WallpaperFrame?>> _frames = [];
    private readonly Dictionary<string, BitmapSource> _stills = [];
    private List<string> _playlist = [];
    private int _index;
    private string _playlistKey = "", _signature = "", _wanted = "";
    private readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromMilliseconds(90) };

    /// <summary>Hintergrund aller Monitore ohne eigene Auswahl: Bilddatei, Videodatei oder Adresse.</summary>
    public string CurrentPath { get; private set; } = "";
    public event Action? Changed;

    public WallpaperService(VortexHost host)
    {
        _host = host;
        _slideshow = new DispatcherTimer(DispatcherPriority.Background);
        _slideshow.Tick += (_, _) => Next();
        _settle.Tick += (_, _) => { _settle.Stop(); Commit(CurrentPath, _wanted); };
        Apply();
    }

    private DesktopSettings Config => _host.Settings.Current.Desktop;
    private string Fallback => ThemeService.PresetWallpaper(_host.Settings.Current.Theme.Preset);
    private static bool IsSupported(string path) => Path.GetExtension(path).ToLowerInvariant() is var e && (Extensions.Contains(e) || VideoExtensions.Contains(e));
    private static bool Exists(string? path) => WebAddress.LooksLikeUrl(path) || File.Exists(path);

    public void Apply(bool force = false)
    {
        var path = Config.Mode switch
        {
            WallpaperMode.Single when File.Exists(Config.WallpaperPath) => Config.WallpaperPath!,
            WallpaperMode.Video when Exists(Config.VideoSource) => Config.VideoSource!,
            WallpaperMode.Slideshow when BuildPlaylist() => _playlist[_index % _playlist.Count],
            _ => Fallback,
        };
        _slideshow.Interval = TimeSpan.FromMinutes(Config.IntervalMinutes);
        _slideshow.IsEnabled = Config.Mode == WallpaperMode.Slideshow && _playlist.Count > 1;
        Show(path, force);
    }

    public WallpaperSource SourceFor(string monitorKey) =>
        WallpaperSource.From(Config.PerMonitor.TryGetValue(monitorKey, out var own) && Exists(own) ? own : CurrentPath);

    /// <summary>Alle gewählten Einzelbilder plus Inhalt des gewählten Ordners. Videos dürfen darunter sein.</summary>
    private bool BuildPlaylist()
    {
        var files = new List<string>(Config.Slideshow.Where(File.Exists));
        try
        {
            if (Directory.Exists(Config.SlideshowFolder)) files.AddRange(Directory.EnumerateFiles(Config.SlideshowFolder).Where(IsSupported));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Diashow-Ordner: " + ex.Message); }
        files = [.. files.Distinct(StringComparer.OrdinalIgnoreCase)];
        var key = string.Join('|', files.Order()) + Config.Shuffle;
        if (key != _playlistKey)
        {
            _playlistKey = key;
            _playlist = Config.Shuffle ? [.. files.OrderBy(_ => Random.Shared.Next())] : files;
            _index = 0;
        }
        return _playlist.Count > 0;
    }

    /// <summary>Nächstes Bild. Außerhalb der Diashow wird durch die mitgelieferten Themes geblättert.</summary>
    public void Next()
    {
        if (Config.Mode == WallpaperMode.Slideshow && BuildPlaylist())
        {
            _index = (_index + 1) % _playlist.Count;
            Show(_playlist[_index], false);
            return;
        }
        var i = ThemeService.Presets.ToList().FindIndex(p => p.Id == _host.Settings.Current.Theme.Preset);
        _host.Theme.Select(ThemeService.Presets[(i + 1) % ThemeService.Presets.Count].Id);
    }

    private void Show(string path, bool force)
    {
        // Alles, was das fertige Bild verändert. Nur dann wird neu gerechnet.
        var signature = $"{path}|{Config.Fit}|{System.Text.Json.JsonSerializer.Serialize(Config.Adjust)}|{string.Join(';', Config.PerMonitor.Select(p => p.Key + "=" + p.Value))}";
        if (!force && signature == _signature) { _settle.Stop(); return; }
        if (!force && path == CurrentPath)
        {
            // Nur Regler wurden bewegt. Beim Ziehen genügen wenige Zwischenbilder.
            _wanted = signature;
            if (!_settle.IsEnabled) _settle.Start();
            return;
        }
        _settle.Stop();
        Commit(path, signature);
    }

    private void Commit(string path, string signature)
    {
        _signature = signature;
        CurrentPath = path;
        lock (_frames) _frames.Clear();
        Changed?.Invoke();
    }

    public Task<WallpaperFrame?> GetAsync(MonitorDevice monitor)
    {
        var source = SourceFor(monitor.Key);
        int width = monitor.Bounds.Width, height = monitor.Bounds.Height;
        var key = $"{source.Path}|{width}x{height}";
        lock (_frames)
        {
            if (_frames.TryGetValue(key, out var cached)) return cached;
            var (fit, panel, adjust, blur, fallback) = (Config.Fit, _host.Theme.Panel, Config.Adjust.Clone(), _host.Settings.Current.Theme.Glass.Blur, Fallback);
            var still = source.Kind == SourceKind.Image ? null : _stills.GetValueOrDefault(source.Path);
            var stillFile = StillFile(source.Path);
            return _frames[key] = Task.Run(() =>
            {
                if (source.Kind == SourceKind.Image) return Load(() => Decode(source.Path, width, height, fit, adjust), fallback, width, height, fit, panel, adjust, blur);
                return Load(() => still is not null ? Scale(still, width, height, fit, adjust) : File.Exists(stillFile) ? Decode(stillFile, width, height, fit, adjust) : throw new FileNotFoundException("Noch kein Standbild"), fallback, width, height, fit, panel, adjust, blur);
            });
        }
    }

    // ---------------------------------------------------------------- Standbilder von Videos

    private static string StillFile(string source) =>
        Path.Combine(VortexPaths.Data, "cache", "video-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(source)), 0, 8) + ".jpg");

    /// <summary>
    /// Ein Bild aus dem laufenden Video. Glas ohne Live-Bild, Farbanalyse und der nächste Programmstart benutzen es,
    /// damit bis zum ersten Videobild kein fremder Hintergrund aufblitzt.
    /// </summary>
    public void SetStill(string source, BitmapSource image)
    {
        _stills.Clear();
        _stills[source] = image;
        lock (_frames) foreach (var key in _frames.Keys.Where(k => k.StartsWith(source + "|", StringComparison.Ordinal)).ToList()) _frames.Remove(key);
        Changed?.Invoke();
        Task.Run(() =>
        {
            try
            {
                var file = StillFile(source);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                foreach (var old in new DirectoryInfo(Path.GetDirectoryName(file)!).GetFiles("video-*.jpg").OrderByDescending(f => f.LastWriteTimeUtc).Skip(12)) old.Delete();
                // Erst vollständig kodieren, dann austauschen. Eine halbe Datei darf nie liegen bleiben.
                using var memory = new MemoryStream();
                new JpegBitmapEncoder { QualityLevel = 88, Frames = { BitmapFrame.Create(image) } }.Save(memory);
                File.WriteAllBytes(file + ".neu", memory.ToArray());
                File.Move(file + ".neu", file, overwrite: true);
            }
            catch (Exception ex) { Log.Warn("Standbild: " + ex.Message); }
        });
    }

    // ---------------------------------------------------------------- Laden

    private static WallpaperFrame? Load(Func<BitmapSource> open, string fallback, int width, int height, WallpaperFit fit, Color panel, ImageAdjust adjust, double blur)
    {
        try
        {
            BitmapSource image;
            try { image = open(); }
            catch (Exception ex)
            {
                if (ex is not FileNotFoundException) Log.Warn("Hintergrund ist nicht lesbar: " + ex.Message);
                image = Decode(fallback, width, height, WallpaperFit.Fill, new());
            }
            return new WallpaperFrame(Compose(image, width, height, panel, adjust), blur);
        }
        catch (Exception ex)
        {
            Log.Error("Hintergrund konnte nicht geladen werden", ex);
            return null;
        }
    }

    private static BitmapSource Decode(string path, int width, int height, WallpaperFit fit, ImageAdjust adjust)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var header = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
        var place = WallpaperMath.Place(header.PixelWidth, header.PixelHeight, width, height, fit, adjust.Zoom, 0, 0);
        stream.Position = 0;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        image.DecodePixelWidth = Math.Max(1, (int)Math.Ceiling(place.Width)); // Nur so groß wie nötig in den Speicher.
        image.DecodePixelHeight = Math.Max(1, (int)Math.Ceiling(place.Height));
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static BitmapSource Scale(BitmapSource still, int width, int height, WallpaperFit fit, ImageAdjust adjust)
    {
        var place = WallpaperMath.Place(still.PixelWidth, still.PixelHeight, width, height, fit, adjust.Zoom, 0, 0);
        return new TransformedBitmap(still, new ScaleTransform(place.Width / still.PixelWidth, place.Height / still.PixelHeight));
    }

    /// <summary>Schneidet auf Monitorgröße zu bzw. ergänzt Ränder und wendet die Bildkorrektur an. Ergebnis hat exakt die Pixelmaße des Monitors.</summary>
    private static BitmapSource Compose(BitmapSource source, int width, int height, Color panel, ImageAdjust adjust)
    {
        var converted = new FormatConvertedBitmap(source, PixelFormats.Bgr32, null, 0);
        int cw = Math.Min(width, converted.PixelWidth), ch = Math.Min(height, converted.PixelHeight);
        var from = new Int32Rect((int)((converted.PixelWidth - cw) * adjust.FocusX), (int)((converted.PixelHeight - ch) * adjust.FocusY), cw, ch);
        var stride = width * 4;
        var pixels = new byte[stride * height];
        if (cw < width || ch < height)
            for (var i = 0; i < pixels.Length; i += 4) { pixels[i] = panel.B; pixels[i + 1] = panel.G; pixels[i + 2] = panel.R; }
        converted.CopyPixels(from, pixels, stride, (height - ch) / 2 * stride + (width - cw) / 2 * 4);
        if (adjust.Blur > 0.01) pixels = Pixels.BlurFull(pixels, width, height, adjust.Blur * 0.8);
        ImageAdjuster.Apply(pixels, width, height, adjust);
        return Pixels.ToBitmap(pixels, width, height);
    }
}
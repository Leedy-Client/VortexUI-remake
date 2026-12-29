using System.Collections.Concurrent;
using System.Windows.Media.Imaging;

namespace VortexUI.App;

/// <summary>Beigelegte Dateien. Im Programmpaket liegen sie unter Resources, beim Entwickeln neben dem Programm.</summary>
public static class AppFiles
{
    /// <summary>Ordner mit den Unterordnern Wallpapers, Web, Icons, Legal und Mac.</summary>
    public static string Assets { get; } = new[] { Path.Combine(AppContext.BaseDirectory, "..", "Resources", "Assets"), Path.Combine(AppContext.BaseDirectory, "Assets") }
        .Select(Path.GetFullPath).First(p => Directory.Exists(p) || !p.Contains("Resources", StringComparison.Ordinal));

    /// <summary>Fenster haben unter macOS kein eigenes Symbol, dort zählt das des Programms.</summary>
    public static object? WindowIcon => null;
}

/// <summary>Lädt Programmsymbole im Hintergrund und hält sie im Speicher.</summary>
public sealed class IconService
{
    private readonly ConcurrentDictionary<string, Task<ImageSource?>> _cache = new(StringComparer.OrdinalIgnoreCase);

    public Task<ImageSource?> GetAsync(string path, int pixels = 64) => _cache.GetOrAdd($"{pixels}|{path}", _ => LoadAsync(path, pixels));

    private static async Task<ImageSource?> LoadAsync(string path, int pixels)
    {
        try
        {
            // Ein Retina-Display zeigt zwei Pixel je Punkt.
            return await ShellIcons.LoadAsync(path, pixels * 2).ConfigureAwait(false) is { } icon ? BitmapSource.Create(icon.Width, icon.Height, 96, 96, PixelFormats.Pbgra32, null, icon.Bgra, icon.Width * 4) : null;
        }
        catch (Exception ex) { Log.Warn($"Symbol {path}: {ex.Message}"); return null; }
    }

    /// <summary>Eigenes Symbol des Benutzers, sonst Programmsymbol.</summary>
    public async Task<ImageSource?> ForAppAsync(string? appId, string? customPath, AppWindow? window, int pixels = 64)
    {
        if (!string.IsNullOrEmpty(customPath) && LoadFile(customPath, pixels) is { } custom) return custom;
        if (appId is not null && await GetAsync(appId, pixels) is { } app) return app;
        return window?.AppId is { } id && id != appId ? await GetAsync(id, pixels) : null;
    }

    public static ImageSource? LoadFile(string path, int pixels = 128)
    {
        try { return FromBytes(File.ReadAllBytes(path), pixels); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Bilddatei {path}: {ex.Message}"); return null; }
    }

    public static ImageSource? FromBytes(byte[]? data, int pixels)
    {
        if (data is null) return null;
        try
        {
            var image = new BitmapImage { DecodePixelWidth = pixels * 2, StreamSource = new MemoryStream(data) };
            image.EndInit();
            return image;
        }
        catch (Exception) { return null; } // Beschädigtes Cover: Platzhalter zeigen.
    }

    /// <summary>Setzt ein Symbol, sobald es geladen ist. Ist das Bild inzwischen für etwas anderes zuständig, passiert nichts.</summary>
    public static async void Assign(Image image, Task<ImageSource?> loading)
    {
        image.Tag = loading;
        try
        {
            var source = await loading;
            if (image.Tag == loading) image.Source = source ?? Fallback;
        }
        catch (Exception ex) { Log.Warn("Symbol: " + ex.Message); }
    }

    /// <summary>Vier Kacheln, wenn ein Programm kein Symbol hat.</summary>
    public static readonly ImageSource Fallback = new DrawingImage(new GeometryDrawing
    {
        Brush = ThemeService.Solid(Color.FromRgb(0xC9, 0xB8, 0xFF)), Geometry = Geometry.Parse("M4,4 H14 V14 H4 Z M18,4 H28 V14 H18 Z M4,18 H14 V28 H4 Z M18,18 H28 V28 H18 Z"),
    });
}

/// <summary>Eingebettete Webseiten gibt es in der Mac-Fassung noch nicht. Links öffnet der eingestellte Browser.</summary>
public sealed class WebService
{
    public static string? RuntimeVersion => null;

    public static void OpenInBrowser(string url)
    {
        if (WebAddress.Parse(url, out _) is { } address) Launcher.Open(address.Uri.AbsoluteUri);
    }

    public long StoredBytes() => 0;
    public Task<bool> ClearAsync() => Task.FromResult(true);
}

/// <summary>App-Designs färben fremde Fenster ein. macOS lässt das nicht zu, der Dienst meldet deshalb nie etwas.</summary>
public sealed class AppearanceService { public event Action? Changed { add { } remove { } } }

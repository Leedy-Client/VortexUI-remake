using System.Collections.Concurrent;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace VortexUI.App;

/// <summary>Lädt Programmsymbole im Hintergrund und hält sie im Speicher.</summary>
public sealed class IconService
{
    private readonly ConcurrentDictionary<string, Task<ImageSource?>> _cache = new(StringComparer.OrdinalIgnoreCase);

    public Task<ImageSource?> GetAsync(string shellPath, int pixels = 64) =>
        _cache.GetOrAdd($"{pixels}|{shellPath}", _ => LoadAsync(shellPath, pixels));

    private static async Task<ImageSource?> LoadAsync(string shellPath, int pixels)
    {
        try
        {
            var icon = await ShellIcons.LoadAsync(shellPath, pixels).ConfigureAwait(false);
            if (icon is null) return null;
            var bitmap = BitmapSource.Create(icon.Width, icon.Height, 96, 96, PixelFormats.Pbgra32, null, icon.Bgra, icon.Width * 4);
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex) { Log.Warn($"Symbol {shellPath}: {ex.Message}"); return null; }
    }

    /// <summary>Eigenes Symbol des Benutzers, sonst Programmsymbol, sonst Fenstersymbol.</summary>
    public async Task<ImageSource?> ForAppAsync(string? appId, string? customPath, AppWindow? window, int pixels = 64)
    {
        if (!string.IsNullOrEmpty(customPath) && LoadFile(customPath, pixels) is { } custom) return custom;
        if (appId is not null && await GetAsync(AppEntry.ToShellPath(appId), pixels) is { } app) return app;
        if (window?.AppId is { } windowId && windowId != appId && await GetAsync(AppEntry.ToShellPath(windowId), pixels) is { } byWindow) return byWindow;
        if (window is not null && FromWindow(window.Handle) is { } own) return own;
        return window?.ExePath is { } exe ? await GetAsync(exe, pixels) : null;
    }

    public static ImageSource? LoadFile(string path, int pixels = 128)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = pixels;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) { Log.Warn($"Bilddatei {path}: {ex.Message}"); return null; }
    }

    public static ImageSource? FromBytes(byte[]? data, int pixels)
    {
        if (data is null) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = pixels;
            image.StreamSource = new MemoryStream(data);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception) { return null; } // Beschädigtes Cover: Platzhalter zeigen.
    }

    public static ImageSource? FromHandle(IntPtr icon)
    {
        if (icon == 0) return null;
        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch (Exception) { return null; } // Das Programm hat sein Symbol inzwischen freigegeben.
    }

    private static ImageSource? FromWindow(IntPtr hwnd)
    {
        foreach (var kind in new[] { 1, 2, 0 }) // ICON_BIG, ICON_SMALL2, ICON_SMALL
            if (Native.SendMessageTimeout(hwnd, Native.WM_GETICON, kind, 0, 2, 150, out var icon) != 0 && icon != 0) return FromHandle(icon);
        return FromHandle(Native.GetClassLongPtr(hwnd, -14)); // GCLP_HICON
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

    private static ImageSource? _fallback;

    private static ImageSource Fallback
    {
        get
        {
            if (_fallback is not null) return _fallback;
            var text = new FormattedText("\uECAA", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe Fluent Icons"), 32, ThemeService.Solid(Color.FromRgb(0xC9, 0xB8, 0xFF)), 1);
            var drawing = new GeometryDrawing(ThemeService.Solid(Color.FromRgb(0xC9, 0xB8, 0xFF)), null, text.BuildGeometry(new Point()));
            _fallback = new DrawingImage(drawing);
            _fallback.Freeze();
            return _fallback;
        }
    }
}

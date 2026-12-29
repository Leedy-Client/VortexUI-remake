using System.Runtime.InteropServices;
using VortexUI.Core;

namespace VortexUI.Platform;

/// <summary>Installiertes Programm. Die Kennung ist der Pfad seines Pakets, zum Beispiel "/Applications/Safari.app".</summary>
public sealed record AppEntry(string Id, string Name, string? TargetPath)
{
    public string ShellPath => Id;
    public static string ToShellPath(string id) => id;
}

public static class AppCatalog
{
    private static List<AppEntry> _apps = [];
    private static DateTime _loadedUtc;
    private static Task<List<AppEntry>>? _loading;
    private static readonly Lock Gate = new();

    public static IReadOnlyList<AppEntry> Apps => _apps;
    /// <summary>Kommt aus einem Hintergrundthread.</summary>
    public static event Action? Updated;

    public static Task<List<AppEntry>> RefreshAsync(TimeSpan? maxAge = null)
    {
        lock (Gate)
        {
            if (_loading is { IsCompleted: false }) return _loading;
            if (_apps.Count > 0 && maxAge is { } age && DateTime.UtcNow - _loadedUtc < age) return Task.FromResult(_apps);
            return _loading = Task.Run(Load);
        }
    }

    private static List<AppEntry> Load()
    {
        try
        {
            var apps = ObjC.Available ? ObjC.Pool(Enumerate) : Samples;
            var changed = !apps.SequenceEqual(_apps);
            (_apps, _loadedUtc) = (apps, DateTime.UtcNow);
            if (changed) Updated?.Invoke();
        }
        catch (Exception ex) { Log.Error("App-Liste konnte nicht gelesen werden", ex); }
        return _apps;
    }

    /// <summary>Für Tests ohne macOS.</summary>
    private static readonly List<AppEntry> Samples = [.. new[] { "Finder", "Safari", "Mail", "Musik", "Fotos", "Kalender", "Notizen", "Terminal" }.Select(n => new AppEntry($"/Applications/{n}.app", n, $"/Applications/{n}.app"))];

    private static List<AppEntry> Enumerate()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var files = ObjC.Send(ObjC.Class("NSFileManager"), "defaultManager");
        var found = new List<string> { "/System/Library/CoreServices/Finder.app" };
        foreach (var root in new[] { "/Applications", "/System/Applications", home + "/Applications" }) Collect(root, 2, found);
        return [.. found.Distinct().Select(path => new AppEntry(path, DisplayName(files, path), path)).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Programme eines Ordners und seiner Unterordner, aber nicht die Hilfsprogramme im Inneren eines Pakets.</summary>
    private static void Collect(string folder, int depth, List<string> found)
    {
        try
        {
            foreach (var path in Directory.EnumerateDirectories(folder))
            {
                if (path.EndsWith(".app", StringComparison.OrdinalIgnoreCase)) found.Add(path);
                else if (depth > 0 && !Path.GetFileName(path).StartsWith('.')) Collect(path, depth - 1, found);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static string DisplayName(IntPtr files, string path)
    {
        var name = ObjC.Text(ObjC.Send(files, "displayNameAtPath:", ObjC.String(path))) ?? Path.GetFileName(path);
        return name.EndsWith(".app", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    public static string? ShortcutTarget(string link) => null;
    public static AppEntry? FindById(string id) => _apps.Find(a => Same(a.Id, id));
    public static AppEntry? FindFor(AppWindow window) => window.AppId is { } id ? FindById(id) : null;
    public static bool Matches(string pinnedId, AppWindow window) => Same(pinnedId, window.AppId);

    /// <summary>Safari und andere Programme von Apple laufen unter einem anderen Pfad, als der Programmeordner zeigt. Dann entscheidet der Paketname.</summary>
    private static bool Same(string a, string? b) => a.Equals(b, StringComparison.OrdinalIgnoreCase)
        || a.EndsWith(".app", StringComparison.OrdinalIgnoreCase) && Path.GetFileName(a).Equals(Path.GetFileName(b), StringComparison.OrdinalIgnoreCase);
}

public static class RecentApps
{
    [DllImport("/System/Library/Frameworks/CoreServices.framework/CoreServices")] private static extern IntPtr MDItemCreate(IntPtr allocator, IntPtr path);
    [DllImport("/System/Library/Frameworks/CoreServices.framework/CoreServices")] private static extern IntPtr MDItemCopyAttribute(IntPtr item, IntPtr name);

    /// <summary>Zuletzt gestartete Programme. macOS führt dieses Datum selbst, nur auf diesem Mac.</summary>
    public static List<(string Id, DateTime LastUsed)> Read()
    {
        if (!ObjC.Available) return [];
        var result = new List<(string, DateTime)>();
        ObjC.Pool(() =>
        {
            foreach (var app in AppCatalog.Apps)
            {
                var item = MDItemCreate(0, ObjC.String(app.Id));
                if (item == 0) continue;
                var date = MDItemCopyAttribute(item, ObjC.String("kMDItemLastUsedDate"));
                if (date != 0) { result.Add((app.Id, DateTime.UnixEpoch.AddSeconds(ObjC.SendDouble(date, "timeIntervalSince1970")))); WindowTracker.CFRelease(date); }
                WindowTracker.CFRelease(item);
            }
        });
        return [.. result.OrderByDescending(r => r.Item2)];
    }
}

/// <summary>Pixel eines Symbols: BGRA, vormultipliziert, von oben nach unten.</summary>
public sealed record IconPixels(int Width, int Height, byte[] Bgra);

public static class ShellIcons
{
    private const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    [DllImport(CG)] private static extern IntPtr CGColorSpaceCreateDeviceRGB();
    [DllImport(CG)] private static extern void CGColorSpaceRelease(IntPtr space);
    [DllImport(CG)] private static extern unsafe IntPtr CGBitmapContextCreate(byte* data, nint width, nint height, nint bits, nint stride, IntPtr space, uint info);
    [DllImport(CG)] private static extern void CGContextDrawImage(IntPtr context, CGRect rect, IntPtr image);
    [DllImport(CG)] private static extern void CGContextRelease(IntPtr context);

    private const string ImageIO = "/System/Library/Frameworks/ImageIO.framework/ImageIO";
    [DllImport(ImageIO)] private static extern IntPtr CGImageSourceCreateWithData(IntPtr data, IntPtr options);
    [DllImport(ImageIO)] private static extern IntPtr CGImageSourceCreateThumbnailAtIndex(IntPtr source, nint index, IntPtr options);

    /// <summary>Wandelt Bilder, die nur macOS lesen kann, in PNG um, zum Beispiel HEIC vom iPhone. Hochkant aufgenommene stehen danach richtig.</summary>
    public static unsafe byte[]? ToPng(byte[] data) => !ObjC.Available ? null : ObjC.Pool(() =>
    {
        IntPtr bytes;
        fixed (byte* start = data) bytes = ObjC.Send(ObjC.Class("NSData"), "dataWithBytes:length:", (IntPtr)start, data.Length);
        var source = CGImageSourceCreateWithData(bytes, 0);
        if (source == 0) return null;
        var options = ObjC.Send(ObjC.Class("NSMutableDictionary"), "dictionary");
        foreach (var (key, value) in new[] { ("kCGImageSourceCreateThumbnailFromImageAlways", 1), ("kCGImageSourceCreateThumbnailWithTransform", 1), ("kCGImageSourceThumbnailMaxPixelSize", 8192) })
            ObjC.Send(options, "setObject:forKey:", ObjC.Send(ObjC.Class("NSNumber"), "numberWithInteger:", value), ObjC.String(key));
        var picture = CGImageSourceCreateThumbnailAtIndex(source, 0, options);
        WindowTracker.CFRelease(source);
        if (picture == 0) return null;
        var bitmap = ObjC.Send(ObjC.Send(ObjC.Send(ObjC.Class("NSBitmapImageRep"), "alloc"), "initWithCGImage:", picture), "autorelease");
        WindowTracker.CFRelease(picture);
        var png = ObjC.Send(bitmap, "representationUsingType:properties:", 4 /* PNG */, ObjC.Send(ObjC.Class("NSDictionary"), "dictionary"));
        if (png == 0) return null;
        var result = new byte[(int)ObjC.Send(png, "length")];
        Marshal.Copy(ObjC.Send(png, "bytes"), result, 0, result.Length);
        return result;
    });

    public static Task<IconPixels?> LoadAsync(string path, int size) => Task.Run(() => ObjC.Available ? ObjC.Pool(() => Load(path, size)) : null);

    private static unsafe IconPixels? Load(string path, int size)
    {
        IntPtr image;
        if (path == "shell:RecycleBinFolder") image = ObjC.Send(ObjC.Class("NSImage"), "imageNamed:", ObjC.String("NSTrashFull"));
        else
        {
            var file = Launcher.ToPath(path);
            if (!File.Exists(file) && !Directory.Exists(file)) return null;
            // Safari ist seit macOS 13 eine Verknüpfung. Ohne Auflösen trägt das Symbol einen Pfeil.
            file = File.ResolveLinkTarget(file, returnFinalTarget: true)?.FullName ?? file;
            image = ObjC.Send(ObjC.Send(ObjC.Class("NSWorkspace"), "sharedWorkspace"), "iconForFile:", ObjC.String(file));
        }
        var frame = new CGRect(0, 0, size, size);
        var picture = ObjC.Send(image, "CGImageForProposedRect:context:hints:", (IntPtr)(&frame), 0, 0);
        if (picture == 0) return null;
        var pixels = new byte[size * size * 4];
        var space = CGColorSpaceCreateDeviceRGB();
        fixed (byte* data = pixels)
        {
            var context = CGBitmapContextCreate(data, size, size, 8, size * 4, space, 2 | 2 << 12 /* BGRA, vormultipliziert */);
            if (context != 0) { CGContextDrawImage(context, new CGRect(0, 0, size, size), picture); CGContextRelease(context); }
        }
        CGColorSpaceRelease(space);
        return new IconPixels(size, size, pixels);
    }
}

using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using VortexUI.Core;

namespace VortexUI.Platform;

/// <summary>Installiertes Programm aus dem Windows-Ordner "Anwendungen" (klassische und Store-Apps).</summary>
public sealed record AppEntry(string Id, string Name, string? TargetPath)
{
    public string ShellPath => ToShellPath(Id);

    /// <summary>Pfade und ms-Adressen bleiben, App-Kennungen werden über shell:AppsFolder angesprochen.</summary>
    public static string ToShellPath(string id) =>
        id.Length > 2 && id[1] == ':' || id.StartsWith(@"\\", StringComparison.Ordinal) || id.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
            ? id
            : $@"shell:AppsFolder\{id}";
}

public static class AppCatalog
{
    private static List<AppEntry> _apps = [];
    private static DateTime _loadedUtc;
    private static Task<List<AppEntry>>? _loading;
    private static readonly Lock Gate = new();

    public static IReadOnlyList<AppEntry> Apps => _apps;
    public static event Action? Updated;

    public static Task<List<AppEntry>> RefreshAsync(TimeSpan? maxAge = null)
    {
        lock (Gate)
        {
            if (_loading is { IsCompleted: false }) return _loading;
            if (_apps.Count > 0 && maxAge is { } age && DateTime.UtcNow - _loadedUtc < age) return Task.FromResult(_apps);
            return _loading = LoadAsync();
        }
    }

    private static async Task<List<AppEntry>> LoadAsync()
    {
        try
        {
            var apps = await ShellWorker.Shared.Run(Enumerate).ConfigureAwait(false);
            var changed = !apps.SequenceEqual(_apps);
            _apps = apps;
            _loadedUtc = DateTime.UtcNow;
            if (changed) Updated?.Invoke();
        }
        catch (Exception ex) { Log.Error("App-Liste konnte nicht gelesen werden", ex); }
        return _apps;
    }

    private static List<AppEntry> Enumerate()
    {
        var result = new List<AppEntry>();
        var iid = typeof(IShellItem).GUID;
        if (Native.SHCreateItemFromParsingName("shell:AppsFolder", 0, ref iid, out var folderObject) != 0) return result;
        var bhidEnum = new Guid("94F60519-2850-4924-AA5A-D15E84868039");
        var enumIid = typeof(IEnumShellItems).GUID;
        if (((IShellItem)folderObject).BindToHandler(0, ref bhidEnum, ref enumIid, out var enumObject) != 0) return result;
        var items = (IEnumShellItems)enumObject;
        while (items.Next(1, out var item, out var fetched) == 0 && fetched == 1)
        {
            try
            {
                var name = Take(item.GetDisplayName(0, out var n), n);
                var id = Take(item.GetDisplayName(0x80018001 /* PARENTRELATIVEPARSING */, out var p), p);
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(id)) continue;
                string? target = null;
                if (item is IShellItem2 item2)
                {
                    var key = PROPERTYKEY.LinkTarget;
                    target = Take(item2.GetString(ref key, out var t), t);
                }
                if (IsNoise(name, id, target)) continue;
                result.Add(new AppEntry(id, name, string.IsNullOrEmpty(target) ? null : target));
            }
            finally { Marshal.ReleaseComObject(item); }
        }
        return [.. result.DistinctBy(a => a.Id).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Ziel einer Verknüpfung oder null, wenn es sie nicht gibt.</summary>
    public static string? ShortcutTarget(string link)
    {
        var iid = typeof(IShellItem2).GUID;
        if (!File.Exists(link) || Native.SHCreateItemFromParsingName(link, 0, ref iid, out var item) != 0) return null;
        var key = PROPERTYKEY.LinkTarget;
        try { return Take(((IShellItem2)item).GetString(ref key, out var text), text); }
        finally { Marshal.ReleaseComObject(item); }
    }

    private static string? Take(int hr, IntPtr text)
    {
        if (hr != 0 || text == 0) return null;
        try { return Marshal.PtrToStringUni(text); }
        finally { Marshal.FreeCoTaskMem(text); }
    }

    private static bool IsNoise(string name, string id, string? target)
    {
        if (id.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return true;
        if (target is not null && Path.GetExtension(target).ToLowerInvariant() is ".txt" or ".url" or ".html" or ".htm" or ".chm" or ".pdf" or ".rtf") return true;
        return name.Contains("uninstall", StringComparison.OrdinalIgnoreCase) || name.Contains("deinstall", StringComparison.OrdinalIgnoreCase);
    }

    public static AppEntry? FindById(string id) => _apps.Find(a => a.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Ordnet ein Fenster einem installierten Programm zu.</summary>
    public static AppEntry? FindFor(AppWindow window)
    {
        if (window.AppId is { } id && FindById(id) is { } byId) return byId;
        if (window.ExePath is not { } path) return null;
        return _apps.Find(a => path.Equals(a.TargetPath, StringComparison.OrdinalIgnoreCase)) ?? _apps.Find(a => AppFamily.Belongs(a.TargetPath, a.Name, path));
    }

    public static bool Matches(string pinnedId, AppWindow window)
    {
        if (pinnedId.Equals(window.AppId, StringComparison.OrdinalIgnoreCase) || pinnedId.Equals(window.ExePath, StringComparison.OrdinalIgnoreCase)) return true;
        return FindById(pinnedId) is { } app && AppFamily.Belongs(app.TargetPath, app.Name, window.ExePath) && (window.AppId is null || FindById(window.AppId) is null);
    }
}

public static class RecentApps
{
    /// <summary>
    /// Zuletzt gestartete Programme aus UserAssist. Dort führt Windows selbst Buch (nur lokal, Namen in ROT13).
    /// </summary>
    public static List<(string Id, DateTime LastUsed)> Read()
    {
        var result = new List<(string, DateTime)>();
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist\{CEBFF5CD-ACE2-4F4F-9178-9926F41749EA}\Count");
            if (key is null) return result;
            foreach (var name in key.GetValueNames())
            {
                if (key.GetValue(name) is not byte[] { Length: >= 68 } data) continue;
                var time = BitConverter.ToInt64(data, 60);
                if (time <= 0) continue;
                result.Add((Rot13(name), DateTime.FromFileTimeUtc(time)));
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or ArgumentOutOfRangeException) { Log.Warn("UserAssist nicht lesbar: " + ex.Message); }
        return [.. result.OrderByDescending(r => r.Item2)];
    }

    private static string Rot13(string text) => string.Create(text.Length, text, (span, source) =>
    {
        for (var i = 0; i < span.Length; i++)
        {
            var c = source[i];
            span[i] = c switch
            {
                >= 'a' and <= 'z' => (char)((c - 'a' + 13) % 26 + 'a'),
                >= 'A' and <= 'Z' => (char)((c - 'A' + 13) % 26 + 'A'),
                _ => c,
            };
        }
    });
}

public static class Launcher
{
    public static event Action<string, string>? Failed;

    public static bool Start(AppEntry app, bool asAdmin = false) => Open(app.ShellPath, app.Name, asAdmin: asAdmin);
    public static bool StartId(string id, string name, bool asAdmin = false) => Open(AppEntry.ToShellPath(id), name, asAdmin: asAdmin);

    /// <summary>Echter Pfad zu einem Ordnerkürzel. Andere Ziele bleiben, wie sie sind.</summary>
    public static string ToPath(string target) => target == SystemLinks.Downloads ? Native.SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, 0) : target;

    public static bool Open(string target, string? displayName = null, string? arguments = null, bool asAdmin = false)
    {
        try
        {
            var info = new ProcessStartInfo(target, arguments ?? "") { UseShellExecute = true, WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) };
            if (asAdmin) info.Verb = "runas";
            using var process = Process.Start(info);
            return true;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { return false; } // UAC abgelehnt.
        catch (Exception ex)
        {
            Log.Error($"Start fehlgeschlagen: {target}", ex);
            Failed?.Invoke(displayName ?? target, ex.Message);
            return false;
        }
    }
}

/// <summary>Pixel eines Shell-Symbols: BGRA, vormultipliziert, von oben nach unten.</summary>
public sealed record IconPixels(int Width, int Height, byte[] Bgra);

public static class ShellIcons
{
    public static Task<IconPixels?> LoadAsync(string shellPath, int size) => ShellWorker.Shared.Run(() => Load(shellPath, size));

    private static IconPixels? Load(string shellPath, int size)
    {
        var iid = typeof(IShellItemImageFactory).GUID;
        if (Native.SHCreateItemFromParsingName(shellPath, 0, ref iid, out var item) != 0) return null;
        try
        {
            var hr = ((IShellItemImageFactory)item).GetImage(new SIZE { Width = size, Height = size }, 0x4 /* ICONONLY */, out var bitmap);
            if (hr != 0 || bitmap == 0) return null;
            try { return Read(bitmap); }
            finally { Native.DeleteObject(bitmap); }
        }
        finally { Marshal.ReleaseComObject(item); }
    }

    private static IconPixels? Read(IntPtr hbitmap)
    {
        if (Native.GetObject(hbitmap, Marshal.SizeOf<BITMAP>(), out var bm) == 0) return null;
        int width = bm.bmWidth, height = Math.Abs(bm.bmHeight);
        var header = new BITMAPINFOHEADER { biSize = Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = width, biHeight = -height, biPlanes = 1, biBitCount = 32 };
        var pixels = new byte[width * height * 4];
        var dc = Native.GetDC(0);
        try { if (Native.GetDIBits(dc, hbitmap, 0, (uint)height, pixels, ref header, 0) == 0) return null; }
        finally { Native.ReleaseDC(0, dc); }
        // Alte Symbole ohne Alphakanal wären sonst komplett durchsichtig.
        var hasAlpha = false;
        for (var i = 3; i < pixels.Length; i += 4) if (pixels[i] != 0) { hasAlpha = true; break; }
        if (!hasAlpha) for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        return new IconPixels(width, height, pixels);
    }
}

using VortexUI.Core;

namespace VortexUI.Platform;

/// <summary>Was Steam über sich selbst hinterlegt. Auf dem Mac steht es in der Datei registry.vdf, aufgebaut wie die Registry unter Windows.</summary>
public static class SteamInstall
{
    private static readonly string Folder = Environment.GetEnvironmentVariable("VORTEXUI_STEAMKEY") is { Length: > 0 } test ? test
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "Steam");

    public static string? Root() => Directory.Exists(Path.Combine(Folder, "steamapps")) ? Folder : null;

    private static VdfNode? Read()
    {
        try { return Vdf.Parse(File.ReadAllText(Path.Combine(Folder, "registry.vdf"))).Find("Registry", "HKCU", "Software", "Valve", "Steam"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException) { return null; }
    }

    /// <summary>Kennung des laufenden Spiels, 0 = keines.</summary>
    public static uint RunningApp() => unchecked((uint)(Read()?.Number("RunningAppID") ?? 0));

    /// <summary>Angemeldetes Konto oder null.</summary>
    public static string? ActiveAccount() => Read()?["ActiveProcess"]?.Number("ActiveUser") is { } user and not 0 ? unchecked((uint)user).ToString() : null;

    /// <summary>Meldet aus einem Hintergrundthread, wenn sich das laufende Spiel ändern könnte.</summary>
    public static IDisposable? Watch(Action changed)
    {
        if (Root() is null) return null;
        var watcher = new FileSystemWatcher(Folder, "registry.vdf") { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName };
        watcher.Changed += (_, _) => changed();
        watcher.Created += (_, _) => changed();
        watcher.Renamed += (_, _) => changed();
        watcher.EnableRaisingEvents = true;
        return watcher;
    }
}

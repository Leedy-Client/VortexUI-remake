using System.Diagnostics;
using System.Runtime.InteropServices;
using VortexUI.Core;

namespace VortexUI.Platform;

/// <summary>Wörter, die unter Windows anders heißen. Gegenstück: VortexUI.Platform/Os.cs.</summary>
public static class Os
{
    public const string Name = "macOS", Machine = "Mac", Files = "Finder", TaskManager = "Aktivitätsanzeige", Search = "Finder-Suche", Control = "Cmd", Bar = "Leiste";

    public static bool IsMac => true;
    public static string Pick(string windows, string mac) => mac;
}

public sealed record SystemLink(string Name, string Glyph, string Target, string? Arguments = null, string Keywords = "", bool Admin = false)
{
    public void Open() => Launcher.Open(Target, Name, Arguments, Admin);
}

/// <summary>Direkte Wege zu den Werkzeugen von macOS.</summary>
public static class SystemLinks
{
    private const string Pane = "x-apple.systempreferences:", Tools = "/System/Applications/Utilities/";

    public static readonly SystemLink WindowsSettings = new("Systemeinstellungen", "\uE713", Pane, null, "settings optionen einstellungen");
    public static readonly SystemLink Explorer = new("Finder", "\uEC50", "~", null, "dateien ordner files");
    public static readonly SystemLink TaskManager = new("Aktivitätsanzeige", "\uE9D9", Tools + "Activity Monitor.app", null, "prozesse leistung task manager");

    public const string Downloads = "~/Downloads";

    public static readonly IReadOnlyList<SystemLink> Main =
    [
        WindowsSettings,
        TaskManager,
        Explorer,
        new("Terminal", "\uE756", Tools + "Terminal.app", null, "konsole shell"),
        new("Netzwerk", "\uE968", Pane + "com.apple.preference.network", null, "internet wlan lan network"),
        new("Ton", "\uE767", Pane + "com.apple.preference.sound", null, "audio sound lautsprecher mikrofon"),
        new("Monitore", "\uE7F4", Pane + "com.apple.preference.displays", null, "bildschirm auflösung display"),
        new("Benutzer & Gruppen", "\uE77B", Pane + "com.apple.preferences.users", null, "konto anmeldung user account"),
        new("Festplattendienstprogramm", "\uEDA2", Tools + "Disk Utility.app", null, "festplatte partition disk"),
        new("Softwareupdate", "\uE895", Pane + "com.apple.preferences.softwareupdate", null, "aktualisierung update"),
    ];

    public static readonly IReadOnlyList<SystemLink> More =
    [
        new("Batterie", "\uE83E", Pane + "com.apple.preference.battery", null, "strom akku energie power"),
        new("Bluetooth", "\uE702", Pane + "com.apple.preferences.Bluetooth", null, "kopfhörer maus"),
        new("Mitteilungen", "\uEA8F", Pane + "com.apple.preference.notifications", null, "nicht stören benachrichtigungen"),
        new("Datum & Uhrzeit", "\uE823", Pane + "com.apple.preference.datetime", null, "zeitzone uhr"),
        new("Sprache & Region", "\uF2B7", Pane + "com.apple.Localization", null, "tastatur layout"),
        new("Tastatur", "\uE765", Pane + "com.apple.preference.keyboard", null, "kurzbefehle"),
        new("Maus", "\uE962", Pane + "com.apple.preference.mouse", null, "zeiger"),
        new("Trackpad", "\uE962", Pane + "com.apple.preference.trackpad", null, "gesten"),
        new("Sicherheit & Datenschutz", "\uE72E", Pane + "com.apple.preference.security", null, "firewall kamera mikrofon berechtigungen"),
        new("Dock & Menüleiste", "\uE90E", Pane + "com.apple.preference.dock", null, "leiste"),
        new("Time Machine", "\uE81C", Pane + "com.apple.prefs.backup", null, "backup sicherung"),
        new("Systeminformationen", "\uE946", Tools + "System Information.app", null, "hardware"),
        new("Konsole", "\uE7BA", Tools + "Console.app", null, "protokoll log ereignis"),
        new("Bildschirmfoto", "\uE722", Tools + "Screenshot.app", null, "screenshot aufnahme"),
        new("App Store", "\uE719", "/System/Applications/App Store.app", null, "programme laden"),
        new("Papierkorb", "\uE74D", "~/.Trash", null, "gelöscht trash"),
    ];

    public static IEnumerable<SystemLink> All => Main.Concat(More);

    public static readonly IReadOnlyList<(string Name, string Glyph, string Path)> Folders =
    [
        ("Downloads", "\uE896", Downloads),
        ("Schreibtisch", "\uE8FC", "~/Desktop"),
        ("Dokumente", "\uE8A5", "~/Documents"),
        ("Musik", "\uE8D6", "~/Music"),
        ("Bilder", "\uE8B9", "~/Pictures"),
        ("Filme", "\uE714", "~/Movies"),
    ];
}

public static class RecycleBin
{
    /// <summary>Den Papierkorb leert der Finder selbst. Beim ersten Mal fragt macOS, ob VortexUI ihn steuern darf.</summary>
    public static void Empty() => Task.Run(() => ObjC.Run("/usr/bin/osascript", ["-e", "tell application \"Finder\" to empty trash"], 60_000));
}

public static class Power
{
    public static bool CanHibernate => false;
    public static bool CanSleep => true;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int LockScreen();

    /// <summary>Für die Bildschirmsperre bietet macOS keinen offiziellen Aufruf. Fehlt der übliche, geht der Bildschirm aus.</summary>
    public static void Lock()
    {
        if (!ObjC.Available) return;
        if (NativeLibrary.TryLoad("/System/Library/PrivateFrameworks/login.framework/Versions/Current/login", out var library) && NativeLibrary.TryGetExport(library, "SACLockScreenImmediate", out var call))
            Marshal.GetDelegateForFunctionPointer<LockScreen>(call)();
        else Task.Run(() => ObjC.Run("/usr/bin/pmset", ["displaysleepnow"]));
    }

    public static void Sleep() => Task.Run(() => ObjC.Run("/usr/bin/pmset", ["sleepnow"]));
    public static void Hibernate() => Sleep();
    // Programme mit ungesicherten Dokumenten fragen vorher selbst nach.
    public static void SignOut() => Ask("log out");
    public static void Restart() => Ask("restart");
    public static void ShutDown() => Ask("shut down");

    private static void Ask(string command) => Task.Run(() => ObjC.Run("/usr/bin/osascript", ["-e", $"tell application \"System Events\" to {command}"], 60_000));
}

public sealed record FileHit(string Name, string Path, bool IsFolder);

/// <summary>Dateisuche über Spotlight, also ohne eigenes Durchsuchen der Festplatte.</summary>
public static class FileSearch
{
    public static Task<List<FileHit>> FindAsync(string query, int max, CancellationToken ct) => Task.Run<List<FileHit>>(() =>
    {
        // Wie unter Windows bleiben nur Buchstaben, Ziffern, "-", "_" und "." übrig: keine Einschleusung in die Suchanfrage möglich.
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string([.. w.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.')])).Where(w => w.Length > 0).ToList();
        if (words.Count == 0) return [];
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var text = ObjC.Run("/usr/bin/mdfind", ["-onlyin", home, string.Join(" && ", words.Select(w => $"kMDItemFSName == \"*{w}*\"cd"))], 5000, ct) ?? "";
        return [.. text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(p => !p.StartsWith(home + "/Library/", StringComparison.Ordinal)).Take(2000)
            .Select(p => new FileHit(Path.GetFileName(p), p, Directory.Exists(p) && !p.EndsWith(".app", StringComparison.OrdinalIgnoreCase)))
            .Select(h => (Hit: h, Score: SearchRanker.ScoreFile(query, h.Name, h.Path, h.IsFolder))).Where(r => r.Score > 0).OrderByDescending(r => r.Score).Take(max).Select(r => r.Hit)];
    }, ct);
}

public sealed class Launcher
{
    private Launcher() { }

    /// <summary>Kommt aus einem Hintergrundthread.</summary>
    public static event Action<string, string>? Failed;

    public static bool Start(AppEntry app, bool asAdmin = false) => Open(app.Id, app.Name);
    public static bool StartId(string id, string name, bool asAdmin = false) => Open(id, name);

    private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>Ordnerkürzel des gemeinsamen Quelltexts und "~" als Pfad. Andere Ziele bleiben, wie sie sind.</summary>
    public static string ToPath(string target) => target switch
    {
        "shell:Desktop" => Path.Combine(Home, "Desktop"),
        "shell:Downloads" => Path.Combine(Home, "Downloads"),
        "shell:RecycleBinFolder" => Path.Combine(Home, ".Trash"),
        "~" => Home,
        _ => target.StartsWith("~/", StringComparison.Ordinal) ? Path.Combine(Home, target[2..]) : target,
    };

    private static readonly Dictionary<string, string> Panes = new()
    {
        ["yourinfo"] = "com.apple.preferences.users", ["network-status"] = "com.apple.preference.network", ["sound"] = "com.apple.preference.sound",
        ["dateandtime"] = "com.apple.preference.datetime", ["powersleep"] = "com.apple.preference.battery", ["notifications"] = "com.apple.preference.notifications",
    };

    public static bool Open(string target, string? displayName = null, string? arguments = null, bool asAdmin = false)
    {
        const string select = "/select,\"", settings = "ms-settings:", search = "ms-search:query=";
        List<string> call;
        if (arguments?.StartsWith(select, StringComparison.Ordinal) == true) call = ["-R", arguments[select.Length..].TrimEnd('"')];
        else if (target == settings + "storagesense")
            call = [Environment.OSVersion.Version.Major >= 13 ? "x-apple.systempreferences:com.apple.settings.Storage" : "/System/Library/CoreServices/Applications/Storage Management.app"];
        else if (target.StartsWith(settings, StringComparison.Ordinal)) call = ["x-apple.systempreferences:" + Panes.GetValueOrDefault(target[settings.Length..], "")];
        else if (target.StartsWith(search, StringComparison.Ordinal))
        {
            if (ObjC.Available) ObjC.Pool(() => { ObjC.Send(ObjC.Send(ObjC.Class("NSWorkspace"), "sharedWorkspace"), "showSearchResultsForQueryString:", ObjC.String(Uri.UnescapeDataString(target[search.Length..]))); });
            return true;
        }
        else
        {
            var path = ToPath(target);
            // Ein Pfad mit "-" am Anfang wäre sonst ein Schalter von "open".
            call = path.StartsWith('-') ? ["./" + path] : [path];
            if (!string.IsNullOrWhiteSpace(arguments)) call.AddRange(["--args", .. arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries)]);
        }
        if (!ObjC.Available) { Log.Info($"Start (nur Test): {string.Join(' ', call)}"); return true; }
        Task.Run(() =>
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo("/usr/bin/open", call) { RedirectStandardError = true, UseShellExecute = false })!;
                var error = process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode == 0) return;
                Log.Warn($"Start fehlgeschlagen: {target}: {error.Trim()}");
                Failed?.Invoke(displayName ?? target, error.Trim());
            }
            catch (Exception ex) { Log.Error($"Start fehlgeschlagen: {target}", ex); Failed?.Invoke(displayName ?? target, ex.Message); }
        });
        return true;
    }
}

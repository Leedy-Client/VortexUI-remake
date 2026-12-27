using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using VortexUI.Core;

namespace VortexUI.Platform;

public sealed record SystemLink(string Name, string Glyph, string Target, string? Arguments = null, string Keywords = "", bool Admin = false)
{
    public void Open() => Launcher.Open(Target, Name, Arguments, Admin);
}

/// <summary>Direkte Wege zu den Windows-Werkzeugen, damit ohne Taskleiste nichts verloren geht.</summary>
public static class SystemLinks
{
    private static readonly string Sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
    private static string Msc(string file) => Path.Combine(Sys, file);

    public static readonly SystemLink WindowsSettings = new("Windows-Einstellungen", "\uE713", "ms-settings:", null, "settings optionen systemsteuerung");
    public static readonly SystemLink Explorer = new("Datei-Explorer", "\uEC50", "explorer.exe", null, "dateien ordner files");
    public static readonly SystemLink TaskManager = new("Task-Manager", "\uE9D9", Msc("Taskmgr.exe"), null, "prozesse taskmgr leistung");

    public static readonly IReadOnlyList<SystemLink> Main =
    [
        WindowsSettings,
        TaskManager,
        new("Geräte-Manager", "\uE772", Msc("mmc.exe"), "devmgmt.msc", "treiber hardware device manager"),
        new("Dienste", "\uE912", Msc("mmc.exe"), "services.msc", "diensteverwaltung services"),
        Explorer,
        new("Netzwerk", "\uE968", "ms-settings:network-status", null, "internet wlan lan network"),
        new("Sound", "\uE767", "ms-settings:sound", null, "audio lautsprecher mikrofon ton"),
        new("Energieoptionen", "\uE945", "ms-settings:powersleep", null, "strom akku standby power"),
        new("Benutzerkonten", "\uE77B", "ms-settings:yourinfo", null, "konto anmeldung user account"),
        new("Windows-Suche", "\uE721", "ms-search:", null, "suchen search"),
        new("Systemsteuerung", "\uE770", "control.exe", null, "control panel"),
        new("Terminal", "\uE756", "wt.exe", null, "powershell cmd konsole eingabeaufforderung"),
    ];

    public static readonly IReadOnlyList<SystemLink> More =
    [
        new("Datenträgerverwaltung", "\uEDA2", Msc("mmc.exe"), "diskmgmt.msc", "festplatte partition"),
        new("Ereignisanzeige", "\uE7BA", Msc("mmc.exe"), "eventvwr.msc", "event log protokoll"),
        new("Computerverwaltung", "\uE7F4", Msc("mmc.exe"), "compmgmt.msc", "verwaltung"),
        new("Aufgabenplanung", "\uE787", Msc("mmc.exe"), "taskschd.msc", "task scheduler"),
        new("Registrierungs-Editor", "\uE74C", "regedit.exe", null, "registry regedit"),
        new("Systeminformationen", "\uE946", "msinfo32.exe", null, "msinfo"),
        new("Netzwerkverbindungen", "\uE839", "ncpa.cpl", null, "adapter ncpa"),
        new("Klassische Energieoptionen", "\uE83E", "powercfg.cpl", null, "energiesparplan"),
        new("Klassische Soundeinstellungen", "\uE995", "mmsys.cpl", null, "wiedergabegerät aufnahmegerät"),
        new("Apps deinstallieren", "\uE74D", "ms-settings:appsfeatures", null, "programme entfernen features"),
        new("Windows Update", "\uE895", "ms-settings:windowsupdate", null, "aktualisierung"),
        new("Anzeige", "\uE7F4", "ms-settings:display", null, "bildschirm auflösung monitor display hdr"),
        new("Bluetooth und Geräte", "\uE702", "ms-settings:bluetooth", null, "kopfhörer maus"),
        new("WLAN", "\uE701", "ms-settings:network-wifi", null, "wifi drahtlos"),
        new("VPN", "\uE705", "ms-settings:network-vpn", null, ""),
        new("Proxy", "\uE774", "ms-settings:network-proxy", null, ""),
        new("Benachrichtigungen", "\uEA8F", "ms-settings:notifications", null, "nicht stören"),
        new("Datum und Uhrzeit", "\uE823", "ms-settings:dateandtime", null, "zeitzone uhr"),
        new("Sprache und Region", "\uF2B7", "ms-settings:regionlanguage", null, "tastatur layout"),
        new("Maus", "\uE962", "ms-settings:mousetouchpad", null, "zeiger touchpad"),
        new("Speicher", "\uEDA2", "ms-settings:storagesense", null, "festplatte platz bereinigen"),
        new("Datenschutz", "\uE72E", "ms-settings:privacy", null, "kamera mikrofon berechtigungen"),
        new("Windows-Sicherheit", "\uEA18", "windowsdefender:", null, "defender virus firewall"),
        new("Autostart-Apps", "\uE7B5", "ms-settings:startupapps", null, "startup"),
        new("Standard-Apps", "\uE71D", "ms-settings:defaultapps", null, "browser festlegen"),
        new("Papierkorb", "\uE74D", "shell:RecycleBinFolder", null, "gelöscht recycle"),
    ];

    public static IEnumerable<SystemLink> All => Main.Concat(More);

    public static readonly IReadOnlyList<(string Name, string Glyph, string Path)> Folders =
    [
        ("Downloads", "\uE896", "shell:Downloads"),
        ("Desktop", "\uE8FC", "shell:Desktop"),
        ("Dokumente", "\uE8A5", "shell:Personal"),
        ("Musik", "\uE8D6", "shell:My Music"),
        ("Bilder", "\uE8B9", "shell:My Pictures"),
        ("Videos", "\uE714", "shell:My Video"),
    ];
}

public static class Power
{
    public static bool CanHibernate => Native.IsPwrHibernateAllowed();
    public static bool CanSleep => Native.IsPwrSuspendAllowed();
    public static void Lock() => Native.LockWorkStation();
    public static void Sleep() => Task.Run(() => Native.SetSuspendState(false, false, false));
    public static void Hibernate() => Task.Run(() => Native.SetSuspendState(true, false, false));
    public static void SignOut() => Shutdown("/l");
    public static void Restart() => Shutdown("/r /t 0");
    public static void ShutDown() => Shutdown("/s /hybrid /t 0");

    private static void Shutdown(string arguments) =>
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), arguments) { CreateNoWindow = true, UseShellExecute = false })?.Dispose();
}

public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "VortexUI";

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string value && value.Contains(Environment.ProcessPath ?? "?", StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>EXE, die beim Anmelden startet, gleich an welchem Ort sie liegt.</summary>
    public static string? Target
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string { Length: > 2 } value && value[0] == '"' && value.IndexOf('"', 1) is > 1 and var end ? value[1..end] : null;
        }
    }

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(ValueName, $"\"{Environment.ProcessPath}\" --autostart");
        else key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}

public sealed record FileHit(string Name, string Path, bool IsFolder);

/// <summary>Dateisuche über den Windows-Suchindex, also ohne eigenes Durchsuchen der Festplatte.</summary>
public static class FileSearch
{
    private static bool _unavailable;

    public static Task<List<FileHit>> FindAsync(string query, int max, CancellationToken ct) => Task.Run(() =>
    {
        var hits = new List<FileHit>();
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string(w.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.').ToArray())).Where(w => w.Length > 0).ToList();
        if (_unavailable || words.Count == 0) return hits;
        dynamic? connection = null, records = null;
        try
        {
            connection = Activator.CreateInstance(Type.GetTypeFromProgID("ADODB.Connection", throwOnError: true)!)!;
            records = Activator.CreateInstance(Type.GetTypeFromProgID("ADODB.Recordset", throwOnError: true)!)!;
            connection.Open("Provider=Search.CollatorDSO;Extended Properties='Application=Windows';");
            // Alle Zeichen außer Buchstaben, Ziffern, "-", "_" und "." sind oben entfernt: keine Einschleusung möglich.
            var filter = string.Join(" AND ", words.Select(w => $"System.FileName LIKE '%{w.Replace("_", "[_]")}%'"));
            records.Open($"SELECT TOP 400 System.ItemNameDisplay, System.ItemPathDisplay, System.ItemType FROM SystemIndex WHERE SCOPE='file:' AND {filter} ORDER BY System.DateModified DESC", connection);
            while (!records.EOF && !ct.IsCancellationRequested)
            {
                if (records.Fields.Item(0).Value is string name && records.Fields.Item(1).Value is string path)
                    hits.Add(new FileHit(name, path, records.Fields.Item(2).Value as string == "Directory"));
                records.MoveNext();
            }
        }
        catch (COMException ex)
        {
            Log.Warn("Windows-Suchindex nicht verfügbar: " + ex.Message);
            _unavailable = (uint)ex.HResult is 0x80040154 or 0x80070422; // Nicht registriert bzw. Dienst deaktiviert.
        }
        catch (Exception ex) { Log.Error("Dateisuche", ex); }
        finally
        {
            try { records?.Close(); } catch (Exception) { }
            try { connection?.Close(); } catch (Exception) { }
        }
        return [.. hits.Select(h => (Hit: h, Score: SearchRanker.ScoreFile(query, h.Name, h.Path, h.IsFolder))).Where(r => r.Score > 0).OrderByDescending(r => r.Score).Take(max).Select(r => r.Hit)];
    }, ct);
}

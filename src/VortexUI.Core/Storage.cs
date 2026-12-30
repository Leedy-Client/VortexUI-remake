using System.Text.Json;
using System.Text.Json.Serialization;

namespace VortexUI.Core;

public static class VortexPaths
{
    /// <summary>Datenordner. Über VORTEXUI_DATA umlenkbar (Tests, portabler Betrieb).</summary>
    public static string Data { get; } = ResolveData();

    public static string Settings => Path.Combine(Data, "settings.json");
    public static string Layouts => Path.Combine(Data, "layouts.json");
    public static string Session => Path.Combine(Data, "session.json");
    public static string Crashes => Path.Combine(Data, "crashes.json");
    public static string Logs => Path.Combine(Data, "logs");
    public static string Icons => Path.Combine(Data, "icons");
    public static string Timers => Path.Combine(Data, "timers.json");
    /// <summary>Zugang zu Discord, verschlüsselt. Gehört bewusst nicht zu den Wiederherstellungspunkten.</summary>
    public static string Discord => Path.Combine(Data, "discord.dat");
    public static string CustomWidgets => Path.Combine(Data, "widgets");
    public static string Lyrics => Path.Combine(Data, "lyrics");
    /// <summary>Cache und Cookies der Website-Widgets. Bewusst außerhalb des servergespeicherten Profils.</summary>
    public static string Web => Path.Combine(Local, "web");
    /// <summary>Hier legt die einzelne EXE ab, was als echte Datei gebraucht wird: Hintergründe, Player-Seite und Wächter.</summary>
    public static string Program => Path.Combine(Local, "programm");
    /// <summary>Heruntergeladene Updates und die vorherige Programmversion.</summary>
    public static string Updates => Path.Combine(Local, "updates");
    public static string UpdateJob => Path.Combine(Updates, "auftrag.json");
    public static string PreviousExe => Path.Combine(Updates, "vorher", "VortexUI.exe");
    public static string UpdateState => Path.Combine(Data, "updates.json");
    /// <summary>Antwort auf die Frage nach den Nutzerzahlen. Gehört bewusst nicht zu den Wiederherstellungspunkten.</summary>
    public static string Usage => Path.Combine(Data, "nutzung.json");
    public static string UpdateOutcome => Path.Combine(Data, "update-ergebnis.json");
    public static string Backups => Path.Combine(Data, "sicherungen");
    /// <summary>Welche fremden Fenster gerade verändert sind. Wird nach einem Absturz zum Zurücknehmen gebraucht.</summary>
    public static string Appearance => Path.Combine(Data, "app-designs.json");
    private static string Local => string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VORTEXUI_DATA"))
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VortexUI")
        : Data;

    private static string ResolveData()
    {
        var custom = Environment.GetEnvironmentVariable("VORTEXUI_DATA");
        var path = string.IsNullOrWhiteSpace(custom)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VortexUI")
            : Path.GetFullPath(custom);
        Directory.CreateDirectory(path);
        return path;
    }
}

/// <summary>Speichert JSON so, dass ein Absturz mitten im Schreiben nie die Einstellungen zerstört.</summary>
public static class JsonStore
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static T Load<T>(string path) where T : class, new()
    {
        foreach (var candidate in new[] { path, path + ".bak" })
        {
            try
            {
                if (!File.Exists(candidate)) continue;
                var value = JsonSerializer.Deserialize<T>(ReadShared(candidate), Options);
                if (value is null) continue;
                if (candidate != path) Log.Warn($"{Path.GetFileName(path)} war unlesbar, Sicherung geladen.");
                return value;
            }
            catch (Exception ex)
            {
                Log.Error($"{candidate} konnte nicht gelesen werden", ex);
                TryPreserveCorrupt(candidate);
            }
        }
        return new T();
    }

    public static void Save<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // App und Wächter schreiben dieselbe Sitzungsdatei, daher je Prozess eine eigene Zwischendatei.
        var temp = $"{path}.{Environment.ProcessId}.tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, value, Options);
            stream.Flush(flushToDisk: true);
        }
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (File.Exists(path)) File.Replace(temp, path, path + ".bak", ignoreMetadataErrors: true);
                else File.Move(temp, path);
                return;
            }
            catch (IOException) when (attempt < 6) { Thread.Sleep(25 * attempt); }
        }
    }

    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static void TryPreserveCorrupt(string path)
    {
        try { File.Copy(path, path + ".defekt", overwrite: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public static class Log
{
    private static readonly Lock Gate = new();
    private static string _name = "vortexui";

    public static string CurrentFile => Path.Combine(VortexPaths.Logs, _name + ".log");

    public static void Init(string name) => _name = name;
    public static void Info(string message) => Write("INFO", message, null);
    public static void Warn(string message) => Write("WARN", message, null);
    public static void Error(string message, Exception? ex = null) => Write("FEHLER", message, ex);

    private static void Write(string level, string message, Exception? ex)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(VortexPaths.Logs);
                var file = CurrentFile;
                if (File.Exists(file) && new FileInfo(file).Length > 1_000_000)
                    File.Move(file, file + ".alt", overwrite: true);
                File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{(ex is null ? "" : Environment.NewLine + ex)}{Environment.NewLine}");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Protokollieren darf nie selbst zum Absturz führen. */ }
    }
}

/// <summary>Zentrale Stelle für Einstellungen und Layouts. Änderungen werden gebündelt gespeichert.</summary>
public sealed class SettingsService : IDisposable
{
    private readonly Timer _saveTimer;
    private readonly Lock _gate = new();
    private bool _dirty;

    public VortexSettings Current { get; private set; }
    public LayoutCollection Layouts { get; private set; }

    /// <summary>Wird im Thread des Aufrufers ausgelöst (bei VortexUI: UI-Thread).</summary>
    public event Action<SettingsSection>? Changed;

    public SettingsService()
    {
        Current = JsonStore.Load<VortexSettings>(VortexPaths.Settings);
        Current.Normalize();
        Layouts = JsonStore.Load<LayoutCollection>(VortexPaths.Layouts);
        Layouts.Normalize();
        _saveTimer = new Timer(_ => Flush());
    }

    public void Update(SettingsSection section, Action<VortexSettings> change)
    {
        lock (_gate) { change(Current); Current.Normalize(); }
        Notify(section);
    }

    public void UpdateLayouts(Action<LayoutCollection> change, bool notify = true)
    {
        lock (_gate) { change(Layouts); Layouts.Normalize(); }
        if (notify) Notify(SettingsSection.Layouts); else SaveSoon();
    }

    public void Notify(SettingsSection section)
    {
        SaveSoon();
        Changed?.Invoke(section);
    }

    public void ResetSettings()
    {
        lock (_gate) { Current = new VortexSettings { General = { FirstRunDone = true } }; Current.Normalize(); }
        Notify(SettingsSection.All & ~SettingsSection.Layouts);
    }

    public void ResetLayouts()
    {
        lock (_gate) { Layouts = new LayoutCollection(); Layouts.Normalize(); }
        Notify(SettingsSection.Layouts);
    }

    public void SaveSoon()
    {
        _dirty = true;
        _saveTimer.Change(500, Timeout.Infinite);
    }

    public void Flush()
    {
        lock (_gate)
        {
            if (!_dirty) return;
            try
            {
                JsonStore.Save(VortexPaths.Settings, Current);
                JsonStore.Save(VortexPaths.Layouts, Layouts);
                _dirty = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Error("Einstellungen konnten nicht gespeichert werden", ex);
            }
        }
    }

    public void Dispose()
    {
        _saveTimer.Dispose();
        Flush();
    }
}

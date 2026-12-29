namespace VortexUI.App;

/// <summary>Anheften in Leiste und Startmenü. Listen ändern sich nur in Update, weil im Hintergrund gespeichert wird.</summary>
public static class Pins
{
    private static readonly string[] BarDefaults = Os.IsMac
        ? ["Finder", "Safari", "Mail", "Nachrichten", "Messages", "Google Chrome", "Firefox", "Musik", "Music", "Spotify", "Discord", "Steam"]
        : ["Explorer", "Datei-Explorer", "File Explorer", "Google Chrome", "Firefox", "Microsoft Edge", "Spotify", "Discord", "Steam"];
    private static readonly string[] MenuDefaults = Os.IsMac ?
    [
        "Finder", "Safari", "Google Chrome", "Firefox", "Mail", "Nachrichten", "Messages", "FaceTime", "Kalender", "Calendar", "Notizen", "Notes", "Erinnerungen", "Reminders", "Fotos", "Photos", "Musik", "Music", "Spotify", "Discord", "Steam",
        "Visual Studio Code", "Vorschau", "Preview", "Rechner", "Calculator", "App Store", "Systemeinstellungen", "System Preferences", "System Settings", "Terminal",
    ] :
    [
        "Explorer", "Datei-Explorer", "File Explorer", "Google Chrome", "Firefox", "Opera GX Browser", "Microsoft Edge", "Discord", "Spotify", "Steam", "WhatsApp", "Telegram Desktop", "Visual Studio Code",
        "Notepad++", "Epic Games Launcher", "OBS Studio", "Einstellungen", "Settings", "Rechner", "Calculator", "Paint", "Editor", "Notepad", "Fotos", "Photos", "Microsoft Store", "Terminal", "Snipping Tool",
    ];

    /// <summary>Füllt beim ersten Start mit Programmen, die wirklich installiert sind.</summary>
    public static void EnsureDefaults(SettingsService settings)
    {
        if (AppCatalog.Apps.Count == 0) return;
        // Einstellungen von einem Windows-PC nennen Programme, die es auf dem Mac nicht gibt. Dann beginnt die Auswahl neu.
        static bool Foreign(List<PinnedApp> pins) => Os.IsMac && pins.Exists(p => !p.Id.StartsWith('/'));
        if (!settings.Current.Taskbar.PinsInitialized || Foreign(settings.Current.Taskbar.Pinned))
        {
            settings.Update(SettingsSection.None, s => (s.Taskbar.PinsInitialized, s.Taskbar.Pinned) = (true, Pick(BarDefaults, 6)));
        }
        if (!settings.Current.StartMenu.PinsInitialized || Foreign(settings.Current.StartMenu.Pinned))
        {
            settings.Update(SettingsSection.None, s => (s.StartMenu.PinsInitialized, s.StartMenu.Pinned) = (true, Pick(MenuDefaults, 15)));
        }
    }

    private static List<PinnedApp> Pick(string[] names, int max) => names
        .Select(n => AppCatalog.Apps.FirstOrDefault(a => a.Name.Equals(n, StringComparison.OrdinalIgnoreCase)))
        .Where(a => a is not null).DistinctBy(a => a!.Id).Take(max).Select(a => new PinnedApp { Id = a!.Id, Name = a.Name }).ToList();

    public static bool Contains(List<PinnedApp> list, string id) => list.Any(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    public static void Toggle(SettingsService settings, SettingsSection section, List<PinnedApp> list, string id, string name)
    {
        settings.Update(section, _ => { if (list.RemoveAll(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) == 0) list.Add(new PinnedApp { Id = id, Name = name }); });
    }

    public static void Shift(SettingsService settings, SettingsSection section, List<PinnedApp> list, PinnedApp pin, int by)
    {
        var index = list.IndexOf(pin);
        if (index < 0 || index + by < 0 || index + by >= list.Count) return;
        settings.Update(section, _ => { list.RemoveAt(index); list.Insert(index + by, pin); });
    }
}

using System.Globalization;

namespace VortexUI.App;

public enum WidgetCategory { Gaming, Music, Tools, Web, Creative, System }

public sealed record WidgetInfo(string Type, string Name, string Description, string Glyph, double Width, double Height, double MinWidth, double MinHeight, Func<Widget> Create, WidgetCategory Category = WidgetCategory.System, string Keywords = "", IReadOnlyDictionary<string, string>? Preset = null);

/// <summary>
/// Verzeichnis aller Widgets. Ein neues Widget braucht nur eine von <see cref="Widget"/> abgeleitete Klasse
/// und eine Zeile hier. Bibliothek, Menüs, Layouts und Einstellungen übernehmen es automatisch.
/// </summary>
public static class WidgetRegistry
{
    public static readonly IReadOnlyList<WidgetInfo> All =
    [
        new("clock.large", "Große Uhr", "Uhrzeit und Datum in groß", "\uE823", 560, 210, 220, 90, () => new LargeClockWidget(), WidgetCategory.Tools, "zeit datum clock"),
        new("clock.small", "Kleine Uhr", "Kompakte Uhr mit Datum", "\uE121", 260, 100, 150, 64, () => new SmallClockWidget(), WidgetCategory.Tools, "zeit datum clock"),
        new("calendar", "Kalender", "Monatsansicht mit Kalenderwochen", "\uE787", 340, 360, 280, 300, () => new CalendarWidget(), WidgetCategory.Tools, "datum monat woche"),
        new("weather", "Wetter", "Aktuelles Wetter und Vorhersage", "\uE753", 384, 190, 240, 120, () => new WeatherWidget(), WidgetCategory.Tools, "temperatur regen vorhersage"),
        new("music", "Musiksteuerung", "Spotify, Browser und andere Player", "\uE8D6", 420, 160, 300, 110, () => new MusicWidget(), WidgetCategory.Music, "spotify player wiedergabe song titel"),
        new("system", "Auslastung", "CPU, RAM und GPU mit Verlauf", "\uE9D9", 384, 300, 220, 170, () => new SystemWidget(), WidgetCategory.System, "cpu ram gpu leistung"),
        new("quickaccess", "Schnellzugriff", "Ordner, Programme und Dateien", "\uE734", 340, 300, 160, 120, () => new QuickAccessWidget(), WidgetCategory.Tools, "ordner verknüpfung programme starten"),
        new("desktopfiles", "Desktop-Dateien", Os.Pick("Inhalt deines Windows-Desktops", "Dateien auf deinem Schreibtisch"), "\uE8FC", 420, 320, 200, 160, () => new DesktopFilesWidget(), WidgetCategory.Tools, "dateien ordner"),
        new("notes", "Notizen", "Freier Text, wird automatisch gespeichert", "\uE70B", 340, 280, 180, 120, () => new NotesWidget(), WidgetCategory.Tools, "text merken zettel"),
        new("todo", "To-Do", "Aufgaben zum Abhaken", "\uE73A", 384, 290, 220, 160, () => new TodoWidget(), WidgetCategory.Tools, "aufgaben liste"),
        new("discord", "Discord-Anruf", "Wer im Gespräch ist, stummschalten, Lautstärke, auflegen", "\uE717", 384, 340, 250, 124, () => new DiscordWidget(), WidgetCategory.Tools, "discord anruf telefon call sprachkanal voice mikrofon stumm mute auflegen"),
        new("battery", "Batterie", "Ladestand und Restlaufzeit", "\uE83F", 260, 120, 190, 96, () => new BatteryWidget()),
        new("volume", "Lautstärke", "Regler für die Hauptlautstärke", "\uE767", 340, 120, 220, 96, () => new VolumeWidget()),
        new("network", "Netzwerkstatus", "Verbindung und Datenrate", "\uE968", 384, 170, 240, 130, () => new NetworkWidget()),
        new("music.lyrics", "Live-Lyrics", "Liedtext läuft synchron zur Musik mit", "\uE8D2", 520, 420, 260, 64, () => new LyricsWidget(), WidgetCategory.Music, "songtext text karaoke spotify"),
        new("music.cover", "Albumcover", "Großes Cover mit Bedienung beim Überfahren", "\uE93C", 320, 320, 120, 120, () => new CoverWidget(), WidgetCategory.Music, "bild player spotify"),
#if !MAC
        new("music.visualizer", "Visualizer", "Klangspektrum als Balken, Welle oder Kreis", "\uE9E9", 460, 180, 140, 80, () => new VisualizerWidget(), WidgetCategory.Music, "spektrum equalizer musik"),
#endif
        new("timer.countdown", "Countdown", "Timer mit Ring, Alarm und Vorlagen", "\uE916", 280, 330, 170, 170, () => new CountdownWidget(), WidgetCategory.Tools, "timer wecker kurzzeit alarm"),
        new("timer.stopwatch", "Stoppuhr", "Zeit messen, mit Runden", "\uE823", 300, 260, 200, 110, () => new StopwatchWidget(), WidgetCategory.Tools, "timer zeit runden"),
        new("timer.pomodoro", "Pomodoro", "Fokuszeiten und Pausen im Wechsel", "\uE81E", 280, 300, 170, 170, () => new PomodoroWidget(), WidgetCategory.Tools, "timer konzentration lernen arbeiten"),
        new("timer.list", "Mehrere Timer", "Beliebig viele benannte Timer nebeneinander", "\uE8FD", 384, 320, 280, 180, () => new TimerListWidget(), WidgetCategory.Tools, "timer liste wecker küche"),
        new("steam.profile", "Steam-Profil", "Profilbild, Name, Spiele und Spielzeit", "\uE77B", 400, 190, 320, 150, () => new SteamProfileWidget(), WidgetCategory.Gaming, "steam konto freunde"),
        new("steam.library", "Spielebibliothek", "Alle Steam-Spiele mit Cover, Suche und Filter", "\uE8F1", 520, 420, 240, 200, () => new SteamLibraryWidget(), WidgetCategory.Gaming, "steam spiele cover"),
        new("steam.recent", "Zuletzt gespielt", "Letztes Spiel groß, weitere daneben", "\uE81C", 520, 340, 300, 130, () => new SteamRecentWidget(), WidgetCategory.Gaming, "steam spiele verlauf"),
        new("steam.playtime", "Spielzeit", "Stunden je Spiel, gesamt oder zwei Wochen", "\uE9D2", 380, 360, 260, 160, () => new SteamPlaytimeWidget(), WidgetCategory.Gaming, "steam stunden statistik"),
        new("steam.favorites", "Lieblingsspiele", "Deine Favoriten als Cover", "\uE735", 420, 330, 160, 180, () => new SteamFavoritesWidget(), WidgetCategory.Gaming, "steam favoriten"),
        new("steam.launch", "Spielstart", "Ein Spiel als große Startkachel", "\uE768", 460, 270, 240, 90, () => new SteamLaunchWidget(), WidgetCategory.Gaming, "steam spielen starten"),
        new("steam.running", "Aktuelles Spiel", "Was gerade läuft und seit wann", "\uE7FC", 460, 180, 280, 90, () => new SteamRunningWidget(), WidgetCategory.Gaming, "steam läuft"),
        new("steam.achievements", "Erfolge", "Fortschritt je Spiel", "\uE734", 380, 340, 260, 160, () => new SteamAchievementsWidget(), WidgetCategory.Gaming, "steam achievements trophäen"),
#if !MAC
        new("web.page", "Browser-Widget", "Eine beliebige Webseite direkt auf dem Desktop", "\uE774", 560, 420, 260, 160, () => new WebWidget(), WidgetCategory.Web, "internet seite url website"),
        .. WebPresets.All.Select(p => new WidgetInfo("web.page", p.Name, p.Hint, p.Glyph, 640, 460, 260, 160, () => new WebWidget(), WidgetCategory.Web, "internet website", new Dictionary<string, string> { ["url"] = p.Url, ["name"] = p.Name })),
#endif
        new("web.links", "Web-Schnellzugriffe", "Webseiten als Kacheln, öffnen im Browser", "\uE71B", 340, 260, 130, 130, () => new WebLinksWidget(), WidgetCategory.Web, "links lesezeichen favoriten"),
        new("web.links", "Lieblingswebseiten", "Lesezeichen als Liste mit Symbol", "\uE735", 320, 340, 130, 130, () => new WebLinksWidget(), WidgetCategory.Web, "links lesezeichen favoriten", new Dictionary<string, string> { ["look"] = "list" }),
        new("clock.world", "Weltuhr", "Uhrzeit an bis zu sechs Orten", "\uE909", 320, 230, 220, 110, () => new WorldClockWidget(), WidgetCategory.Tools, "zeit zeitzone orte clock"),
        new("days", "Tage bis …", "Zählt bis zu Urlaub, Geburtstag oder Feiertag", "\uE787", 260, 220, 130, 110, () => new DaysWidget(), WidgetCategory.Tools, "countdown datum termin geburtstag urlaub"),
        new("clipboard", "Zwischenablage", "Zuletzt kopierte Texte, Klick kopiert sie wieder", "\uE8C8", 340, 320, 200, 140, () => new ClipboardWidget(), WidgetCategory.Tools, "kopieren einfügen verlauf clipboard"),
        new("tools.calculator", "Rechner", "Mit Tastenfeld, Klammern und Prozent", "\uE8EF", 280, 380, 200, 96, () => new CalculatorWidget(), WidgetCategory.Tools, "taschenrechner rechnen mathe calculator"),
        new("creative.image", "Bild", "Eigenes Foto oder Ordner als Diashow", "\uE8B9", 320, 240, 90, 90, () => new ImageWidget(), WidgetCategory.Creative, "foto diashow galerie bilder"),
        new("creative.text", "Text", "Schriftzug, Zitat oder Überschrift", "\uE8D2", 460, 130, 80, 40, () => new TextWidget(), WidgetCategory.Creative, "schrift zitat spruch titel"),
        .. DecorationWidget.Motifs.Select(m => new WidgetInfo("creative.decoration", m.Name, "Zierelement für deinen Desktop", m.Id == "moon" ? "\uE708" : "\uE790", m.Id is "line" ? 420 : m.Id == "waves" ? 420 : 220, m.Id == "line" ? 40 : m.Id == "moon" ? 250 : 220, 60, 24, () => new DecorationWidget(), WidgetCategory.Creative, "dekoration deko japan ornament", new Dictionary<string, string> { ["motif"] = m.Id })),
        new("system.rings", "Auslastung in Ringen", "CPU, RAM und GPU auf einen Blick", "\uEA3A", 420, 160, 90, 90, () => new SystemRingsWidget(), WidgetCategory.System, "cpu ram gpu leistung kreis"),
        new("system.drives", "Laufwerke", "Freier Speicherplatz, Klick öffnet", "\uEDA2", 384, 230, 240, 110, () => new DrivesWidget(), WidgetCategory.System, "festplatte ssd speicher platz"),
        new("system.processes", "Aktivste Programme", "Was gerade CPU oder RAM braucht", "\uE9D9", 384, 250, 280, 150, () => new ProcessesWidget(), WidgetCategory.System, "prozesse task manager last"),
        new("sysinfo", "Systeminformationen", $"{Os.Name}, Hardware, Laufzeit, Speicherplatz", "\uE946", 384, 300, 280, 200, () => new SystemInfoWidget()),
    ];

    /// <summary>Platzhalter für alle im Builder gebauten Widgets. Welches gemeint ist, steht in der Option "id".</summary>
    public static readonly WidgetInfo Custom = new("custom", "Eigenes Widget", "Im Widget-Builder erstellt", "\uE70F", 360, 220, 40, 30, () => new CustomWidgetWidget(), WidgetCategory.Creative, "eigenes selbst gebaut builder");

    public static WidgetInfo? Find(string type) => type == Custom.Type ? Custom : All.FirstOrDefault(w => w.Type == type);

    public static WidgetInfo ForCustom(CustomWidget widget) =>
        Custom with { Name = widget.Name, Width = widget.Width, Height = widget.Height, Preset = new Dictionary<string, string> { ["id"] = widget.Id } };

    /// <summary>Eintrag zu einem Widget auf dem Desktop, bei eigenen Widgets mit deren Namen und Größe.</summary>
    public static WidgetInfo? For(VortexHost host, WidgetInstance instance) =>
        instance.Type == Custom.Type && host.CustomWidgets.Find(instance.Options.GetValueOrDefault("id", "")) is { } widget ? ForCustom(widget)
        : All.FirstOrDefault(w => w.Type == instance.Type && w.Preset is not null && w.Preset.All(p => instance.Options.GetValueOrDefault(p.Key) == p.Value)) ?? Find(instance.Type);

    /// <summary>Alles, was sich hinzufügen lässt, einschließlich der eigenen Widgets.</summary>
    public static IEnumerable<WidgetInfo> Library(VortexHost host) => [.. All, .. host.CustomWidgets.All.Select(ForCustom)];

    public static string CategoryName(WidgetCategory category) => category switch
    {
        WidgetCategory.Gaming => "Gaming", WidgetCategory.Music => "Musik", WidgetCategory.Tools => "Werkzeuge", WidgetCategory.Web => "Web", WidgetCategory.Creative => "Kreativ", _ => "System",
    };

    public static string CategoryGlyph(WidgetCategory category) => category switch
    {
        WidgetCategory.Gaming => "\uE7FC", WidgetCategory.Music => "\uE8D6", WidgetCategory.Tools => "\uE90F", WidgetCategory.Web => "\uE774", WidgetCategory.Creative => "\uE790", _ => "\uE950",
    };
}

public abstract class Widget : Grid
{
    protected static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    protected VortexHost App { get; private set; } = null!;
    protected WidgetInstance Instance { get; private set; } = null!;
    protected WidgetHost Host { get; private set; } = null!;

    protected virtual bool PanelByDefault => true;
    /// <summary>Eigener Name statt des Eintrags aus der Bibliothek.</summary>
    public virtual string? Title => null;
    /// <summary>Festes Verhältnis von Breite zu Höhe beim Skalieren, sonst null.</summary>
    public virtual double? Aspect => null;
    public virtual bool HasPanelOption => true;
    public virtual bool HasPanel => Option("panel", PanelByDefault ? "1" : "0") == "1";
    /// <summary>Material, das dieses Widget ohne eigene Wahl des Benutzers verwendet. Null = Design.</summary>
    public virtual GlassSettings? PreferredGlass => null;
    public virtual bool HasGlassOptions => true;
    /// <summary>Der Desktop ist verdeckt und das Widget darf ruhen.</summary>
    protected bool Covered { get; private set; }

    public void Attach(VortexHost app, WidgetInstance instance, WidgetHost host)
    {
        (App, Instance, Host) = (app, instance, host);
        Build();
    }

    protected abstract void Build();
    public virtual void Start() { }
    public virtual void Stop() { }
    public virtual void BuildConfig(Form form) { }
    public virtual void OnThemeChanged() { }
    /// <summary>Zusätzliche Einträge im Kontextmenü.</summary>
    public virtual IEnumerable<MenuItem> MenuItems() => [];
    /// <summary>Wird aufgerufen, wenn der Desktop verdeckt oder wieder sichtbar wird.</summary>
    protected virtual void OnCovered(bool covered) { }

    public void SetCovered(bool covered)
    {
        if (Covered == covered) return;
        Covered = covered;
        OnCovered(covered);
    }

    protected string Option(string key, string fallback = "") => Instance.Options.GetValueOrDefault(key, fallback);
    protected bool Flag(string key, bool fallback) => Option(key, fallback ? "1" : "0") == "1";

    public void SetOption(string key, string value)
    {
        if (Option(key) == value && Instance.Options.ContainsKey(key)) return;
        App.Settings.UpdateLayouts(_ => Instance.Options[key] = value, notify: false);
    }

    protected void FlagRow(Form form, string label, string? hint, string key, bool fallback, Action changed) =>
        form.Toggle(label, hint, () => Flag(key, fallback), v => { SetOption(key, v ? "1" : "0"); changed(); });

    /// <summary>Kopfzeile im Stil der Vorlage: Symbol im Akzentfeld, Titel, optional Knöpfe rechts.</summary>
    protected static DockPanel Header(string glyph, string title, params UIElement[] actions)
    {
        var icon = Ui.Glyph(glyph, 15, "TextDimBrush");
        var panel = new DockPanel { LastChildFill = true, Height = 30 };
        var right = Ui.Row(2, actions).Dock(Dock.Right);
        panel.Children.Add(right);
        panel.Children.Add(icon.Dock(Dock.Left));
        var text = Ui.Text(title, 15, weight: FontWeights.SemiBold, display: true);
        text.Margin = new Thickness(10, 0, 8, 0);
        panel.Children.Add(text);
        return panel;
    }

    protected void Rows(double padding, params (GridLength Height, UIElement Child)[] rows)
    {
        Margin = new Thickness(padding);
        foreach (var (height, child) in rows)
        {
            RowDefinitions.Add(new RowDefinition { Height = height });
            SetRow(child, RowDefinitions.Count - 1);
            Children.Add(child);
        }
    }

    protected static string Size(double bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var i = 0;
        while (bytes >= 1000 && i < units.Length - 1) { bytes /= 1024; i++; }
        return bytes.ToString(i == 0 || bytes >= 100 ? "0" : "0.0", German) + " " + units[i];
    }
}

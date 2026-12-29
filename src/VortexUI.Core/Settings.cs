namespace VortexUI.Core;

public enum DockEdge { Bottom, Top, Left, Right, Free }
public enum BarStyle { Glass, Neon, Solid, Minimal }
public enum BarAlignment { Start, Center }
public enum MenuPosition { Left, Right, Top, Bottom, Center, Free, Symbol }
public enum WallpaperMode { Theme, Single, Slideshow, Video }
public enum WallpaperFit { Fill, Fit, Stretch, Center }
public enum MenuAnimation { SlideFade, Zoom, Fade }
public enum CrashAction { None, SafeMode, Full }
public enum MenuMonitor { Mouse, Primary }

[Flags]
public enum SettingsSection
{
    None = 0,
    General = 1,
    Desktop = 2,
    Taskbar = 4,
    StartMenu = 8,
    Theme = 16,
    Animations = 32,
    Hotkeys = 64,
    Monitors = 128,
    Integration = 256,
    Recovery = 512,
    Layouts = 1024,
    Appearance = 2048,
    /// <summary>Bewegungen von Leiste und Fenstern. Eigener Abschnitt, damit Regler die Leiste nicht neu aufbauen.</summary>
    Motion = 4096, WindowMotion = 8192,
    All = 16383,
}

public sealed class VortexSettings
{
    public int SchemaVersion { get; set; }
    public GeneralSettings General { get; set; } = new();
    public DesktopSettings Desktop { get; set; } = new();
    public TaskbarSettings Taskbar { get; set; } = new();
    public StartMenuSettings StartMenu { get; set; } = new();
    public ThemeSettings Theme { get; set; } = new();
    public AnimationSettings Animations { get; set; } = new();
    public HotkeySettings Hotkeys { get; set; } = new();
    public MonitorSettings Monitors { get; set; } = new();
    public IntegrationSettings Integration { get; set; } = new();
    public RecoverySettings Recovery { get; set; } = new();
    public LyricsSettings Lyrics { get; set; } = new();
    public SteamSettings Steam { get; set; } = new();
    public DiscordSettings Discord { get; set; } = new();
    public TimerSettings Timers { get; set; } = new();
    public UpdateSettings Updates { get; set; } = new();
    public AppearanceSettings Appearance { get; set; } = new();
    public CornerSettings Corners { get; set; } = new();

    /// <summary>Bringt von Hand veränderte oder beschädigte Werte in gültige Bereiche.</summary>
    public void Normalize()
    {
        General ??= new(); Desktop ??= new(); Taskbar ??= new(); StartMenu ??= new(); Theme ??= new();
        Animations ??= new(); Hotkeys ??= new(); Monitors ??= new(); Integration ??= new(); Recovery ??= new();

        Taskbar.Size = Clamp(Taskbar.Size, 36, 96, 56);
        Taskbar.Margin = Clamp(Taskbar.Margin, 0, 40, 10);
        Taskbar.Opacity = Clamp(Taskbar.Opacity, 0, 1, 0.7);
        Taskbar.IconScale = Clamp(Taskbar.IconScale, 0.35, 0.8, 0.52);
        Taskbar.Pinned ??= [];
        if (TaskbarSettings.DockOnly) Taskbar.Kind = BarKind.Dock;
        if (Taskbar.Kind == BarKind.Dock && Taskbar.Edge == DockEdge.Free) Taskbar.Edge = DockEdge.Bottom; // Ein Dock steht immer an einer Kante.
        Taskbar.Dock ??= new();
        Taskbar.Dock.Magnify = Clamp(Taskbar.Dock.Magnify, 1, 2.4, 1.7);
        Taskbar.Brand ??= new();
        Taskbar.Brand.Normalize();
        Taskbar.Motion ??= new();
        Taskbar.Motion.Normalize();
        StartMenu.Width = Clamp(StartMenu.Width, 560, 1200, 760);
        StartMenu.Height = Clamp(StartMenu.Height, 480, 1100, 700);
        StartMenu.Opacity = Clamp(StartMenu.Opacity, 0.2, 1, 0.82);
        StartMenu.Pinned ??= [];
        Theme.GlassOpacity = Clamp(Theme.GlassOpacity, 0, 1, 0.55);
        Theme.Glow = Clamp(Theme.Glow, 0, 1, 0);
        Theme.CornerRadius = Clamp(Theme.CornerRadius, 0, 32, 18);
        Desktop.IntervalMinutes = Clamp(Desktop.IntervalMinutes, 1, 1440, 15);
        Desktop.Dim = Clamp(Desktop.Dim, 0, 0.8, 0);
        Desktop.PetalCount = (int)Clamp(Desktop.PetalCount, 5, 80, 22);
        Desktop.Slideshow ??= [];
        Desktop.Adjust ??= new();
        Desktop.Adjust.Normalize();
        Desktop.Video ??= new();
        Desktop.Video.Volume = Clamp(Desktop.Video.Volume, 0, 1, 0.4);
        Desktop.Video.LoadLimit = Clamp(Desktop.Video.LoadLimit, 40, 100, 85);
        Desktop.PerMonitor ??= [];
        foreach (var key in Desktop.PerMonitor.Where(p => string.IsNullOrWhiteSpace(p.Value)).Select(p => p.Key).ToList()) Desktop.PerMonitor.Remove(key);
        Theme.Glass ??= GlassMaterials.Create(GlassMaterial.Purple);
        Theme.Glass.Normalize();
        Theme.Adaptive ??= new();
        Theme.Schedule ??= new();
        Theme.Schedule.DayFrom = Clamp(Theme.Schedule.DayFrom, 0, 23.5, 7);
        Theme.Schedule.NightFrom = Clamp(Theme.Schedule.NightFrom, 0, 23.5, 19);
        Corners ??= new();
        Lyrics ??= new(); Steam ??= new(); Discord ??= new(); Discord.ClientId = (Discord.ClientId ?? "").Trim(); Timers ??= new(); Updates ??= new(); Appearance ??= new();
        Appearance.Normalize();
        Lyrics.Folder ??= "";
        Steam.Favorites ??= [];
        Steam.Account ??= "";
        Timers.Presets ??= [];
        Timers.Presets.RemoveAll(p => p is null || p.Seconds <= 0);
        Timers.Volume = Clamp(Timers.Volume, 0, 1, 0.6);
        Timers.Tone ??= "glocke";
        if (SchemaVersion < 2)
        {
            // Die alte Vorgabe für die Tönung war auf das einfache Glas abgestimmt. Selbst gewählte Werte bleiben.
            if (Math.Abs(Theme.GlassOpacity - 0.55) < 0.001) Theme.GlassOpacity = Theme.Glass.Tint;
            SchemaVersion = 2;
        }
        if (SchemaVersion < 3)
        {
            // Wer die Vergrößerung bisher abgeschaltet hatte, bekommt sie durch die neuen Hover-Animationen nicht zurück.
            if (!Animations.HoverEffects) Taskbar.Motion.Scale = 1;
            SchemaVersion = 3;
        }
        if (SchemaVersion < 4)
        {
            Updates.AdoptDefaults();
            SchemaVersion = 4;
        }
        if (SchemaVersion < 5)
        {
            // „Links“ war die Vorgabe. Seit es das Dock gibt, öffnet sich das Menü dort, wo das Startsymbol sitzt.
            if (StartMenu.Position == MenuPosition.Left) StartMenu.Position = MenuPosition.Symbol;
            SchemaVersion = 5;
        }
        Animations.Speed = Clamp(Animations.Speed, 0.5, 2, 1);
        Animations.Windows ??= new();
        Animations.Windows.Normalize();
        Recovery.HangTimeoutSeconds = (int)Clamp(Recovery.HangTimeoutSeconds, 15, 300, 30);
        Monitors.Disabled ??= [];
        var theme = new ThemeSettings();
        Theme.Preset ??= theme.Preset; Theme.Accent ??= theme.Accent; Theme.Accent2 ??= theme.Accent2; Theme.Panel ??= theme.Panel; Theme.Font ??= theme.Font;
        Hotkeys.EditMode ??= ""; Hotkeys.NextLayout ??= ""; Hotkeys.NextWallpaper ??= ""; Hotkeys.OpenSettings ??= "";
        Taskbar.Pinned.RemoveAll(p => string.IsNullOrEmpty(p?.Id));
        StartMenu.Pinned.RemoveAll(p => string.IsNullOrEmpty(p?.Id));

        // Ohne gültige Notfalltaste darf VortexUI nie laufen.
        if (!Hotkey.TryParse(Hotkeys.Emergency, out var emergency) || !emergency.IsSafeGlobal)
            Hotkeys.Emergency = HotkeySettings.DefaultEmergency;
    }

    private static double Clamp(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}

public sealed class GeneralSettings
{
    public bool FirstRunDone { get; set; }
    /// <summary>Wenn aus, startet VortexUI nur mit dem Kontrollzentrum und lässt Windows unverändert.</summary>
    public bool ActivateOnStart { get; set; }
    public bool ShowLogo { get; set; } = true;
}

public sealed class DesktopSettings
{
    public WallpaperMode Mode { get; set; } = WallpaperMode.Theme;
    public string? WallpaperPath { get; set; }
    public List<string> Slideshow { get; set; } = [];
    public string? SlideshowFolder { get; set; }
    public double IntervalMinutes { get; set; } = 15;
    public bool Shuffle { get; set; } = true;
    public WallpaperFit Fit { get; set; } = WallpaperFit.Fill;
    public double Dim { get; set; }
    public bool Petals { get; set; } = true;
    public int PetalCount { get; set; } = 22;
    public bool Snap { get; set; } = true;
    /// <summary>Videodatei oder Internetadresse für <see cref="WallpaperMode.Video"/>.</summary>
    public string? VideoSource { get; set; }
    public VideoSettings Video { get; set; } = new();
    public ImageAdjust Adjust { get; set; } = new();
    /// <summary>Abweichender Hintergrund je Monitorkennung: Bilddatei, Videodatei oder Adresse.</summary>
    public Dictionary<string, string> PerMonitor { get; set; } = [];
}

public enum VideoQuality { Best, Balanced, Saver }
public enum StreamLayout { FreeArea, Full }

public sealed class VideoSettings
{
    public bool Loop { get; set; } = true;
    public bool Muted { get; set; } = true;
    public double Volume { get; set; } = 0.4;
    public bool PauseFullscreen { get; set; } = true;
    public bool PauseOnLoad { get; set; } = true;
    /// <summary>Auslastung in Prozent (CPU oder GPU), ab der das Video ruht.</summary>
    public double LoadLimit { get; set; } = 85;
    public bool PauseOnBattery { get; set; } = true;
    public VideoQuality Quality { get; set; } = VideoQuality.Best;
    /// <summary>Glasflächen zeigen das laufende Video statt eines Standbilds.</summary>
    public bool LiveGlass { get; set; } = true;
    /// <summary>YouTube erlaubt nicht, den Player zu verdecken. Er bekommt daher freie Fläche oder den ganzen Schirm ohne Widgets.</summary>
    public StreamLayout Stream { get; set; } = StreamLayout.FreeArea;
}

/// <summary>Bildbearbeitung des Hintergrunds. Alle Werte 0 bedeuten: unverändert.</summary>
public sealed class ImageAdjust
{
    public double Brightness { get; set; }
    public double Contrast { get; set; }
    public double Saturation { get; set; }
    public double Warmth { get; set; }
    public string Tint { get; set; } = "#7A3BFF";
    public double TintStrength { get; set; }
    public double Blur { get; set; }
    public double Vignette { get; set; }
    public double Zoom { get; set; } = 1;
    public double FocusX { get; set; } = 0.5;
    public double FocusY { get; set; } = 0.5;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool ChangesColor => Brightness != 0 || Contrast != 0 || Saturation != 0 || Warmth != 0 || TintStrength > 0 || Vignette > 0;

    public void Normalize()
    {
        static double C(double v, double min, double max, double fallback) => double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;
        Brightness = C(Brightness, -1, 1, 0); Contrast = C(Contrast, -1, 1, 0); Saturation = C(Saturation, -1, 1, 0); Warmth = C(Warmth, -1, 1, 0);
        TintStrength = C(TintStrength, 0, 1, 0); Blur = C(Blur, 0, 1, 0); Vignette = C(Vignette, 0, 1, 0);
        Zoom = C(Zoom, 1, 3, 1); FocusX = C(FocusX, 0, 1, 0.5); FocusY = C(FocusY, 0, 1, 0.5);
        Tint ??= "#7A3BFF";
    }

    public ImageAdjust Clone() => (ImageAdjust)MemberwiseClone();
}

public sealed class LyricsSettings
{
    /// <summary>Fragt lrclib.net nach Texten. Übertragen werden Titel, Interpret, Album und Länge, daher nur nach Zustimmung.</summary>
    public bool Online { get; set; }
    public string Folder { get; set; } = "";
}

public sealed class SteamSettings
{
    public List<uint> Favorites { get; set; } = [];
    /// <summary>SteamID des angezeigten Kontos. Leer = zuletzt angemeldetes.</summary>
    public string Account { get; set; } = "";
}

public sealed class DiscordSettings
{
    /// <summary>Eigene Anwendungs-ID aus dem Discord Developer Portal. Leer = die eingebaute. Sie ist öffentlich und kein Geheimnis.</summary>
    public string ClientId { get; set; } = "";
}

public sealed class TimerPreset
{
    public string Name { get; set; } = "";
    public int Seconds { get; set; }
    public string Color { get; set; } = "#A63BFF";
}

public sealed class TimerSettings
{
    public string Tone { get; set; } = "glocke";
    public double Volume { get; set; } = 0.6;
    public List<TimerPreset> Presets { get; set; } =
    [
        new() { Name = "Tee", Seconds = 180, Color = "#2FD6A3" }, new() { Name = "Pause", Seconds = 300, Color = "#4D8DFF" }, new() { Name = "Pasta", Seconds = 600, Color = "#FF8A3D" },
        new() { Name = "Fokus", Seconds = 1500, Color = "#A63BFF" }, new() { Name = "Workout", Seconds = 2700, Color = "#FF5C9E" },
    ];
}

public sealed class PinnedApp
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? CustomIcon { get; set; }
}

public sealed class TaskbarSettings
{
    /// <summary>Auf dem Mac gibt es nur das Dock.</summary>
    public static bool DockOnly { get; set; }
    public BarKind Kind { get; set; }
    public DockSettings Dock { get; set; } = new();
    /// <summary>Zusätzliche Leiste am oberen Rand mit Menüs und Status. Nur Windows, auf dem Mac ist das die Menüleiste von macOS.</summary>
    public bool TopBar { get; set; }
    public DockEdge Edge { get; set; } = DockEdge.Bottom;
    public BarStyle Style { get; set; } = BarStyle.Glass;
    public BarAlignment Alignment { get; set; } = BarAlignment.Start;
    public bool FitToContent { get; set; }
    public double Size { get; set; } = 56;
    public double Margin { get; set; } = 10;
    public double Opacity { get; set; } = 0.7;
    public double IconScale { get; set; } = 0.52;
    public bool AutoHide { get; set; }
    public bool ReserveSpace { get; set; } = true;
    public bool ShowLabels { get; set; }
    public bool ShowTray { get; set; } = true;
    public bool ShowNetwork { get; set; } = true;
    public bool ShowVolume { get; set; } = true;
    public bool ShowBattery { get; set; } = true;
    public bool ShowNotifications { get; set; } = true;
    public bool ShowClock { get; set; } = true;
    public bool ShowSeconds { get; set; }
    public bool ShowPreviews { get; set; } = true;
    public bool FreeVertical { get; set; }
    public double FreeX { get; set; } = 200;
    public double FreeY { get; set; } = 200;
    public BrandSettings Brand { get; set; } = new();
    public TaskbarMotionSettings Motion { get; set; } = new();
    public bool PinsInitialized { get; set; }
    public List<PinnedApp> Pinned { get; set; } = [];
}

public sealed class StartMenuSettings
{
    public MenuPosition Position { get; set; } = MenuPosition.Symbol;
    public double FreeX { get; set; } = 200;
    public double FreeY { get; set; } = 120;
    public double Width { get; set; } = 760;
    public double Height { get; set; } = 700;
    public double Opacity { get; set; } = 0.82;
    public bool ShowRecents { get; set; } = true;
    public bool ShowQuickAccess { get; set; } = true;
    public bool PinsInitialized { get; set; }
    public List<PinnedApp> Pinned { get; set; } = [];
}

public sealed class ThemeSettings
{
    public string Preset { get; set; } = "mondnacht";
    public string Accent { get; set; } = "#A63BFF";
    public string Accent2 { get; set; } = "#FF4FD8";
    public string Panel { get; set; } = "#0A0718";
    public double GlassOpacity { get; set; } = 0.55; // Normalize ersetzt die alte Vorgabe durch die Tönung des Materials.
    public bool Blur { get; set; } = true;
    public double Glow { get; set; }
    public double CornerRadius { get; set; } = 18;
    public string Font { get; set; } = "Segoe UI Variable Display";
    public GlassSettings Glass { get; set; } = GlassMaterials.Create(GlassMaterial.Purple);
    public AdaptiveSettings Adaptive { get; set; } = new();
    public ThemeSchedule Schedule { get; set; } = new();
}

public sealed class AnimationSettings
{
    public bool Enabled { get; set; } = true;
    public double Speed { get; set; } = 1;
    public MenuAnimation Menu { get; set; } = MenuAnimation.SlideFade;
    public bool HoverEffects { get; set; } = true;
    /// <summary>Lässt in allen Bereichen die aufwendigen Effekte weg.</summary>
    public bool Performance { get; set; }
    public WindowMotionSettings Windows { get; set; } = new();
    public bool PauseWhenCovered { get; set; } = true;
    public bool PauseOnBattery { get; set; } = true;
}

public sealed class HotkeySettings
{
    public const string DefaultEmergency = "Ctrl+Alt+Shift+F12";

    public bool WinKeyOpensMenu { get; set; } = true;
    public bool WinDShowsDesktop { get; set; } = true;
    public bool WinDigitsLaunchPins { get; set; } = true;
    public string Emergency { get; set; } = DefaultEmergency;
    // Bewusst nicht Strg+Alt+Buchstabe: das ist auf deutschen Tastaturen AltGr (z. B. € und @).
    public string EditMode { get; set; } = "Ctrl+Alt+Shift+E";
    public string NextLayout { get; set; } = "Ctrl+Alt+Shift+L";
    public string NextWallpaper { get; set; } = "Ctrl+Alt+Shift+W";
    public string OpenSettings { get; set; } = "Ctrl+Alt+Shift+S";
    /// <summary>Nur unter macOS. Unter Windows öffnet die Windows-Taste das Startmenü.</summary>
    public string StartMenu { get; set; } = "Ctrl+Shift+Space";
}

public sealed class MonitorSettings
{
    public bool TaskbarOnAll { get; set; } = true;
    public MenuMonitor Menu { get; set; } = MenuMonitor.Mouse;
    /// <summary>Monitore (stabile Kennung), auf denen VortexUI keinen Desktop zeigt.</summary>
    public List<string> Disabled { get; set; } = [];
}

public sealed class IntegrationSettings
{
    public bool TrayIcons { get; set; } = true;
    public bool FileSearch { get; set; } = true;
    public bool WindowsRecents { get; set; } = true;
    /// <summary>Nur unter macOS: Der Dock des Systems blendet sich aus, solange VortexUI aktiv ist.</summary>
    public bool HideSystemDock { get; set; } = true;
}

public sealed class RecoverySettings
{
    public CrashAction AfterCrash { get; set; } = CrashAction.SafeMode;
    public bool DetectHang { get; set; } = true;
    public int HangTimeoutSeconds { get; set; } = 30;
    public bool SafeStartNext { get; set; }
}

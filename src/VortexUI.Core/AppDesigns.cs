using System.Text.Json.Serialization;

namespace VortexUI.Core;

public enum AppCorners { Windows, Square, Small, Round }
public enum AppMaterial { Windows, None, Mica, Acrylic, Tabbed }
public enum AppShade { Windows, Dark, Light }
public enum AppFeature { Glass, Opacity, Blur, Background, Border, Outline, Radius, Shadow, Material, Caption, Shade, Accent }
public enum SupportLevel { Yes, Partly, No }

/// <summary>Einstellungen der VortexUI App Appearance Engine. Verändert werden nur Programme, die hier ein Profil haben.</summary>
public sealed class AppearanceSettings
{
    public bool Enabled { get; set; } = true;
    public List<AppProfile> Profiles { get; set; } = [];

    public void Normalize()
    {
        Profiles ??= [];
        Profiles.RemoveAll(p => string.IsNullOrWhiteSpace(p?.Key));
        foreach (var profile in Profiles)
        {
            profile.Name = string.IsNullOrWhiteSpace(profile.Name) ? profile.Key : profile.Name;
            profile.Design ??= new();
            profile.Design.Normalize();
        }
        for (var i = Profiles.Count - 1; i > 0; i--)
            if (Profiles.FindIndex(p => p.Key.Equals(Profiles[i].Key, StringComparison.OrdinalIgnoreCase)) < i) Profiles.RemoveAt(i);
    }

    public AppProfile? Find(string key) => Profiles.Find(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
}

public sealed class AppProfile
{
    /// <summary>Kennung aus dem Windows-App-Verzeichnis oder Pfad der Programmdatei.</summary>
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public AppDesign Design { get; set; } = new();
    /// <summary>Bauart beim letzten Mal, als ein Fenster offen war. So bleibt die Anzeige auch bei geschlossener App ehrlich.</summary>
    public AppTraits? Seen { get; set; }
}

public sealed class AppDesign
{
    /// <summary>Steht in Farbfeldern für die Akzentfarbe dieses Designs.</summary>
    public const string AccentColor = BrandSettings.Accent;
    public const double MinOpacity = 0.55;

    public string Preset { get; set; } = "";
    /// <summary>Leer: Akzentfarbe von VortexUI.</summary>
    public string Accent { get; set; } = "";
    public double Opacity { get; set; } = 1;
    public bool Glass { get; set; }
    public double Gloss { get; set; } = 0.5;
    public bool Blur { get; set; }
    public string Background { get; set; } = "#140B26";
    public double BackgroundStrength { get; set; }
    /// <summary>Haarlinie, die Windows um das Fenster zeichnet. Leer: unverändert.</summary>
    public string Border { get; set; } = "";
    public string Outline { get; set; } = AccentColor;
    public double OutlineWidth { get; set; }
    public double Radius { get; set; } = 10;
    public AppCorners Corners { get; set; }
    public double Shadow { get; set; }
    public double Glow { get; set; }
    public AppMaterial Material { get; set; }
    public string Caption { get; set; } = "";
    public string CaptionText { get; set; } = "";
    public AppShade Shade { get; set; }

    /// <summary>Braucht es eigene Flächen hinter dem Fenster?</summary>
    [JsonIgnore] public bool HasTint => Opacity < 0.995 && BackgroundStrength > 0.005;
    [JsonIgnore] public bool HasBlur => Opacity < 0.995 && Blur;
    [JsonIgnore] public bool HasFrame => OutlineWidth > 0 || Shadow > 0 || Glow > 0;
    [JsonIgnore] public bool HasGloss => Glass && Gloss > 0;

    public void Normalize()
    {
        static double C(double v, double min, double max, double fallback) => double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;
        Opacity = C(Opacity, MinOpacity, 1, 1);
        Gloss = C(Gloss, 0, 1, 0.5); BackgroundStrength = C(BackgroundStrength, 0, 1, 0); Shadow = C(Shadow, 0, 1, 0); Glow = C(Glow, 0, 1, 0);
        OutlineWidth = C(OutlineWidth, 0, 12, 0); Radius = C(Radius, 0, 48, 10);
        Preset ??= "";
        Accent = IsHex(Accent) ? Accent : "";
        Background = IsHex(Background) ? Background : "#140B26";
        Border = Color(Border); Caption = Color(Caption); CaptionText = Color(CaptionText);
        Outline = Color(Outline) is { Length: > 0 } o ? o : AccentColor;
    }

    public static bool IsHex(string? text) => text is { Length: 7 } && text[0] == '#' && text.Skip(1).All(char.IsAsciiHexDigit);
    private static string Color(string? text) => text == AccentColor || IsHex(text) ? text! : "";

    public AppDesign Clone() => (AppDesign)MemberwiseClone();

    /// <summary>
    /// Größter sinnvoller Außenradius der Umrandung. Sie liegt hinter dem Fenster: Bei zu starker Rundung
    /// würden die Ecken des Fensters selbst darunter hervorschauen.
    /// </summary>
    public static double MaxRadius(double outline, double windowRadius) => windowRadius + outline * Math.Sqrt(2) / (Math.Sqrt(2) - 1);

    /// <summary>Was Windows selbst am Fenster ändern soll. Werte ohne Angabe bleiben unberührt.</summary>
    public NativeLook ToNative(string accent)
    {
        var own = Accent.Length > 0 ? Accent : accent;
        int? Ref(string color) => color.Length == 0 ? null : ColorRef(color == AccentColor ? own : color);
        return new NativeLook(Ref(Border), Ref(Caption), Ref(CaptionText),
            Corners switch { AppCorners.Square => 1, AppCorners.Round => 2, AppCorners.Small => 3, _ => null },
            Material switch { AppMaterial.None => 1, AppMaterial.Mica => 2, AppMaterial.Acrylic => 3, AppMaterial.Tabbed => 4, _ => null },
            Shade switch { AppShade.Dark => 1, AppShade.Light => 0, _ => null },
            Opacity < 0.995 ? (byte)Math.Round(Opacity * 255) : null);
    }

    /// <summary>Windows erwartet Farben als 0x00BBGGRR.</summary>
    public static int ColorRef(string hex)
    {
        var rgb = Convert.ToInt32(hex[1..], 16);
        return (rgb >> 16) & 0xFF | rgb & 0xFF00 | (rgb & 0xFF) << 16;
    }
}

public sealed record NativeLook(int? Border, int? Caption, int? CaptionText, int? Corners, int? Material, int? Dark, byte? Alpha)
{
    public static readonly NativeLook Unchanged = new(null, null, null, null, null, null, null);
}

public sealed record AppDesignPreset(string Id, string Name, string Description, AppDesign Design);

public static class AppDesignPresets
{
    public static readonly IReadOnlyList<AppDesignPreset> All =
    [
        new("dark", "Dark Liquid Glass", "Dunkles Glas, violette Umrandung, Glanz", new()
        {
            Opacity = 0.88, Glass = true, Gloss = 0.6, Blur = true, Background = "#120A24", BackgroundStrength = 0.6, Border = AppDesign.AccentColor, OutlineWidth = 2, Radius = 12,
            Corners = AppCorners.Round, Shadow = 0.5, Glow = 0.35, Material = AppMaterial.Acrylic, Caption = "#150C2A", CaptionText = "#F5F2FF", Shade = AppShade.Dark,
        }),
        new("frosted", "Frosted Glass", "Helles Milchglas mit weichen Ecken", new()
        {
            Opacity = 0.84, Glass = true, Gloss = 0.4, Blur = true, Background = "#CFC6E8", BackgroundStrength = 0.35, Accent = "#D9D0F2", Border = AppDesign.AccentColor, OutlineWidth = 1, Radius = 10,
            Corners = AppCorners.Round, Shadow = 0.4, Material = AppMaterial.Acrylic,
        }),
        new("sakura", "Sakura", "Rosa Lichtkante und warmer Schein", new()
        {
            Opacity = 0.93, Glass = true, Gloss = 0.45, Blur = true, Background = "#2A0E24", BackgroundStrength = 0.5, Accent = "#FF7AB8", Border = AppDesign.AccentColor, OutlineWidth = 2, Radius = 14,
            Corners = AppCorners.Round, Shadow = 0.35, Glow = 0.5, Caption = "#2A1024", CaptionText = "#FFE6F2", Shade = AppShade.Dark,
        }),
        new("violet", "Violetter Rahmen", "Kräftige Umrandung, Inhalt unverändert", new()
        {
            Accent = "#A63BFF", Border = AppDesign.AccentColor, OutlineWidth = 4, Radius = 14, Corners = AppCorners.Round, Shadow = 0.3, Glow = 0.6,
        }),
        new("crystal", "Kristall", "Sehr klar, starke Reflexe, dünner Rand", new()
        {
            Opacity = 0.78, Glass = true, Gloss = 1, Accent = "#E6EEFF", Border = AppDesign.AccentColor, OutlineWidth = 1, Radius = 9, Corners = AppCorners.Round, Shadow = 0.45,
        }),
        new("calm", "Dezent dunkel", "Leichte Durchsicht, feiner Rand", new()
        {
            Opacity = 0.95, Background = "#0E0A18", BackgroundStrength = 0.7, Blur = true, Border = AppDesign.AccentColor, OutlineWidth = 1, Radius = 9, Corners = AppCorners.Round, Shadow = 0.25, Caption = "#14101F", CaptionText = "#E8E4F5", Shade = AppShade.Dark,
        }),
    ];

    public static AppDesign Create(string id)
    {
        var design = (All.FirstOrDefault(p => p.Id == id) ?? All[0]).Design.Clone();
        design.Preset = id;
        return design;
    }

    public static string NameOf(AppDesign design) => All.FirstOrDefault(p => p.Id == design.Preset)?.Name ?? "Eigenes Design";
}

/// <summary>Was sich an einem Fenster ohne Eingriff in das Programm ablesen lässt.</summary>
/// <param name="Class">Fensterklasse, daraus folgt die Bauart.</param>
/// <param name="OwnTitleBar">Das Programm zeichnet seine Titelleiste selbst.</param>
/// <param name="NoAccess">Läuft mit höheren Rechten, Windows verweigert den Zugriff.</param>
/// <param name="Layered">Das Programm steuert seine Durchsicht schon selbst.</param>
/// <param name="Rejected">Funktionen, die Windows beim letzten Versuch abgelehnt hat.</param>
public sealed record AppTraits(string Class, bool OwnTitleBar, bool NoAccess, bool Layered, IReadOnlyList<AppFeature>? Rejected = null);

public sealed record FeatureSupport(AppFeature Feature, SupportLevel Level, string Note);

/// <summary>
/// Sagt je Programm, was wirklich geht. Grundlage sind Messungen an Windows 11 und die Bauart des Fensters.
/// Was ein Programm im Inneren zeichnet, lässt sich von außen nicht ändern, und das steht dann auch so da.
/// </summary>
public static class AppSupport
{
    public static string NameOf(AppFeature feature) => feature switch
    {
        AppFeature.Glass => "Liquid Glass", AppFeature.Opacity => "Durchsicht", AppFeature.Blur => "Hintergrundunschärfe", AppFeature.Background => "Hintergrundfarbe",
        AppFeature.Border => "Fensterrahmenfarbe", AppFeature.Outline => "Umrandung", AppFeature.Radius => "Ecken", AppFeature.Shadow => "Schatten und Leuchten",
        AppFeature.Material => "Fensterhintergrund", AppFeature.Caption => "Titelleistenfarbe", AppFeature.Shade => "Dunkle Titelleiste", _ => "Akzentfarbe",
    };

    private static readonly string[] Shell =
        ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "ForegroundStaging", "Windows.UI.Core.CoreWindow", "TaskListThumbnailWnd", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland"];

    private static readonly string[] GameFolders = [@"\steamapps\", @"\epic games\", @"\riot games\", @"\xboxgames\", @"\gog galaxy\games\", @"\battle.net\", @"\ubisoft game launcher\games\", @"\roblox\versions\", @"\ea games\", @"\.minecraft\"];

    /// <summary>Programme, die grundsätzlich unberührt bleiben, mit Begründung. Null: darf gestaltet werden.</summary>
    public static string? Blocked(string? exePath, string? windowClass = null, bool isGame = false)
    {
        var name = Path.GetFileNameWithoutExtension(exePath ?? "");
        if (name.StartsWith("Vortex", StringComparison.OrdinalIgnoreCase) && name.ToLowerInvariant() is "vortexui" or "vortexguard") return "VortexUI selbst gestaltest du unter Design und Liquid Glass.";
        if (windowClass is not null && Shell.Contains(windowClass, StringComparer.OrdinalIgnoreCase)) return "Teil der Windows-Oberfläche, bleibt als Rückfallebene unverändert.";
        if (isGame || exePath is not null && GameFolders.Any(f => exePath.Contains(f, StringComparison.OrdinalIgnoreCase)))
            return "Spiel: bleibt unberührt, damit Leistung und Schutzprogramme nicht gestört werden.";
        return null;
    }

    public static IReadOnlyList<FeatureSupport> Assess(AppTraits t)
    {
        if (t.NoAccess)
            return [.. Enum.GetValues<AppFeature>().Select(f => new FeatureSupport(f, SupportLevel.No, "Läuft mit Administratorrechten. Windows lässt andere Programme nicht an dieses Fenster."))];

        var store = t.Class == "ApplicationFrameWindow";
        var explorer = t.Class == "CabinetWClass";
        var notepad = t.Class == "Notepad";
        var chromium = t.Class.StartsWith("Chrome_WidgetWin", StringComparison.Ordinal);
        var own = t.OwnTitleBar || store || chromium;
        var result = new List<FeatureSupport>();
        void Add(AppFeature feature, SupportLevel level, string note)
        {
            if (t.Rejected?.Contains(feature) == true) (level, note) = (SupportLevel.No, "Windows hat diese Änderung an diesem Fenster abgelehnt.");
            result.Add(new FeatureSupport(feature, level, note));
        }

        if (t.Layered)
        {
            const string why = "Das Programm steuert seine Durchsicht selbst. VortexUI überschreibt das nicht.";
            Add(AppFeature.Glass, SupportLevel.Partly, "Glanz und Lichtkante liegen über dem Fenster, durchsichtig wird es nicht.");
            Add(AppFeature.Opacity, SupportLevel.No, why);
            Add(AppFeature.Blur, SupportLevel.No, why);
            Add(AppFeature.Background, SupportLevel.No, why);
        }
        else
        {
            Add(AppFeature.Glass, SupportLevel.Yes, "Glanz und Lichtkante liegen als eigene Fläche über dem Fenster, Klicks gehen hindurch.");
            Add(AppFeature.Opacity, SupportLevel.Yes, "Gilt immer für das ganze Fenster, also auch für Text und Bilder.");
            Add(AppFeature.Blur, SupportLevel.Yes, "Sichtbar, sobald das Fenster durchsichtig ist. Windows gibt die Stärke vor.");
            Add(AppFeature.Background, SupportLevel.Partly, "Liegt hinter dem Fenster und scheint durch. Die Flächen im Programm selbst behalten ihre Farbe.");
        }
        Add(AppFeature.Border, SupportLevel.Yes, "Feine Linie, die Windows selbst zeichnet.");
        Add(AppFeature.Outline, SupportLevel.Yes, "Eigener VortexUI-Rahmen hinter dem Fenster. Bei maximierten Fenstern ausgeblendet.");
        Add(AppFeature.Radius, SupportLevel.Partly, "Das Fenster selbst kennt nur eckig, leicht rund und rund. Stufenlos geht es bei der Umrandung.");
        Add(AppFeature.Shadow, SupportLevel.Yes, "Eigener VortexUI-Schatten hinter dem Fenster.");
        if (notepad) Add(AppFeature.Material, SupportLevel.Partly, "Sichtbar in Menü- und Statusleiste, der Textbereich ist deckend.");
        else if (explorer) Add(AppFeature.Material, SupportLevel.Partly, "Sichtbar in der Tableiste, Dateiliste und Navigation sind deckend.");
        else if (own) Add(AppFeature.Material, SupportLevel.No, "Das Programm füllt sein ganzes Fenster selbst. Nimm stattdessen Durchsicht und Unschärfe.");
        else Add(AppFeature.Material, SupportLevel.Partly, "Wirkt nur in der Titelleiste, und nur ohne eigene Titelleistenfarbe.");
        if (notepad) Add(AppFeature.Caption, SupportLevel.Yes, "Färbt die Tableiste.");
        else if (explorer) Add(AppFeature.Caption, SupportLevel.Partly, "Färbt den oberen Teil der Tableiste. Die Schriftfarbe bestimmt der Explorer.");
        else if (own) Add(AppFeature.Caption, SupportLevel.No, "Das Programm zeichnet seine Titelleiste selbst.");
        else Add(AppFeature.Caption, SupportLevel.Yes, "Farbe und Schrift der Windows-Titelleiste.");
        if (own) Add(AppFeature.Shade, SupportLevel.No, "Das Programm entscheidet selbst über hell oder dunkel, meist nach der Windows-Einstellung.");
        else Add(AppFeature.Shade, SupportLevel.Partly, "Nur Titelleiste und Fensterknöpfe. Der Inhalt folgt dem Programm.");
        Add(AppFeature.Accent, SupportLevel.Partly, "Färbt Rahmen, Umrandung und Leuchten. Akzente im Programm selbst richten sich nach der Windows-Akzentfarbe.");
        return result;
    }

    /// <summary>Bei diesen Fensterklassen steht die Bauart fest, auch wenn das Fenster gerade minimiert ist.</summary>
    public static bool IsTypical(string windowClass) => windowClass is "ApplicationFrameWindow" or "CabinetWClass" or "Notepad" || windowClass.StartsWith("Chrome_WidgetWin", StringComparison.Ordinal);

    /// <summary>Bauart der Windows-Apps, an denen gemessen wurde. So stimmt die Anzeige schon vor dem ersten Öffnen.</summary>
    public static AppTraits? Expected(string key)
    {
        bool Is(string id) => key.StartsWith(id, StringComparison.OrdinalIgnoreCase);
        if (Is("Microsoft.WindowsNotepad_")) return new AppTraits("Notepad", true, false, false);
        if (Is("Microsoft.Windows.Explorer")) return new AppTraits("CabinetWClass", true, false, false);
        if (Is("Microsoft.WindowsCalculator_") || Is("windows.immersivecontrolpanel_")) return new AppTraits("ApplicationFrameWindow", true, false, false);
        return null;
    }

    /// <summary>Kurzfassung für die Programmliste.</summary>
    public static (SupportLevel Level, string Text) Summary(AppTraits? traits)
    {
        if (traits is null) return (SupportLevel.Partly, "Wird am offenen Fenster geprüft");
        if (traits.NoAccess) return (SupportLevel.No, "Kein Zugriff");
        var all = Assess(traits);
        var no = all.Count(f => f.Level == SupportLevel.No);
        return no == 0 ? (SupportLevel.Yes, "Alle Effekte") : (SupportLevel.Partly, $"{all.Count - no} von {all.Count} Effekten");
    }
}

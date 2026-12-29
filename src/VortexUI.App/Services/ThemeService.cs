namespace VortexUI.App;

public sealed record ThemePreset(string Id, string Name, string Description, string Accent, string Accent2, string Panel, string Wallpaper);

public sealed class ThemeService(SettingsService settings, ResourceDictionary resources)
{
    public static readonly IReadOnlyList<ThemePreset> Presets =
    [
        new("mondnacht", "Mondnacht", "Vollmond, Pagode und Sakura am See", "#A63BFF", "#FF4FD8", "#0A0718", "mondnacht.jpg"),
        new("sakura", "Sakura-Dämmerung", "Rosa Abendlicht unter Kirschblüten", "#FF5C9E", "#FFB36B", "#160813", "sakura.jpg"),
        new("torii", "Torii im Nebel", "Stilles Blau über dem Wasser", "#4D8DFF", "#6FF0E0", "#060E1C", "torii.jpg"),
        new("aurora", "Winternacht", "Polarlicht über verschneiten Bergen", "#2FD6A3", "#8C7BFF", "#06131A", "aurora.jpg"),
    ];

    private Palette? _palette;

    /// <summary>Aus dem Hintergrund gewonnene Farben. Gibt zurück, ob sich dadurch etwas ändert.</summary>
    public bool UsePalette(Palette? palette)
    {
        if (_palette == palette) return false;
        _palette = palette;
        return true;
    }

    public static string PresetWallpaper(string id) =>
        Path.Combine(AppFiles.Assets, "Wallpapers", (Presets.FirstOrDefault(p => p.Id == id) ?? Presets[0]).Wallpaper);

    public static Color Parse(string hex, Color fallback)
    {
        if (string.IsNullOrEmpty(hex)) return fallback;
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch (Exception ex) when (ex is FormatException or NullReferenceException or NotSupportedException) { return fallback; }
    }

    public Color Accent { get; private set; }
    public Color Accent2 { get; private set; }
    public Color Panel { get; private set; }

    public void Select(string presetId)
    {
        var preset = Presets.First(p => p.Id == presetId);
        settings.Update(SettingsSection.Theme, s =>
        {
            s.Theme.Preset = preset.Id;
            s.Theme.Accent = preset.Accent;
            s.Theme.Accent2 = preset.Accent2;
            s.Theme.Panel = preset.Panel;
            s.Desktop.Mode = WallpaperMode.Theme;
        });
    }

    /// <summary>Führt einen fälligen Wechsel zwischen Tag und Abend aus.</summary>
    public void FollowClock()
    {
        if (settings.Current.Theme.Schedule.Due(DateTime.Now) is not { } due) return;
        settings.Update(SettingsSection.None, s => s.Theme.Schedule.Applied = due.Key);
        if (Presets.Any(p => p.Id == due.Preset) && (settings.Current.Theme.Preset != due.Preset || settings.Current.Desktop.Mode != WallpaperMode.Theme)) Select(due.Preset);
    }

    public void Apply()
    {
        var t = settings.Current.Theme;
        Accent = Parse(_palette?.Accent ?? t.Accent, Color.FromRgb(0xA6, 0x3B, 0xFF));
        Accent2 = Parse(_palette?.Accent2 ?? t.Accent2, Color.FromRgb(0xFF, 0x4F, 0xD8));
        Panel = Parse(_palette?.Panel ?? t.Panel, Color.FromRgb(0x0A, 0x07, 0x18));
        var bright = Mix(Accent, Colors.White, 0.35);

        Set("AccentColor", Accent);
        Set("Accent2Color", Accent2);
        Set("PanelColor", Panel);
        Set("AccentBrush", Solid(Accent));
        Set("AccentBrightBrush", Solid(bright));
        Set("Accent2Brush", Solid(Accent2));
        Set("AccentSoftBrush", Solid(WithAlpha(Accent, 0x38)));
        // Volltonfläche unter weißer Schrift. Der Schlüssel heißt weiter so, weil Startsymbole und Widgets ihn benutzen.
        var fill = Accent;
        while (AdaptiveEngine.Contrast(1, fill.ToRgb().Luminance) < 4) fill = Mix(fill, Colors.Black, 0.06);
        Set("AccentGradient", Solid(fill));
        Set("StrokeBrush", Solid(WithAlpha(Colors.White, 0x24)));
        Set("PanelBrush", Solid(Panel));
        Set("PopupBrush", Solid(WithAlpha(Mix(Panel, Colors.White, 0.06), 0xF6)));
        Set("CardBrush", Solid(WithAlpha(Colors.White, 0x0D)));
        Set("CardStrokeBrush", Solid(WithAlpha(Colors.White, 0x17)));
        Set("HoverBrush", Solid(WithAlpha(Colors.White, 0x16)));
        Set("PressedBrush", Solid(WithAlpha(Colors.White, 0x26)));
        Set("TrackBrush", Solid(WithAlpha(Colors.White, 0x30)));
        Set("TextBrush", Solid(Color.FromRgb(0xF4, 0xF4, 0xF4)));
        Set("TextDimBrush", Solid(WithAlpha(Colors.White, 0xC4)));
        Set("TextFaintBrush", Solid(WithAlpha(Colors.White, 0x90)));
        Set("DangerBrush", Solid(Color.FromRgb(0xFF, 0x5B, 0x6E)));
        // Die Mac-Fassung bringt Schrift und Symbole mit. Segoe gibt es dort nicht, und mitliefern darf VortexUI sie nicht.
        const string inter = "avares://Avalonia.Fonts.Inter/Assets#Inter";
        Set("UiFont", new FontFamily(Os.Pick($"{t.Font}, Segoe UI Variable Display, Segoe UI", t.Font == new ThemeSettings().Font ? inter : $"{t.Font}, {inter}")));
        Set("UiTextFont", new FontFamily(Os.Pick("Segoe UI Variable Text, Segoe UI", inter)));
        Set("IconFont", new FontFamily(Os.Pick("Segoe Fluent Icons, Segoe MDL2 Assets", "avares://VortexUI/Assets/Mac/Symbole.ttf#VortexUI Symbole")));
        Set("PanelRadius", new CornerRadius(t.CornerRadius));
        Set("ItemRadius", new CornerRadius(Math.Min(12, t.CornerRadius * 0.6)));
        Set("SmallRadius", new CornerRadius(Math.Min(8, t.CornerRadius * 0.4)));
    }

    private void Set(string key, object value) => resources[key] = value;

    /// <summary>Überschreibt Text- und Flächenfarben für ein einzelnes Widget. Auf hellem Glas wird Text dunkel.</summary>
    public void ApplyLook(ResourceDictionary target, bool darkText)
    {
        target.Clear();
        if (!darkText) return;
        var ink = AdaptiveEngine.DarkText.ToColor();
        var deep = Mix(Accent, ink, 0.45);
        void Put(string key, Color c) => target[key] = Solid(c);
        Put("TextBrush", ink);
        Put("TextDimBrush", WithAlpha(ink, 0xD0));
        Put("TextFaintBrush", WithAlpha(ink, 0xB4));
        Put("AccentBrightBrush", deep);
        Put("AccentSoftBrush", WithAlpha(deep, 0x38));
        Put("CardBrush", WithAlpha(ink, 0x12));
        Put("CardStrokeBrush", WithAlpha(ink, 0x24));
        Put("HoverBrush", WithAlpha(ink, 0x1E));
        Put("PressedBrush", WithAlpha(ink, 0x32));
        Put("TrackBrush", WithAlpha(ink, 0x30));
        target["LightSurface"] = true;
    }

    public static Color ToColor(Rgb c) => Color.FromRgb((byte)Math.Round(Math.Clamp(c.R, 0, 1) * 255), (byte)Math.Round(Math.Clamp(c.G, 0, 1) * 255), (byte)Math.Round(Math.Clamp(c.B, 0, 1) * 255));

    public static SolidColorBrush Solid(Color c)
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }

    public static Color WithAlpha(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

    public static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
}

public static class ColorExtensions
{
    public static Color ToColor(this Rgb c) => ThemeService.ToColor(c);
    public static Rgb ToRgb(this Color c) => new(c.R / 255.0, c.G / 255.0, c.B / 255.0);
    /// <summary>Pinsel, der die Farbanpassung des umgebenden Widgets berücksichtigt.</summary>
    public static Brush Brush(this FrameworkElement element, string key) => element.TryFindResource(key) as Brush ?? Brushes.Magenta;
    public static bool OnLight(this FrameworkElement element) => element.TryFindResource("LightSurface") is true;
}

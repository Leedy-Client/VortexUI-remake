namespace VortexUI.Core;

public enum GlassMaterial { Clear, Frosted, Dark, Purple, Sakura, Crystal }
public enum GlassQuality { Auto, Full, Reduced }

/// <summary>Alle Regler der Liquid-Glass-Engine. Werte laufen von 0 bis 1, sofern nicht anders angegeben.</summary>
public sealed class GlassSettings
{
    public GlassMaterial Material { get; set; } = GlassMaterial.Purple;
    public GlassQuality Quality { get; set; } = GlassQuality.Auto;
    /// <summary>Farbe der Tönung als Hex-Wert. Leer = Grundton des Themes.</summary>
    public string Color { get; set; } = "";
    public double Tint { get; set; } = 0.4;
    public double Blur { get; set; } = 0.5;
    /// <summary>Feine Körnung wie bei satiniertem Glas.</summary>
    public double Frost { get; set; }
    public double Refraction { get; set; } = 0.6;
    public double Dispersion { get; set; } = 0.3;
    public double Reflection { get; set; } = 0.4;
    public double Edge { get; set; } = 0.6;
    public double Gloss { get; set; } = 0.4;
    /// <summary>Materialdicke: Breite der gewölbten Randzone.</summary>
    public double Depth { get; set; } = 0.5;
    public double Shadow { get; set; } = 0.4;
    public double Saturation { get; set; } = 0.5;
    /// <summary>Lichtreflex folgt der Maus, beim Überfahren wandert ein Glanz über die Fläche.</summary>
    public bool Animated { get; set; } = true;

    public GlassSettings Clone() => (GlassSettings)MemberwiseClone();

    public void Normalize()
    {
        static double C(double v, double fallback) => double.IsFinite(v) ? Math.Clamp(v, 0, 1) : fallback;
        Color ??= "";
        Tint = C(Tint, 0.4); Blur = C(Blur, 0.5); Frost = C(Frost, 0); Refraction = C(Refraction, 0.6); Dispersion = C(Dispersion, 0.3);
        Reflection = C(Reflection, 0.4); Edge = C(Edge, 0.6); Gloss = C(Gloss, 0.4); Depth = C(Depth, 0.5); Shadow = C(Shadow, 0.4); Saturation = C(Saturation, 0.5);
    }
}

public static class GlassMaterials
{
    public static readonly IReadOnlyList<(GlassMaterial Id, string Name, string Description)> All =
    [
        (GlassMaterial.Clear, "Clear Glass", "Fast unsichtbar, starke Lichtbrechung"),
        (GlassMaterial.Frosted, "Frosted Glass", "Satiniert, weich gestreutes Licht"),
        (GlassMaterial.Dark, "Dark Glass", "Rauchglas, ruhig und gut lesbar"),
        (GlassMaterial.Purple, "Purple Glass", "Violett durchgefärbt, Standard"),
        (GlassMaterial.Sakura, "Sakura Glass", "Rosé mit warmer Lichtkante"),
        (GlassMaterial.Crystal, "Crystal Glass", "Dick geschliffen, funkelnde Farbsäume"),
    ];

    public static string Name(GlassMaterial id) => All.First(m => m.Id == id).Name;

    public static GlassSettings Create(GlassMaterial id) => id switch
    {
        GlassMaterial.Clear => new() { Material = id, Color = "#FFFFFF", Tint = 0.05, Blur = 0.10, Frost = 0, Refraction = 0.85, Dispersion = 0.30, Reflection = 0.45, Edge = 0.80, Gloss = 0.35, Depth = 0.55, Shadow = 0.35, Saturation = 0.55 },
        GlassMaterial.Frosted => new() { Material = id, Color = "#DCD6F4", Tint = 0.20, Blur = 0.85, Frost = 0.70, Refraction = 0.35, Dispersion = 0.05, Reflection = 0.25, Edge = 0.55, Gloss = 0.25, Depth = 0.45, Shadow = 0.40, Saturation = 0.45 },
        GlassMaterial.Dark => new() { Material = id, Color = "#07060D", Tint = 0.62, Blur = 0.60, Frost = 0.12, Refraction = 0.45, Dispersion = 0.10, Reflection = 0.35, Edge = 0.45, Gloss = 0.22, Depth = 0.45, Shadow = 0.55, Saturation = 0.40 },
        GlassMaterial.Sakura => new() { Material = id, Color = "#4A1230", Tint = 0.42, Blur = 0.52, Frost = 0.10, Refraction = 0.60, Dispersion = 0.30, Reflection = 0.45, Edge = 0.72, Gloss = 0.42, Depth = 0.55, Shadow = 0.40, Saturation = 0.70 },
        GlassMaterial.Crystal => new() { Material = id, Color = "#B9C8FF", Tint = 0.10, Blur = 0.16, Frost = 0, Refraction = 1.00, Dispersion = 1.00, Reflection = 0.80, Edge = 1.00, Gloss = 0.70, Depth = 0.90, Shadow = 0.50, Saturation = 0.65 },
        _ => new() { Material = GlassMaterial.Purple, Color = "#1A0B3A", Tint = 0.48, Blur = 0.50, Frost = 0.06, Refraction = 0.62, Dispersion = 0.30, Reflection = 0.42, Edge = 0.65, Gloss = 0.40, Depth = 0.55, Shadow = 0.45, Saturation = 0.62 },
    };
}

public sealed class AdaptiveSettings
{
    /// <summary>Text wird auf hellem Untergrund dunkel.</summary>
    public bool Text { get; set; } = true;
    /// <summary>Tönung wird so weit verstärkt, dass Text lesbar bleibt.</summary>
    public bool Opacity { get; set; } = true;
    /// <summary>Glas nimmt die Farbe des Hintergrunds auf, über dem es liegt.</summary>
    public bool Tint { get; set; } = true;
    /// <summary>Material richtet sich nach Helligkeit und Unruhe des Hintergrunds.</summary>
    public bool Material { get; set; }
    /// <summary>Akzentfarben und Grundton werden aus dem Hintergrund abgeleitet.</summary>
    public bool Accent { get; set; }
}

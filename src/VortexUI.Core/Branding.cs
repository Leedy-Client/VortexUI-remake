namespace VortexUI.Core;

/// <summary>Aussehen des Startsymbols in der Leiste. Welche Symbole es gibt, steht in Assets\Icons\symbole.json, eigene liegen im Datenordner.</summary>
public sealed class BrandSettings
{
    public const string OwnPrefix = "eigen:", Accent = "akzent";

    /// <summary>Kennung aus dem Symbolkatalog oder "eigen:Dateiname".</summary>
    public string Icon { get; set; } = "vortex";
    /// <summary>Größe des Symbols im Verhältnis zur Leistenhöhe.</summary>
    public double Scale { get; set; } = 0.5;
    /// <summary>Leer = Farben des Symbols, "akzent" = Akzentfarbe, sonst Hex-Wert.</summary>
    public string Color { get; set; } = "";
    public bool Plate { get; set; }
    /// <summary>Leere Farben folgen dem Design.</summary>
    public string PlateColor { get; set; } = "";
    public string HoverColor { get; set; } = "";
    public string ActiveColor { get; set; } = "";
    /// <summary>Deckkraft selbst gewählter Flächenfarben.</summary>
    public double PlateOpacity { get; set; } = 0.6;
    public double Radius { get; set; } = 11;
    /// <summary>Abstand vor dem Symbol (zum Leistenrand) und danach (zu den Programmen).</summary>
    public double Before { get; set; } = 2;
    public double After { get; set; } = 6;
    public bool Glow { get; set; } = true;
    public bool InStartMenu { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string? OwnFile => Icon.StartsWith(OwnPrefix, StringComparison.Ordinal) ? Path.GetFileName(Icon[OwnPrefix.Length..]) : null;

    public void Normalize()
    {
        var d = new BrandSettings();
        static double C(double v, double min, double max, double fallback) => double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;
        if (string.IsNullOrWhiteSpace(Icon)) Icon = d.Icon;
        Scale = C(Scale, 0.25, 0.85, d.Scale); PlateOpacity = C(PlateOpacity, 0.05, 1, d.PlateOpacity); Radius = C(Radius, 0, 40, d.Radius);
        Before = C(Before, 0, 40, d.Before); After = C(After, 0, 40, d.After);
        Color = Hex(Color, Accent); PlateColor = Hex(PlateColor); HoverColor = Hex(HoverColor); ActiveColor = Hex(ActiveColor);
    }

    private static string Hex(string? value, string? alsoValid = null) =>
        value is not null && (value == alsoValid || value.Length == 7 && value[0] == '#' && value[1..].All(char.IsAsciiHexDigit)) ? value : "";
}
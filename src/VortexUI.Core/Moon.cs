namespace VortexUI.Core;

/// <summary>Mondphase aus dem mittleren synodischen Monat. Genau auf etwa einen halben Tag, das reicht für die Anzeige.</summary>
public static class Moon
{
    public const double Month = 29.530588853;
    private static readonly DateTime NewMoon = new(2000, 1, 6, 18, 14, 0, DateTimeKind.Utc);

    /// <summary>0 = Neumond, 0,25 = erstes Viertel, 0,5 = Vollmond, 0,75 = letztes Viertel.</summary>
    public static double Phase(DateTime utc)
    {
        var turns = (utc - NewMoon).TotalDays / Month;
        return turns - Math.Floor(turns);
    }

    /// <summary>Beleuchteter Anteil von 0 bis 1.</summary>
    public static double Illumination(double phase) => (1 - Math.Cos(phase * 2 * Math.PI)) / 2;

    public static string Name(double phase) => ((int)Math.Floor(phase * 8 + 0.5) % 8) switch
    {
        0 => "Neumond", 1 => "Zunehmende Sichel", 2 => "Erstes Viertel", 3 => "Zunehmender Mond", 4 => "Vollmond", 5 => "Abnehmender Mond", 6 => "Letztes Viertel", _ => "Abnehmende Sichel",
    };
}

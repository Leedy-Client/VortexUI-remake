namespace VortexUI.App;

/// <summary>Startpunkte und Bausteine für den Widget-Builder.</summary>
public static class WidgetTemplates
{
    public static readonly IReadOnlyList<(string Id, string Name, string Hint, string Glyph, Func<CustomElement> Create)> Elements =
    [
        ("text", "Text", "Überschrift oder Notiz", "\uE8D2", () => new() { Kind = ElementKind.Text, Text = "Dein Text", Width = 180, Height = 34, FontSize = 20, Bold = true }),
        ("image", "Bild", "Foto oder Grafik", "\uE8B9", () => new() { Kind = ElementKind.Image, Width = 140, Height = 140, Radius = 14 }),
        ("button", "Schaltfläche", "Mit frei wählbarer Aktion", "\uE7C9", () => new() { Kind = ElementKind.Button, Text = "Klick mich", Width = 150, Height = 42, FontSize = 14, Radius = 12, Align = TextAlign.Center }),
        ("link", "Link", "Öffnet eine Webseite", "\uE71B", () => new() { Kind = ElementKind.Button, Text = "Webseite", Glyph = "\uE774", Width = 160, Height = 42, FontSize = 14, Radius = 12, Action = ElementAction.OpenUrl, Target = "https://" }),
        ("app", "Programm", "Startet App, Datei oder Ordner", "\uE8A5", () => new() { Kind = ElementKind.Button, Text = "Öffnen", Glyph = "\uE8B7", Width = 160, Height = 42, FontSize = 14, Radius = 12, Action = ElementAction.OpenPath }),
        ("icon", "Symbol", "Aus der Symbolschrift", "\uE734", () => new() { Kind = ElementKind.Icon, Glyph = "\uE735", Width = 48, Height = 48 }),
        ("value", "Live-Wert", "Uhrzeit, Musik, CPU …", "\uE9D9", () => new() { Kind = ElementKind.Value, Value = "time", Width = 180, Height = 60, FontSize = 44, Bold = true }),
        ("rect", "Fläche", "Rechteck mit runden Ecken", "\uE739", () => new() { Kind = ElementKind.Shape, Shape = ShapeKind.Rectangle, Width = 140, Height = 80, Radius = 14, Opacity = 0.5 }),
        ("ellipse", "Kreis", "Oder Ellipse", "\uEA3A", () => new() { Kind = ElementKind.Shape, Shape = ShapeKind.Ellipse, Width = 90, Height = 90 }),
        ("line", "Linie", "Zum Gliedern", "\uE738", () => new() { Kind = ElementKind.Shape, Shape = ShapeKind.Line, Width = 180, Height = 3 }),
    ];

    private static CustomElement T(string text, double x, double y, double w, double h, double size, bool bold = false, string color = "", TextAlign align = TextAlign.Left) =>
        new() { Kind = ElementKind.Text, Text = text, X = x, Y = y, Width = w, Height = h, FontSize = size, Bold = bold, Color = color, Align = align };

    private static CustomElement V(string value, double x, double y, double w, double h, double size, bool bold = false, string text = "", double opacity = 1, TextAlign align = TextAlign.Left) =>
        new() { Kind = ElementKind.Value, Value = value, Text = text, X = x, Y = y, Width = w, Height = h, FontSize = size, Bold = bold, Opacity = opacity, Align = align };

    private static CustomElement B(string text, string glyph, double x, double y, double w, double h, ElementAction action, string target = "", string fill = "", double radius = 12, double size = 14) =>
        new() { Kind = ElementKind.Button, Text = text, Glyph = glyph, X = x, Y = y, Width = w, Height = h, Action = action, Target = target, Fill = fill, Radius = radius, FontSize = size };

    public static readonly IReadOnlyList<(string Name, string Hint, Func<CustomWidget> Create)> All =
    [
        ("Leer", "Freie Fläche", () => new CustomWidget()),
        ("Lieblingslinks", "Vier Webseiten mit Überschrift", () => new CustomWidget
        {
            Name = "Lieblingslinks", Width = 360, Height = 210,
            Elements =
            [
                T("Meine Seiten", 22, 16, 240, 32, 20, true), new() { Kind = ElementKind.Shape, Shape = ShapeKind.Line, X = 22, Y = 54, Width = 54, Height = 3 },
                B("YouTube", "\uE714", 22, 74, 152, 50, ElementAction.OpenUrl, "https://www.youtube.com", "#3A1F63"), B("Twitch", "\uE93E", 186, 74, 152, 50, ElementAction.OpenUrl, "https://www.twitch.tv", "#3A1F63"),
                B("Wikipedia", "\uE774", 22, 136, 152, 50, ElementAction.OpenUrl, "https://de.wikipedia.org", "#3A1F63"), B("E-Mail", "\uE715", 186, 136, 152, 50, ElementAction.OpenUrl, "https://mail.google.com", "#3A1F63"),
            ],
        }),
        ("Begrüßung", "Uhrzeit, Datum, Gruß", () => new CustomWidget
        {
            Name = "Begrüßung", Width = 420, Height = 200, Background = BackgroundKind.Gradient, Color1 = "#1B0B3A", Color2 = "#7A2BD0", Angle = 35, Radius = 24,
            Elements =
            [
                new() { Kind = ElementKind.Shape, Shape = ShapeKind.Ellipse, X = 296, Y = -46, Width = 170, Height = 170, Fill = "#FF5C9E", Opacity = 0.35 },
                V("greeting", 28, 24, 300, 28, 18, opacity: 0.85), V("time", 26, 50, 300, 84, 68, true), V("weekday", 28, 142, 110, 26, 16, opacity: 0.85), V("date", 130, 142, 220, 26, 16, opacity: 0.6),
            ],
        }),
        ("Musikleiste", "Titel und Bedienung", () => new CustomWidget
        {
            Name = "Musikleiste", Width = 420, Height = 120, Material = "Dark",
            Elements =
            [
                V("song", 24, 20, 230, 32, 20, true), V("artist", 24, 52, 230, 24, 14, opacity: 0.65), new() { Kind = ElementKind.Shape, Shape = ShapeKind.Line, X = 24, Y = 90, Width = 90, Height = 3 },
                B("", "\uE892", 262, 40, 40, 40, ElementAction.PreviousTrack, fill: "#2E1B52", radius: 20), B("", "\uE768", 310, 34, 52, 52, ElementAction.PlayPause, radius: 26, size: 18), B("", "\uE893", 370, 40, 40, 40, ElementAction.NextTrack, fill: "#2E1B52", radius: 20),
            ],
        }),
        ("Fotokarte", "Eigenes Bild mit Text", () => new CustomWidget
        {
            Name = "Fotokarte", Width = 300, Height = 380, Background = BackgroundKind.Color, Color1 = "#1A1029", Radius = 22,
            Elements = [new() { Kind = ElementKind.Image, X = 14, Y = 14, Width = 272, Height = 272, Radius = 14 }, T("Ein guter Tag", 20, 298, 260, 34, 22, true), T("Hier steht deine Notiz", 20, 334, 260, 24, 13.5) ],
        }),
        ("Arbeitsstart", "Timer, Ordner, Musik", () => new CustomWidget
        {
            Name = "Arbeitsstart", Width = 340, Height = 230, Material = "Purple",
            Elements =
            [
                V("time", 22, 14, 150, 56, 42, true), V("cpu", 190, 22, 128, 22, 13, text: "CPU", opacity: 0.7, align: TextAlign.Right), V("ram", 190, 44, 128, 22, 13, text: "RAM", opacity: 0.7, align: TextAlign.Right),
                B("25 Minuten Fokus", "\uE916", 22, 84, 296, 48, ElementAction.StartTimer, "25"), B("Dokumente", "\uE8B7", 22, 144, 142, 48, ElementAction.OpenPath, "%USERPROFILE%\\Documents", "#3A1F63"), B("Musik", "\uE768", 176, 144, 142, 48, ElementAction.PlayPause, fill: "#3A1F63"),
            ],
        }),
    ];
}

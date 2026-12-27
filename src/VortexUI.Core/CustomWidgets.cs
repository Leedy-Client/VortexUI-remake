using System.Text.Json;

namespace VortexUI.Core;

public enum ElementKind { Text, Image, Button, Icon, Shape, Value }
public enum BackgroundKind { Glass, Color, Gradient, Image, None }
public enum ShapeKind { Rectangle, Ellipse, Line }
public enum TextAlign { Left, Center, Right }
public enum ElementAction { None, OpenUrl, OpenPath, PlayPause, NextTrack, PreviousTrack, NextLayout, NextWallpaper, StartMenu, Settings, SteamGame, CopyText, StartTimer }

public sealed class CustomElement
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public ElementKind Kind { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 120;
    public double Height { get; set; } = 40;
    public string Text { get; set; } = "";
    public string Font { get; set; } = "";
    public double FontSize { get; set; } = 16;
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    public TextAlign Align { get; set; }
    /// <summary>Textfarbe. Leer = passt sich dem Design an.</summary>
    public string Color { get; set; } = "";
    /// <summary>Füllfarbe. Leer = Akzent bei Schaltflächen und Formen.</summary>
    public string Fill { get; set; } = "";
    public double Radius { get; set; } = 10;
    public double Opacity { get; set; } = 1;
    public double Rotation { get; set; }
    public ShapeKind Shape { get; set; }
    public string Glyph { get; set; } = "";
    /// <summary>Kennung des Live-Werts, z. B. "time" oder "cpu".</summary>
    public string Value { get; set; } = "time";
    /// <summary>Dateiname im Bilderordner der eigenen Widgets.</summary>
    public string Image { get; set; } = "";
    public bool Cover { get; set; } = true;
    public ElementAction Action { get; set; }
    public string Target { get; set; } = "";

    public CustomElement Clone(bool newId = true)
    {
        var copy = (CustomElement)MemberwiseClone();
        if (newId) copy.Id = Guid.NewGuid().ToString("N")[..8];
        return copy;
    }
}

public sealed class CustomWidget
{
    public const double MinSize = 60, MaxSize = 1600;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Mein Widget";
    public double Width { get; set; } = 360;
    public double Height { get; set; } = 220;
    public BackgroundKind Background { get; set; } = BackgroundKind.Glass;
    public string Color1 { get; set; } = "#2A1250";
    public string Color2 { get; set; } = "#7A2BD0";
    public double Angle { get; set; } = 60;
    public double BackgroundOpacity { get; set; } = 1;
    public string BackgroundImage { get; set; } = "";
    public double Radius { get; set; } = 18;
    /// <summary>Glasmaterial oder leer für das eingestellte Design.</summary>
    public string Material { get; set; } = "";
    public List<CustomElement> Elements { get; set; } = [];

    public CustomWidget Clone(bool newId)
    {
        var copy = (CustomWidget)MemberwiseClone();
        copy.Elements = [.. Elements.Select(e => e.Clone(newId))];
        if (newId) copy.Id = Guid.NewGuid().ToString("N");
        return copy;
    }

    public void Normalize()
    {
        static double C(double v, double min, double max, double fallback) => double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;
        if (string.IsNullOrWhiteSpace(Id) || !Id.All(char.IsLetterOrDigit) || Id.Length > 64) Id = Guid.NewGuid().ToString("N");
        Name = string.IsNullOrWhiteSpace(Name) ? "Mein Widget" : Name.Trim()[..Math.Min(80, Name.Trim().Length)];
        Width = C(Width, MinSize, MaxSize, 360); Height = C(Height, MinSize, MaxSize, 220);
        Radius = C(Radius, 0, 80, 18); BackgroundOpacity = C(BackgroundOpacity, 0, 1, 1); Angle = C(Angle, -360, 360, 60);
        Color1 ??= "#2A1250"; Color2 ??= "#7A2BD0"; Material ??= ""; BackgroundImage = SafeFile(BackgroundImage);
        Elements ??= [];
        Elements.RemoveAll(e => e is null);
        if (Elements.Count > 200) Elements.RemoveRange(200, Elements.Count - 200);
        foreach (var e in Elements)
        {
            e.Id ??= Guid.NewGuid().ToString("N")[..8];
            e.Text ??= ""; e.Font ??= ""; e.Color ??= ""; e.Fill ??= ""; e.Glyph ??= ""; e.Target ??= ""; e.Value ??= "time";
            e.Image = SafeFile(e.Image);
            e.Width = C(e.Width, 4, MaxSize, 120); e.Height = C(e.Height, 2, MaxSize, 40);
            e.X = C(e.X, -MaxSize, MaxSize, 0); e.Y = C(e.Y, -MaxSize, MaxSize, 0);
            e.FontSize = C(e.FontSize, 6, 200, 16); e.Radius = C(e.Radius, 0, 200, 10); e.Opacity = C(e.Opacity, 0, 1, 1); e.Rotation = C(e.Rotation, -360, 360, 0);
        }
    }

    /// <summary>Nur reine Dateinamen, damit eine importierte Datei nicht auf fremde Ordner zeigen kann.</summary>
    private static string SafeFile(string? name) => string.IsNullOrEmpty(name) || name.IndexOfAny(['/', '\\', ':']) >= 0 || name.Contains("..") ? "" : name;

    public IEnumerable<string> Images => Elements.Select(e => e.Image).Append(BackgroundImage).Where(i => i.Length > 0).Distinct();

    /// <summary>Aktionen, die etwas außerhalb von VortexUI öffnen. Sie werden vor einem Import angezeigt.</summary>
    public IEnumerable<string> ExternalTargets => Elements.Where(e => e.Action is ElementAction.OpenUrl or ElementAction.OpenPath && e.Target.Length > 0).Select(e => e.Target).Distinct();
}

/// <summary>Austauschdatei (.vxwidget): das Widget samt eingebetteter Bilder.</summary>
public sealed class WidgetPackage
{
    public const string Marker = "vortexui-widget";
    public const long MaxFile = 60_000_000;

    public string Format { get; set; } = "";
    public int Version { get; set; } = 1;
    public CustomWidget? Widget { get; set; }
    public Dictionary<string, byte[]> Images { get; set; } = [];

    /// <summary>Speichert Bilder neutral benannt, damit keine persönlichen Dateinamen weitergegeben werden.</summary>
    public static byte[] Export(CustomWidget widget, Func<string, byte[]?> readImage)
    {
        var copy = widget.Clone(newId: false);
        var package = new WidgetPackage { Format = Marker, Widget = copy };
        foreach (var image in copy.Images.ToList()) if (readImage(image) is { } data) package.Images[image] = data;
        return JsonSerializer.SerializeToUtf8Bytes(package, JsonStore.Options);
    }

    public static WidgetPackage Import(byte[] data)
    {
        if (data.Length > MaxFile) throw new InvalidDataException("Die Datei ist zu groß.");
        WidgetPackage? package;
        try { package = JsonSerializer.Deserialize<WidgetPackage>(data, JsonStore.Options); }
        catch (JsonException) { package = null; }
        if (package?.Format != Marker || package.Widget is null) throw new InvalidDataException("Das ist keine VortexUI-Widget-Datei.");
        if (package.Version > 1) throw new InvalidDataException("Die Datei stammt aus einer neueren Version von VortexUI.");
        package.Widget.Normalize();
        package.Widget.Id = Guid.NewGuid().ToString("N"); // Ein Import überschreibt nie ein vorhandenes Widget.
        package.Images = (package.Images ?? []).Where(p => p.Value is not null && package.Widget.Images.Contains(p.Key)).ToDictionary();
        return package;
    }
}

/// <summary>Verschieben und Skalieren im Builder: Griffe, Raster und Hilfslinien.</summary>
public static class CanvasMath
{
    /// <param name="handle">Himmelsrichtung des Griffs, z. B. "SE". Leer = verschieben.</param>
    public static Box Drag(Box start, string handle, double dx, double dy, bool keepRatio, double min = 8)
    {
        if (handle.Length == 0) return start with { X = start.X + dx, Y = start.Y + dy };
        double l = start.X, t = start.Y, r = start.Right, b = start.Bottom;
        if (handle.Contains('W')) l = Math.Min(l + dx, r - min);
        if (handle.Contains('E')) r = Math.Max(r + dx, l + min);
        if (handle.Contains('N')) t = Math.Min(t + dy, b - min);
        if (handle.Contains('S')) b = Math.Max(b + dy, t + min);
        if (keepRatio && handle.Length == 2 && start.Width > 0 && start.Height > 0)
        {
            var scale = Math.Max((r - l) / start.Width, (b - t) / start.Height);
            double w = start.Width * scale, h = start.Height * scale;
            if (handle.Contains('W')) l = r - w; else r = l + w;
            if (handle.Contains('N')) t = b - h; else b = t + h;
        }
        return new(l, t, r - l, b - t);
    }

    /// <summary>Rastet an Kanten und Mitten anderer Elemente und der Fläche ein und liefert die getroffenen Linien.</summary>
    public static Box Snap(Box box, string handle, IEnumerable<Box> others, double width, double height, double threshold, out double? guideX, out double? guideY)
    {
        guideX = guideY = null;
        var xs = new List<double> { 0, width / 2, width };
        var ys = new List<double> { 0, height / 2, height };
        foreach (var o in others) { xs.AddRange([o.X, o.CenterX, o.Right]); ys.AddRange([o.Y, o.CenterY, o.Bottom]); }

        static (double Delta, double? Line) Best(double[] edges, List<double> lines, double threshold)
        {
            (double Delta, double? Line) best = (0, null);
            foreach (var edge in edges)
                foreach (var line in lines)
                    if (Math.Abs(line - edge) < threshold && (best.Line is null || Math.Abs(line - edge) < Math.Abs(best.Delta))) best = (line - edge, line);
            return best;
        }

        double[] ex = handle.Length == 0 ? [box.X, box.CenterX, box.Right] : handle.Contains('W') ? [box.X] : handle.Contains('E') ? [box.Right] : [];
        double[] ey = handle.Length == 0 ? [box.Y, box.CenterY, box.Bottom] : handle.Contains('N') ? [box.Y] : handle.Contains('S') ? [box.Bottom] : [];
        var (dx, gx) = Best(ex, xs, threshold);
        var (dy, gy) = Best(ey, ys, threshold);
        (guideX, guideY) = (gx, gy);
        return Drag(box, handle, dx, dy, false);
    }
}

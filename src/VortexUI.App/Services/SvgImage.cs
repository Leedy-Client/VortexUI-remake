using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace VortexUI.App;

/// <summary>
/// Liest SVG-Symbole in eine Vektorgrafik von WPF. Unterstützt sind Formen, Pfade, Gruppen, use, Verläufe, einfache Beschneidung und Stilregeln.
/// Skripte, Verweise auf andere Dateien und externe Entitäten werden nie ausgeführt oder geladen.
/// </summary>
public sealed class SvgImage
{
    private static readonly XNamespace XLink = "http://www.w3.org/1999/xlink";
    private static readonly HashSet<string> Silent = ["defs", "symbol", "title", "desc", "metadata", "style", "lineargradient", "radialgradient", "clippath", "namedview"];
    private static readonly string[] Inherited = ["fill", "stroke", "stroke-width", "fill-opacity", "stroke-opacity", "fill-rule", "stroke-linecap", "stroke-linejoin", "stroke-dasharray", "color", "visibility", "clip-rule"];

    private readonly Dictionary<string, XElement> _ids = [];
    private readonly List<(string Selector, Dictionary<string, string> Rules)> _css = [];
    private readonly Func<string, Brush?> _theme;
    private int _count;

    public DrawingImage Image { get; }
    /// <summary>Verwendete, aber nicht darstellbare Bestandteile, z. B. "Text" oder "Filter".</summary>
    public SortedSet<string> Missing { get; } = [];

    /// <param name="theme">Löst currentColor und url(#vx-…) auf, damit mitgelieferte Symbole dem Farbschema folgen.</param>
    public SvgImage(string xml, Func<string, Brush?> theme)
    {
        _theme = theme;
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = 8_000_000 });
        var root = XDocument.Load(reader).Root;
        if (root is null || root.Name.LocalName != "svg") throw new InvalidDataException("Das ist keine SVG-Datei.");
        foreach (var e in root.DescendantsAndSelf())
        {
            if (e.Attribute("id")?.Value is { Length: > 0 } id) _ids.TryAdd(id, e);
            if (e.Name.LocalName == "style") ReadCss(e.Value);
        }
        var box = SvgText.Numbers(root.Attribute("viewBox")?.Value);
        var view = box.Count == 4 && box[2] > 0 && box[3] > 0 ? new Rect(box[0], box[1], box[2], box[3]) : new Rect(0, 0, Length(root.Attribute("width")?.Value, 100), Length(root.Attribute("height")?.Value, 100));
        if (view.Width <= 0 || view.Height <= 0) view = new Rect(0, 0, 100, 100);

        var group = new DrawingGroup { ClipGeometry = new RectangleGeometry(view) };
        // Unsichtbare Fläche in Größe der Zeichenfläche, sonst ginge der Rand um das Motiv verloren.
        group.Children.Add(new GeometryDrawing { Brush = Brushes.Transparent, Geometry = new RectangleGeometry(view) });
        var style = Style(root, new Dictionary<string, string> { ["fill"] = "#000000", ["stroke"] = "none", ["stroke-width"] = "1" });
        foreach (var child in root.Elements()) Draw(child, style, group, 0);
        if (group.Children.Count == 1) throw new InvalidDataException(Missing.Count > 0 ? $"Die Datei besteht nur aus Inhalten, die VortexUI nicht darstellen kann ({string.Join(", ", Missing)})." : "Die Datei enthält keine sichtbaren Formen.");
        group.Freeze();
        Image = new DrawingImage(group);
        Image.Freeze();
    }

    // ---------------------------------------------------------------- Stil

    private void ReadCss(string css)
    {
        css = System.Text.RegularExpressions.Regex.Replace(css, @"/\*.*?\*/|@[^{;]*;", "", System.Text.RegularExpressions.RegexOptions.Singleline);
        foreach (var block in css.Split('}'))
        {
            var open = block.IndexOf('{');
            if (open < 0) continue;
            var rules = Declarations(block[(open + 1)..]);
            foreach (var selector in block[..open].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)) _css.Add((selector, rules));
        }
    }

    private static Dictionary<string, string> Declarations(string text)
    {
        var result = new Dictionary<string, string>();
        foreach (var part in text.Split(';'))
            if (part.IndexOf(':') is > 0 and var at) result[part[..at].Trim().ToLowerInvariant()] = part[(at + 1)..].Replace("!important", "").Trim();
        return result;
    }

    private Dictionary<string, string> Style(XElement e, IReadOnlyDictionary<string, string> parent)
    {
        var style = Inherited.Where(parent.ContainsKey).ToDictionary(k => k, k => parent[k]);
        void Put(string key, string value) { if (value == "inherit") { if (parent.TryGetValue(key, out var p)) style[key] = p; } else style[key] = value; }
        foreach (var a in e.Attributes()) if (a.Name.Namespace == XNamespace.None) Put(a.Name.LocalName, a.Value.Trim());
        var classes = e.Attribute("class")?.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];
        foreach (var (selector, rules) in _css)
            if (selector == e.Name.LocalName || selector == "*" || selector[0] == '.' && classes.Contains(selector[1..]) || selector[0] == '#' && selector[1..] == e.Attribute("id")?.Value)
                foreach (var (key, value) in rules) Put(key, value);
        if (e.Attribute("style")?.Value is { } own) foreach (var (key, value) in Declarations(own)) Put(key, value);
        return style;
    }

    private static double Length(string? text, double whole, double fallback = double.NaN)
    {
        if (SvgText.Numbers(text) is not [var value, ..]) return double.IsNaN(fallback) ? whole : fallback;
        return text!.TrimEnd().EndsWith('%') ? value / 100 * whole : value;
    }

    private static double Get(IReadOnlyDictionary<string, string> style, string key, double fallback) => Length(style.GetValueOrDefault(key), 1, fallback);

    // ---------------------------------------------------------------- Zeichnen

    private void Draw(XElement e, IReadOnlyDictionary<string, string> parent, DrawingGroup target, int depth)
    {
        if (depth > 24 || ++_count > 6000) throw new InvalidDataException("Die Grafik ist zu umfangreich für ein Symbol.");
        var kind = e.Name.LocalName.ToLowerInvariant();
        if (Silent.Contains(kind) || e.Name.NamespaceName is not ("" or "http://www.w3.org/2000/svg")) return;
        var style = Style(e, parent);
        if (style.GetValueOrDefault("display") == "none") return;
        if (style.GetValueOrDefault("filter") is { } filter && filter != "none") Missing.Add("Filter");
        if (style.GetValueOrDefault("mask") is { } mask && mask != "none") Missing.Add("Masken");

        var group = new DrawingGroup { Opacity = Math.Clamp(Get(style, "opacity", 1), 0, 1) };
        var transform = Transform(e.Attribute("transform")?.Value);
        if (Clip(style.GetValueOrDefault("clip-path")) is { } clip) group.ClipGeometry = clip;
        switch (kind)
        {
            case "g" or "svg" or "a" or "switch":
                foreach (var child in e.Elements()) Draw(child, style, group, depth + 1);
                break;
            case "use":
                if (Reference(e) is not { } source || source == e || source.Descendants().Contains(e)) return;
                transform = new Matrix(1, 0, 0, 1, Length(e.Attribute("x")?.Value, 1, 0), Length(e.Attribute("y")?.Value, 1, 0)) * transform;
                if (source.Name.LocalName == "symbol") foreach (var child in source.Elements()) Draw(child, Style(source, style), group, depth + 1);
                else Draw(source, style, group, depth + 1);
                break;
            default:
                if (Shape(e, style) is not { } geometry)
                {
                    Missing.Add(kind switch { "text" or "tspan" => "Text", "image" => "eingebettete Bilder", "script" => "Skripte", "foreignobject" => "HTML-Inhalte", "mask" => "Masken", "filter" => "Filter", "pattern" => "Muster", "animate" or "animatetransform" or "set" => "Animationen", _ => kind });
                    return;
                }
                if (style.GetValueOrDefault("visibility") is "hidden" or "collapse") return;
                var bounds = geometry.Bounds;
                var fill = BrushOf(style, "fill", bounds);
                var pen = Stroke(style, bounds);
                if (fill is null && pen is null) return;
                group.Children.Add(new GeometryDrawing { Brush = fill, Pen = pen, Geometry = geometry });
                break;
        }
        if (group.Children.Count == 0) return;
        if (!transform.IsIdentity) group.Transform = new MatrixTransform(transform);
        target.Children.Add(group);
    }

    private XElement? Reference(XElement e)
    {
        var href = (e.Attribute("href") ?? e.Attribute(XLink + "href"))?.Value;
        return href is ['#', .. var id] ? _ids.GetValueOrDefault(id) : null; // Nur Verweise innerhalb der Datei.
    }

    private static Geometry? Shape(XElement e, IReadOnlyDictionary<string, string> style, string rule = "fill-rule")
    {
        double N(string name, double fallback = 0) => Length(e.Attribute(name)?.Value, 1, fallback);
        switch (e.Name.LocalName)
        {
            case "path":
                var data = SvgText.NormalizePath(e.Attribute("d")?.Value ?? "");
                return data.Length == 0 ? new GeometryGroup() : Geometry.Parse((style.GetValueOrDefault(rule) == "evenodd" ? "F0 " : "F1 ") + data);
            case "rect":
                double w = N("width"), h = N("height"), rx = N("rx", N("ry")), ry = N("ry", N("rx"));
                return new RectangleGeometry(new Rect(N("x"), N("y"), Math.Max(0, w), Math.Max(0, h)), Math.Min(rx, w / 2), Math.Min(ry, h / 2));
            case "circle": return new EllipseGeometry { Center = new Point(N("cx"), N("cy")), RadiusX = N("r"), RadiusY = N("r") };
            case "ellipse": return new EllipseGeometry { Center = new Point(N("cx"), N("cy")), RadiusX = N("rx"), RadiusY = N("ry") };
            case "line": return new LineGeometry(new Point(N("x1"), N("y1")), new Point(N("x2"), N("y2")));
            case "polyline" or "polygon":
                var points = SvgText.Numbers(e.Attribute("points")?.Value);
                if (points.Count < 4) return new GeometryGroup();
                var figure = new PathFigure { StartPoint = new Point(points[0], points[1]), IsClosed = e.Name.LocalName == "polygon" };
                for (var i = 2; i + 1 < points.Count; i += 2) figure.Segments!.Add(new LineSegment { Point = new Point(points[i], points[i + 1]) });
                return new PathGeometry { Figures = [figure], FillRule = style.GetValueOrDefault(rule) == "evenodd" ? FillRule.EvenOdd : FillRule.Nonzero };
            default: return null;
        }
    }

    private Geometry? Clip(string? value)
    {
        if (Url(value) is not { } id || _ids.GetValueOrDefault(id) is not { } e || e.Name.LocalName != "clipPath") return null;
        if (e.Attribute("clipPathUnits")?.Value == "objectBoundingBox") { Missing.Add("relative Beschneidung"); return null; }
        var result = new GeometryGroup { FillRule = FillRule.Nonzero };
        foreach (var child in e.Elements())
        {
            var source = child.Name.LocalName == "use" ? Reference(child) : child;
            if (source is null || Shape(source, Style(source, new Dictionary<string, string>()), "clip-rule") is not { } shape) continue;
            var matrix = Transform(child.Attribute("transform")?.Value);
            if (!matrix.IsIdentity) { shape = shape.Clone(); shape.Transform = new MatrixTransform(matrix); }
            result.Children.Add(shape);
        }
        return result;
    }

    // ---------------------------------------------------------------- Farben

    private static string? Url(string? value) =>
        value is not null && value.StartsWith("url(", StringComparison.Ordinal) && value.IndexOf(')') is > 4 and var end && value[4..end].Trim('\'', '"', ' ') is ['#', .. var id] ? id : null;

    private Brush? BrushOf(IReadOnlyDictionary<string, string> style, string key, Rect bounds)
    {
        var value = style.GetValueOrDefault(key, "none").Trim();
        var opacity = Math.Clamp(Get(style, key + "-opacity", 1), 0, 1);
        if (value is "none" or "transparent" or "" || opacity <= 0) return null;
        if (value == "currentColor") value = style.GetValueOrDefault("color", "currentColor");
        Brush? brush;
        if (value == "currentColor") brush = _theme("currentColor");
        else if (Url(value) is { } id)
            brush = _ids.GetValueOrDefault(id) is { } source ? Gradient(source, bounds) : _theme(id) ?? (value.IndexOf(')') is var end && value[(end + 1)..].Trim() is { Length: > 0 } rest ? Solid(rest) : null);
        else brush = Solid(value);
        if (brush is null || opacity >= 1) return brush;
        brush = Paint.Fade(brush, opacity);
        brush.Freeze();
        return brush;
    }

    private static Color? ParseColor(string? text)
    {
        if (SvgText.Color(text) is { } c) return Color.FromArgb((byte)Math.Round(c.A * 255), (byte)Math.Round(c.R * 255), (byte)Math.Round(c.G * 255), (byte)Math.Round(c.B * 255));
        try { return string.IsNullOrWhiteSpace(text) || text.Contains('#') ? null : (Color)ColorConverter.ConvertFromString(text.Trim()); }
        catch (FormatException) { return null; }
    }

    private static SolidColorBrush? Solid(string text) => ParseColor(text) is { } color ? ThemeService.Solid(color) : null;

    private Pen? Stroke(IReadOnlyDictionary<string, string> style, Rect bounds)
    {
        var width = Get(style, "stroke-width", 1);
        if (width <= 0 || BrushOf(style, "stroke", bounds) is not { } brush) return null;
        var cap = style.GetValueOrDefault("stroke-linecap") switch { "round" => PenLineCap.Round, "square" => PenLineCap.Square, _ => PenLineCap.Flat };
        var pen = new Pen(brush, width)
        {
            StartLineCap = cap, EndLineCap = cap, DashCap = cap, MiterLimit = Math.Max(1, Get(style, "stroke-miterlimit", 4)),
            LineJoin = style.GetValueOrDefault("stroke-linejoin") switch { "round" => PenLineJoin.Round, "bevel" => PenLineJoin.Bevel, _ => PenLineJoin.Miter },
        };
        var dashes = SvgText.Numbers(style.GetValueOrDefault("stroke-dasharray"));
        if (dashes.Sum() > 0) pen.DashStyle = new DashStyle(dashes.Select(d => d / width), Get(style, "stroke-dashoffset", 0) / width);
        pen.Freeze();
        return pen;
    }

    private Brush? Gradient(XElement e, Rect bounds)
    {
        if (e.Name.LocalName is not ("linearGradient" or "radialGradient")) { Missing.Add("Muster"); return null; }
        // Verläufe dürfen Werte von anderen Verläufen übernehmen.
        var chain = new List<XElement> { e };
        while (chain.Count < 8 && Reference(chain[^1]) is { } next && !chain.Contains(next)) chain.Add(next);
        string? A(string name) => chain.Select(x => x.Attribute(name)?.Value).FirstOrDefault(x => x is not null);
        var stops = new List<GradientStop>();
        var last = 0.0;
        foreach (var stop in chain.Select(x => x.Elements().Where(s => s.Name.LocalName == "stop").ToList()).FirstOrDefault(s => s.Count > 0) ?? [])
        {
            var style = Style(stop, new Dictionary<string, string>());
            var color = style.GetValueOrDefault("stop-color", "black") is "currentColor" && _theme("currentColor") is SolidColorBrush own ? own.Color : ParseColor(style.GetValueOrDefault("stop-color", "black")) ?? Colors.Black;
            color = ThemeService.WithAlpha(color, (byte)(color.A * Math.Clamp(Get(style, "stop-opacity", 1), 0, 1)));
            last = Math.Max(last, Math.Clamp(Length(style.GetValueOrDefault("offset"), 1, 0), 0, 1));
            stops.Add(new GradientStop(color, last));
        }
        if (stops.Count == 0) return null;
        if (stops.Count == 1) return ThemeService.Solid(stops[0].Color);
        var user = A("gradientUnits") == "userSpaceOnUse";
        if (!user && (bounds.Width <= 0 || bounds.Height <= 0)) return ThemeService.Solid(stops[^1].Color);
        double N(string name, double fallback) => Length(A(name), 1, fallback);
        GradientBrush brush = e.Name.LocalName == "linearGradient"
            ? Paint.Linear(stops, new Point(N("x1", 0), N("y1", 0)), new Point(N("x2", 1), N("y2", 0)), absolute: true)
            : Paint.Radial(stops, new Point(N("fx", N("cx", 0.5)), N("fy", N("cy", 0.5))), N("r", 0.5), new Point(N("cx", 0.5), N("cy", 0.5)), absolute: true);
        var matrix = Transform(A("gradientTransform"));
        if (!user) matrix *= new Matrix(bounds.Width, 0, 0, bounds.Height, bounds.X, bounds.Y);
        if (!matrix.IsIdentity) brush.Transform = new MatrixTransform(matrix);
        brush.SpreadMethod = A("spreadMethod") switch { "reflect" => GradientSpreadMethod.Reflect, "repeat" => GradientSpreadMethod.Repeat, _ => GradientSpreadMethod.Pad };
        brush.Freeze();
        return brush;
    }

    private static Matrix Transform(string? text)
    {
        var result = Matrix.Identity;
        if (string.IsNullOrWhiteSpace(text)) return result;
        foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(text, @"(\w+)\s*\(([^)]*)\)"))
        {
            var n = SvgText.Numbers(match.Groups[2].Value);
            double V(int i, double fallback = 0) => i < n.Count ? n[i] : fallback;
            var m = Matrix.Identity;
            switch (match.Groups[1].Value)
            {
                case "matrix" when n.Count == 6: m = new Matrix(n[0], n[1], n[2], n[3], n[4], n[5]); break;
                case "translate": m = new Matrix(1, 0, 0, 1, V(0), V(1)); break;
                case "scale": m = new Matrix(V(0, 1), 0, 0, V(1, V(0, 1)), 0, 0); break;
                case "rotate":
                    var (sin, cos) = Math.SinCos(V(0) * Math.PI / 180);
                    m = new Matrix(cos, sin, -sin, cos, V(1) * (1 - cos) + V(2) * sin, V(2) * (1 - cos) - V(1) * sin);
                    break;
                case "skewX": m = new Matrix(1, 0, Math.Tan(V(0) * Math.PI / 180), 1, 0, 0); break;
                case "skewY": m = new Matrix(1, Math.Tan(V(0) * Math.PI / 180), 0, 1, 0, 0); break;
            }
            result = m * result; // Rechts stehende Angaben wirken zuerst.
        }
        return result;
    }
}
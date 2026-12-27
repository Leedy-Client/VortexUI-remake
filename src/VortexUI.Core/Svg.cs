using System.Globalization;
using System.Text;

namespace VortexUI.Core;

/// <summary>Teile des SVG-Formats, die ohne Oberfläche auskommen und sich deshalb testen lassen.</summary>
public static class SvgText
{
    /// <summary>
    /// Bringt Pfaddaten in eine eindeutige Schreibweise. SVG darf Zahlen und Bogenschalter ohne Trennzeichen aneinanderreihen
    /// ("a1 1 0 01.5.5"), der Parser von WPF kennt das nicht. Unbekannte Zeichen beenden den Pfad wie im Standard vorgesehen.
    /// </summary>
    public static string NormalizePath(string data)
    {
        var result = new StringBuilder(data.Length + 16);
        var i = 0;
        var command = '\0';
        while (true)
        {
            Skip(data, ref i);
            if (i >= data.Length) break;
            if (char.IsAsciiLetter(data[i]))
            {
                if (!"MmLlHhVvCcSsQqTtAaZz".Contains(data[i])) break;
                command = data[i++];
                if (command is 'Z' or 'z') { result.Append(" Z"); command = '\0'; continue; }
            }
            else if (command == '\0') break;
            var count = char.ToUpperInvariant(command) switch { 'H' or 'V' => 1, 'M' or 'L' or 'T' => 2, 'S' or 'Q' => 4, 'C' => 6, _ => 7 };
            var values = new double[count];
            var complete = true;
            for (var k = 0; k < count && complete; k++)
            {
                Skip(data, ref i);
                if (count == 7 && k is 3 or 4)
                {
                    complete = i < data.Length && data[i] is '0' or '1';
                    if (complete) values[k] = data[i++] - '0';
                }
                else complete = Number(data, ref i, out values[k]);
            }
            if (!complete) break;
            result.Append(' ').Append(command);
            for (var k = 0; k < count; k++) result.Append(k == 0 ? "" : ",").Append(values[k].ToString("R", CultureInfo.InvariantCulture));
            // Weitere Zahlenpaare nach "M" sind laut Standard Linien.
            command = command switch { 'M' => 'L', 'm' => 'l', _ => command };
        }
        return result.ToString().TrimStart();
    }

    /// <summary>Zahlenliste wie in points="…" oder viewBox="…".</summary>
    public static List<double> Numbers(string? text)
    {
        var list = new List<double>();
        if (text is null) return list;
        for (var i = 0; ;)
        {
            Skip(text, ref i);
            if (i >= text.Length || !Number(text, ref i, out var value)) return list;
            list.Add(value);
        }
    }

    private static void Skip(string s, ref int i) { while (i < s.Length && (char.IsWhiteSpace(s[i]) || s[i] == ',')) i++; }

    private static bool Number(string s, ref int i, out double value)
    {
        var start = i;
        if (i < s.Length && s[i] is '+' or '-') i++;
        while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
        if (i < s.Length && s[i] == '.') { i++; while (i < s.Length && char.IsAsciiDigit(s[i])) i++; }
        if (i + 1 < s.Length && s[i] is 'e' or 'E' && (char.IsAsciiDigit(s[i + 1]) || i + 2 < s.Length && s[i + 1] is '+' or '-' && char.IsAsciiDigit(s[i + 2])))
        {
            i += 2;
            while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
        }
        return double.TryParse(s.AsSpan(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
    }

    /// <summary>Hex- und rgb()/hsl()-Farben als (A, R, G, B) von 0 bis 1. Namen wie "red" löst der Aufrufer auf.</summary>
    public static (double A, double R, double G, double B)? Color(string? text)
    {
        text = text?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(text)) return null;
        if (text[0] == '#')
        {
            var hex = text[1..];
            if (!hex.All(char.IsAsciiHexDigit)) return null;
            if (hex.Length is 3 or 4) hex = string.Concat(hex.Select(c => new string(c, 2)));
            if (hex.Length is not (6 or 8)) return null;
            double Part(int at) => Convert.ToInt32(hex.Substring(at, 2), 16) / 255.0;
            return (hex.Length == 8 ? Part(6) : 1, Part(0), Part(2), Part(4));
        }
        var open = text.IndexOf('(');
        if (open < 3 || !text.EndsWith(')')) return null;
        var parts = text[(open + 1)..^1].Split([',', ' ', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 3) return null;
        static double Value(string p, double full) => double.TryParse(p.TrimEnd('%').Replace("deg", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? p.EndsWith('%') ? v / 100 : v / full : 0;
        var alpha = parts.Length > 3 ? Math.Clamp(Value(parts[3], 1), 0, 1) : 1;
        if (text.StartsWith("rgb", StringComparison.Ordinal)) return (alpha, Math.Clamp(Value(parts[0], 255), 0, 1), Math.Clamp(Value(parts[1], 255), 0, 1), Math.Clamp(Value(parts[2], 255), 0, 1));
        if (!text.StartsWith("hsl", StringComparison.Ordinal)) return null;
        double h = (Value(parts[0], 360) % 1 + 1) % 1 * 12, s = Math.Clamp(Value(parts[1], 100), 0, 1), l = Math.Clamp(Value(parts[2], 100), 0, 1), a = s * Math.Min(l, 1 - l);
        double F(double n) { var k = (n + h) % 12; return l - a * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1)); }
        return (alpha, F(0), F(8), F(4));
    }
}
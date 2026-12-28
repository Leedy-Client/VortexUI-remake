using System.Globalization;
using System.Text.RegularExpressions;

namespace VortexUI.Core;

public enum WebKind { Page, YouTube, VideoFile }

/// <summary>Prüft und ordnet Adressen ein, die der Benutzer einfügt. Zugelassen sind nur http und https.</summary>
public sealed record WebAddress(Uri Uri, WebKind Kind, string? VideoId = null)
{
    private static readonly string[] VideoExtensions = [".mp4", ".m4v", ".mov", ".webm", ".wmv", ".mkv", ".avi"];
    public static bool IsVideoFile(string path) => VideoExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());
    public static bool LooksLikeUrl(string? text) => text is not null && Regex.IsMatch(text.Trim(), @"^https?://", RegexOptions.IgnoreCase);

    public string Host => Uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? Uri.Host[4..] : Uri.Host;

    public static WebAddress? Parse(string? text, out string problem)
    {
        problem = "";
        text = (text ?? "").Trim();
        if (text.Length == 0) { problem = "Bitte eine Adresse eingeben."; return null; }
        if (text.Length > 4096) { problem = "Die Adresse ist zu lang."; return null; }
        if (Regex.IsMatch(text, @"^[a-z][a-z0-9+.\-]*:", RegexOptions.IgnoreCase) && !Regex.IsMatch(text, @"^https?://", RegexOptions.IgnoreCase) && !Regex.IsMatch(text, @"^[\w.\-]+:\d+(/|$)"))
        {
            problem = "Nur Adressen mit http:// oder https:// sind möglich.";
            return null;
        }
        if (!Regex.IsMatch(text, @"^https?://", RegexOptions.IgnoreCase)) text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.Host.Length == 0
            || !uri.Host.Contains('.') && uri.Host != "localhost" && uri.HostNameType == UriHostNameType.Dns || text.Contains(' '))
        {
            problem = "Das ist keine gültige Internetadresse. Beispiel: https://www.youtube.com";
            return null;
        }
        if (uri.UserInfo.Length > 0) { problem = "Adressen mit eingebetteten Zugangsdaten werden aus Sicherheitsgründen abgelehnt."; return null; }
        if (YouTubeId(uri) is { } id) return new(uri, WebKind.YouTube, id);
        return new(uri, IsVideoFile(uri.AbsolutePath) ? WebKind.VideoFile : WebKind.Page);
    }

    public static string? YouTubeId(Uri uri)
    {
        var host = uri.Host.ToLowerInvariant();
        string? id = null;
        if (host is "youtu.be" or "www.youtu.be") id = uri.AbsolutePath.Trim('/').Split('/')[0];
        else if (host is "youtube.com" or "youtube-nocookie.com" || host.EndsWith(".youtube.com") || host.EndsWith(".youtube-nocookie.com"))
        {
            var parts = uri.AbsolutePath.Trim('/').Split('/');
            if (parts[0] == "watch") id = Regex.Match(uri.Query, @"[?&]v=([^&]+)").Groups[1].Value;
            else if (parts.Length > 1 && parts[0] is "shorts" or "embed" or "live" or "v") id = parts.ElementAtOrDefault(1);
        }
        return id is not null && Regex.IsMatch(id, @"^[\w\-]{11}$") ? id : null;
    }

    /// <summary>Prüft eine Adresse für den Videohintergrund und erklärt, warum sie gegebenenfalls nicht geht.</summary>
    public static WebAddress? ForWallpaper(string? text, out string problem)
    {
        if (Parse(text, out problem) is not { } address) return null;
        if (address.Kind != WebKind.Page) return address;
        problem = address.Host.Contains("youtube", StringComparison.OrdinalIgnoreCase) || address.Host == "youtu.be"
            ? "Der YouTube-Link enthält kein einzelnes Video. Kanäle, Suchseiten und reine Playlists gehen nicht. Öffne das Video und kopiere die Adresse aus der Adresszeile."
            : $"{address.Host} liefert unter dieser Adresse eine Webseite und keine Videodatei. Unterstützt werden YouTube-Videos und direkte Links, die auf .mp4, .m4v, .mov, .webm oder .wmv enden.";
        return null;
    }
}

/// <summary>Rechner für das Rechner-Widget: Punkt vor Strich, Klammern, Potenz, Prozent und Wurzel.</summary>
public static class Calculator
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public static bool TryEvaluate(string text, out double value, out string problem)
    {
        value = 0; problem = "";
        var source = text.Replace(" ", "").Replace("×", "*").Replace("÷", "/").Replace("−", "-").Replace(':', '/');
        if (source.Length == 0) return false;
        var at = 0;
        try
        {
            value = Sum();
            if (at < source.Length) throw new FormatException("Eingabe nicht verstanden");
            if (double.IsNaN(value)) throw new FormatException("Nicht definiert");
            if (double.IsInfinity(value)) throw new FormatException("Ergebnis zu groß");
            return true;
        }
        catch (FormatException ex) { problem = ex.Message; return false; }

        double Sum()
        {
            var left = Product();
            while (at < source.Length && source[at] is '+' or '-')
            {
                var plus = source[at++] == '+';
                var start = at;
                var right = Product();
                // "200 + 10 %" meint 10 % von 200.
                if (at <= source.Length && source[at - 1] == '%' && source[start..(at - 1)].All(c => char.IsDigit(c) || c is ',' or '.')) right *= left;
                left = plus ? left + right : left - right;
            }
            return left;
        }
        double Product()
        {
            var left = Unary();
            while (at < source.Length)
            {
                if (source[at] == '*') { at++; left *= Unary(); }
                else if (source[at] == '/') { at++; var right = Unary(); if (right == 0) throw new FormatException("Division durch null"); left /= right; }
                else if (source[at] is '(' or '√' or 'π') left *= Unary();
                else break;
            }
            return left;
        }
        double Unary()
        {
            if (at < source.Length && source[at] == '-') { at++; return -Unary(); }
            if (at < source.Length && source[at] == '+') { at++; return Unary(); }
            if (at < source.Length && source[at] == '√') { at++; var v = Unary(); if (v < 0) throw new FormatException("Wurzel aus negativer Zahl"); return Math.Sqrt(v); }
            var left = Atom();
            while (at < source.Length && source[at] is '%' or '²') { left = source[at] == '%' ? left / 100 : left * left; at++; }
            if (at < source.Length && source[at] == '^') { at++; return Math.Pow(left, Unary()); }
            return left;
        }
        double Atom()
        {
            if (at >= source.Length) throw new FormatException("Eingabe unvollständig");
            if (source[at] == '(')
            {
                at++;
                var inner = Sum();
                if (at < source.Length && source[at] == ')') at++;
                return inner;
            }
            if (source[at] == 'π') { at++; return Math.PI; }
            var start = at;
            while (at < source.Length && (char.IsDigit(source[at]) || source[at] is ',' or '.')) at++;
            // Große Ergebnisse stehen als "2E+15" im Feld und müssen sich weiterrechnen lassen.
            if (at > start && at < source.Length && source[at] == 'E')
            {
                var digits = at + 1 < source.Length && source[at + 1] is '+' or '-' ? at + 2 : at + 1;
                if (digits < source.Length && char.IsDigit(source[digits])) for (at = digits; at < source.Length && char.IsDigit(source[at]); ) at++;
            }
            var number = source[start..at];
            // Kommen Punkt und Komma vor, trennt das hintere die Nachkommastellen.
            if (number.Contains('.') && number.Contains(',')) number = number.Replace(number.LastIndexOf('.') > number.LastIndexOf(',') ? "," : ".", "");
            return double.TryParse(number.Replace('.', ','), NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, German, out var v) ? v : throw new FormatException(at >= source.Length ? "Eingabe unvollständig" : "Eingabe nicht verstanden");
        }
    }

    public static string Format(double value)
    {
        value = Math.Round(value, 12);
        if (value == 0) return "0";
        var size = Math.Abs(value);
        return size is >= 1e15 or < 1e-9 ? value.ToString("0.########E+0", German) : value.ToString("#,##0.############", German);
    }
}

/// <summary>Frequenzanalyse für den Visualizer.</summary>
public static class Spectrum
{
    /// <summary>FFT an Ort und Stelle, Länge muss eine Zweierpotenz sein.</summary>
    public static void Fft(float[] re, float[] im)
    {
        var n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (var length = 2; length <= n; length <<= 1)
        {
            var angle = -2 * MathF.PI / length;
            for (var start = 0; start < n; start += length)
                for (var k = 0; k < length / 2; k++)
                {
                    float c = MathF.Cos(angle * k), s = MathF.Sin(angle * k);
                    int a = start + k, b = a + length / 2;
                    float x = re[b] * c - im[b] * s, y = re[b] * s + im[b] * c;
                    (re[b], im[b]) = (re[a] - x, im[a] - y);
                    (re[a], im[a]) = (re[a] + x, im[a] + y);
                }
        }
    }

    /// <summary>Teilt das Spektrum in logarithmisch breite Bänder von 40 Hz bis 16 kHz, Werte 0 bis 1.</summary>
    public static float[] Bands(ReadOnlySpan<float> samples, int sampleRate, int bands)
    {
        var n = samples.Length;
        float[] re = new float[n], im = new float[n];
        for (var i = 0; i < n; i++) re[i] = samples[i] * (0.5f - 0.5f * MathF.Cos(2 * MathF.PI * i / (n - 1)));
        Fft(re, im);
        var result = new float[bands];
        double low = 40, high = Math.Min(16_000, sampleRate / 2.0 * 0.95);
        for (var b = 0; b < bands; b++)
        {
            double from = low * Math.Pow(high / low, (double)b / bands), to = low * Math.Pow(high / low, (b + 1.0) / bands);
            int i0 = Math.Clamp((int)(from * n / sampleRate), 1, n / 2 - 1), i1 = Math.Clamp((int)Math.Ceiling(to * n / sampleRate), i0 + 1, n / 2);
            float peak = 0;
            for (var i = i0; i < i1; i++) peak = Math.Max(peak, MathF.Sqrt(re[i] * re[i] + im[i] * im[i]) * 4 / n);
            // Musik verliert zu den Höhen hin rund 3 dB je Oktave, das wird ausgeglichen.
            var db = 20 * MathF.Log10(peak + 1e-7f) + (float)Math.Log2(from / 1000) * 3f;
            result[b] = Math.Clamp((db + 62) / 58, 0, 1);
        }
        return result;
    }
}

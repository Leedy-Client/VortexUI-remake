using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VortexUI.Core;

public sealed record LyricLine(TimeSpan Time, string Text);

public sealed record TrackKey(string Title, string Artist, string Album, TimeSpan Duration)
{
    /// <summary>Dateiname für den Zwischenspeicher. Enthält keinen Klartext und keine verbotenen Zeichen.</summary>
    public string CacheName => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(
        $"{Normalize(Title)}|{Normalize(Artist)}|{(int)Duration.TotalSeconds}")), 0, 12);

    /// <summary>Entfernt Zusätze wie "(Official Video)" oder "- Remastered 2011", die in Textdatenbanken fehlen.</summary>
    public static string Clean(string title)
    {
        var text = Regex.Replace(title, @"\s*[\(\[][^\)\]]*(official|video|audio|lyric|visualizer|remaster|hd|4k|mv)[^\)\]]*[\)\]]", "", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"\s+-\s+[^-]*(remaster|remastered|radio edit|single version|official).*$", "", RegexOptions.IgnoreCase);
        return text.Trim();
    }

    public static string Normalize(string text)
    {
        var builder = new StringBuilder();
        foreach (var c in text.ToLowerInvariant().Normalize(NormalizationForm.FormD))
            if (char.IsLetterOrDigit(c)) builder.Append(c);
        return builder.ToString();
    }

    public bool IsUsable => Title.Trim().Length > 0 && Artist.Trim().Length > 0;
}

/// <summary>Zeitgestempelte Liedtexte im LRC-Format. Ohne Zeitstempel gilt ein Text nie als synchronisiert.</summary>
public sealed class SyncedLyrics
{
    public IReadOnlyList<LyricLine> Lines { get; }
    public string Source { get; init; } = "";

    private SyncedLyrics(IReadOnlyList<LyricLine> lines) => Lines = lines;

    /// <returns>Null, wenn der Text keine verwertbaren Zeitstempel enthält.</returns>
    public static SyncedLyrics? Parse(string? lrc, string source = "")
    {
        if (string.IsNullOrWhiteSpace(lrc)) return null;
        var offset = TimeSpan.Zero;
        var lines = new List<LyricLine>();
        foreach (var raw in lrc.Split('\n'))
        {
            var line = raw.Trim().TrimStart('\uFEFF');
            var tag = Regex.Match(line, @"^\[offset:\s*([+-]?\d+)\s*\]$", RegexOptions.IgnoreCase);
            if (tag.Success) { if (int.TryParse(tag.Groups[1].Value, CultureInfo.InvariantCulture, out var ms)) offset = TimeSpan.FromMilliseconds(ms); continue; }
            var stamps = Regex.Match(line, @"^(\s*\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\])+");
            if (!stamps.Success) continue;
            // Wortgenaue Stempel der erweiterten Form (<00:12.34>) werden nicht angezeigt.
            var text = Regex.Replace(line[stamps.Length..], @"<\d{1,3}:\d{1,2}(?:[.:]\d{1,3})?>", "").Trim();
            text = Regex.Replace(text, @"\s{2,}", " ");
            for (var i = 0; i < stamps.Groups[2].Captures.Count; i++)
            {
                var capture = Regex.Match(stamps.Groups[1].Captures[i].Value, @"\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]");
                var fraction = capture.Groups[3].Value;
                var ms = fraction.Length == 0 ? 0 : int.Parse(fraction.PadRight(3, '0')[..3], CultureInfo.InvariantCulture);
                lines.Add(new(TimeSpan.FromMinutes(int.Parse(capture.Groups[1].Value)) + TimeSpan.FromSeconds(int.Parse(capture.Groups[2].Value)) + TimeSpan.FromMilliseconds(ms), text));
            }
        }
        // Positiver Versatz bedeutet laut Format: Zeilen früher zeigen.
        var sorted = lines.Select(l => l with { Time = l.Time - offset < TimeSpan.Zero ? TimeSpan.Zero : l.Time - offset }).OrderBy(l => l.Time).ToList();
        while (sorted.Count > 0 && sorted[^1].Text.Length == 0 && sorted.Count > 1 && sorted[^2].Text.Length == 0) sorted.RemoveAt(sorted.Count - 1);
        // Manche Quellen versehen reinen Text mit lauter Nullstempeln. Das ist nicht synchronisiert.
        if (sorted.Count(l => l.Text.Length > 0) < 2 || sorted.Select(l => l.Time).Distinct().Count() < 2) return null;
        return new(sorted) { Source = source };
    }

    /// <summary>Index der aktuellen Zeile, -1 vor der ersten.</summary>
    public int IndexAt(TimeSpan position)
    {
        int low = 0, high = Lines.Count - 1, found = -1;
        while (low <= high)
        {
            var mid = (low + high) / 2;
            if (Lines[mid].Time <= position) { found = mid; low = mid + 1; } else high = mid - 1;
        }
        return found;
    }

    /// <summary>Wartezeit bis zur nächsten Zeile oder null, wenn keine mehr kommt.</summary>
    public TimeSpan? UntilNext(TimeSpan position)
    {
        var next = IndexAt(position) + 1;
        return next < Lines.Count ? Lines[next].Time - position : null;
    }
}

/// <summary>Liest Antworten der offenen Datenbank lrclib.net.</summary>
public static class LrcLib
{
    public static Uri GetUri(TrackKey t) => new("https://lrclib.net/api/get?" + Query(t, exact: true));
    public static Uri SearchUri(TrackKey t) => new("https://lrclib.net/api/search?" + Query(t, exact: false));

    private static string Query(TrackKey t, bool exact)
    {
        var parts = new List<string> { "track_name=" + Uri.EscapeDataString(TrackKey.Clean(t.Title)), "artist_name=" + Uri.EscapeDataString(t.Artist) };
        if (exact && t.Album.Length > 0) parts.Add("album_name=" + Uri.EscapeDataString(t.Album));
        if (exact && t.Duration > TimeSpan.Zero) parts.Add("duration=" + (int)Math.Round(t.Duration.TotalSeconds));
        return string.Join('&', parts);
    }

    public sealed record Answer(string? Synced, bool HasPlain, bool Instrumental);

    public static Answer ParseOne(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return Read(doc.RootElement);
    }

    /// <summary>Nimmt aus einer Trefferliste nur ein Ergebnis, dessen Länge höchstens drei Sekunden abweicht. Sonst liefe der Text versetzt.</summary>
    public static Answer? ParseSearch(string json, TrackKey track)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        var hits = doc.RootElement.EnumerateArray()
            .Where(e => TrackKey.Normalize(Text(e, "trackName")) == TrackKey.Normalize(TrackKey.Clean(track.Title)))
            .Select(e => (Answer: Read(e), Off: Math.Abs((e.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : 0) - track.Duration.TotalSeconds)))
            .Where(h => track.Duration <= TimeSpan.Zero || h.Off <= 3).OrderBy(h => h.Off).ToList();
        return hits.Select(h => h.Answer).FirstOrDefault(a => a.Synced is not null) ?? hits.Select(h => h.Answer).FirstOrDefault();
    }

    private static string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    private static Answer Read(JsonElement e) => new(Text(e, "syncedLyrics") is { Length: > 0 } s ? s : null, Text(e, "plainLyrics").Length > 0,
        e.TryGetProperty("instrumental", out var i) && i.ValueKind == JsonValueKind.True);
}

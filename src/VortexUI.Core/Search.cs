using System.Globalization;
using System.Text;

namespace VortexUI.Core;

public static class SearchRanker
{
    public static string Fold(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text.ToLowerInvariant().Replace("ß", "ss").Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) builder.Append(c);
        return builder.ToString();
    }

    /// <summary>0 = kein Treffer. Höher ist besser: exakt, Anfang, Wortanfang, Initialen, enthalten, Buchstabenfolge.</summary>
    public static int Score(string query, string candidate)
    {
        var q = Fold(query.Trim());
        var c = Fold(candidate);
        if (q.Length == 0 || c.Length == 0) return 0;
        if (c == q) return 1000;
        if (c.StartsWith(q, StringComparison.Ordinal)) return 900 - Math.Min(100, c.Length - q.Length);

        var words = c.Split([' ', '-', '_', '.', '(', ')', '&', '/'], StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i++)
            if (words[i].StartsWith(q, StringComparison.Ordinal)) return 750 - Math.Min(100, i * 10 + c.Length / 4);

        if (q.Length > 1 && string.Concat(words.Select(w => w[0])).StartsWith(q, StringComparison.Ordinal)) return 620;
        var at = c.IndexOf(q, StringComparison.Ordinal);
        if (at >= 0) return 500 - Math.Min(100, at);

        var parts = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 1 && parts.All(p => c.Contains(p, StringComparison.Ordinal))) return 450;
        return q.Length >= 3 && IsSubsequence(q, c) ? Math.Max(1, 200 - c.Length) : 0;
    }

    private static readonly string[] TechnicalFolders = ["node_modules", "bin", "obj", "cache", "temp", "tmp", "imported", "__pycache__", "appdata", "programdata"];
    private static readonly HashSet<string> TechnicalExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".md5", ".import", ".meta", ".cache", ".tmp", ".lock", ".pdb", ".map", ".log", ".dll", ".sys", ".etl", ".dat", ".idx", ".pack", ".manifest", ".mui", ".cat", ".sample", ".pyc", ".o", ".ini" };

    /// <summary>Bewertet Dateien: guter Name nach oben, Zwischenprodukte und versteckte Projektordner nach unten.</summary>
    public static int ScoreFile(string query, string name, string path, bool isFolder)
    {
        var score = Math.Max(Score(query, name), Score(query, Path.GetFileNameWithoutExtension(name)));
        if (score == 0) return 0;
        if (isFolder) score += 40;
        else if (TechnicalExtensions.Contains(Path.GetExtension(name))) score -= 350;
        var folders = (Path.GetDirectoryName(path) ?? "").Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (folders.Any(f => f[0] == '.' || TechnicalFolders.Contains(f, StringComparer.OrdinalIgnoreCase))) score -= 350;
        return Math.Max(0, score - folders.Length * 4);
    }

    private static bool IsSubsequence(string query, string text)
    {
        var i = 0;
        var last = -1;
        for (var j = 0; j < text.Length && i < query.Length; j++)
        {
            if (text[j] != query[i]) continue;
            if (last >= 0 && j - last > 4) return false; // Weit verstreute Buchstaben sind Zufallstreffer.
            last = j;
            i++;
        }
        return i == query.Length;
    }
}

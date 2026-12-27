using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace VortexUI.Core;

/// <summary>Knoten einer Valve-KeyValues-Datei (.vdf, .acf). Namen werden ohne Rücksicht auf Groß- und Kleinschreibung gesucht.</summary>
public sealed class VdfNode(string name)
{
    public string Name => name;
    public string? Value { get; set; }
    public List<VdfNode> Children { get; } = [];

    public VdfNode? this[string key] => Children.FirstOrDefault(c => c.Name.Equals(key, StringComparison.OrdinalIgnoreCase));
    public VdfNode? Find(params string[] path) { VdfNode? node = this; foreach (var key in path) node = node?[key]; return node; }
    public string Text(string key) => this[key]?.Value ?? "";
    public long Number(string key) => long.TryParse(Text(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;
}

public static class Vdf
{
    public static VdfNode Parse(string text)
    {
        var root = new VdfNode("");
        var stack = new Stack<VdfNode>([root]);
        string? key = null;
        for (var i = 0; i < text.Length;)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/') { while (i < text.Length && text[i] != '\n') i++; continue; }
            if (c == '{')
            {
                var node = new VdfNode(key ?? "");
                stack.Peek().Children.Add(node);
                stack.Push(node);
                key = null; i++;
                if (stack.Count > 64) throw new FormatException("VDF zu tief verschachtelt");
                continue;
            }
            if (c == '}') { if (stack.Count > 1) stack.Pop(); key = null; i++; continue; }
            var token = new StringBuilder();
            if (c == '"')
            {
                for (i++; i < text.Length && text[i] != '"'; i++)
                {
                    if (text[i] == '\\' && i + 1 < text.Length) { i++; token.Append(text[i] switch { 'n' => '\n', 't' => '\t', var o => o }); }
                    else token.Append(text[i]);
                }
                i++;
            }
            else for (; i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] is not ('{' or '}' or '"'); i++) token.Append(text[i]);
            if (key is null) key = token.ToString();
            else { stack.Peek().Children.Add(new VdfNode(key) { Value = token.ToString() }); key = null; }
        }
        return root;
    }

    /// <summary>Binäre Fassung. Mit <paramref name="names"/> stehen statt der Schlüsselnamen Nummern in der Datei.</summary>
    public static VdfNode ParseBinary(ReadOnlySpan<byte> data, IReadOnlyList<string>? names = null)
    {
        var root = new VdfNode("");
        var stack = new Stack<VdfNode>([root]);
        var at = 0;
        while (at < data.Length)
        {
            var type = data[at++];
            if (type is 0x08 or 0x0B) { if (stack.Count == 1) break; stack.Pop(); continue; }
            string key;
            if (names is null) key = Text(data, ref at);
            else
            {
                var index = BitConverter.ToInt32(data.Slice(at, 4)); at += 4;
                key = index >= 0 && index < names.Count ? names[index] : "?" + index;
            }
            var node = new VdfNode(key);
            stack.Peek().Children.Add(node);
            switch (type)
            {
                case 0x00: stack.Push(node); if (stack.Count > 64) throw new FormatException("VDF zu tief verschachtelt"); break;
                case 0x01: node.Value = Text(data, ref at); break;
                case 0x02 or 0x04 or 0x06: node.Value = BitConverter.ToInt32(data.Slice(at, 4)).ToString(CultureInfo.InvariantCulture); at += 4; break;
                case 0x03: node.Value = BitConverter.ToSingle(data.Slice(at, 4)).ToString(CultureInfo.InvariantCulture); at += 4; break;
                case 0x07: node.Value = BitConverter.ToUInt64(data.Slice(at, 8)).ToString(CultureInfo.InvariantCulture); at += 8; break;
                case 0x0A: node.Value = BitConverter.ToInt64(data.Slice(at, 8)).ToString(CultureInfo.InvariantCulture); at += 8; break;
                default: throw new FormatException($"Unbekannter VDF-Typ {type:X2} bei {at - 1}");
            }
        }
        return root;
    }

    private static string Text(ReadOnlySpan<byte> data, ref int at)
    {
        var length = data[at..].IndexOf((byte)0);
        if (length < 0) throw new FormatException("VDF-Text ohne Ende");
        var text = Encoding.UTF8.GetString(data.Slice(at, length));
        at += length + 1;
        return text;
    }
}

public sealed record SteamAccount(string SteamId, string PersonaName, bool MostRecent, DateTime LastLogin)
{
    /// <summary>Nummer des Ordners unter userdata.</summary>
    public string AccountId => (ulong.Parse(SteamId, CultureInfo.InvariantCulture) & 0xFFFFFFFF).ToString(CultureInfo.InvariantCulture);
}

public sealed record SteamAchievements(int Unlocked, int Total)
{
    public double Share => Total == 0 ? 0 : (double)Unlocked / Total;
}

public sealed record SteamGame(uint AppId, string Name)
{
    public bool Installed { get; init; }
    public long SizeOnDisk { get; init; }
    public TimeSpan Playtime { get; init; }
    public TimeSpan Playtime2Weeks { get; init; }
    public DateTime? LastPlayed { get; init; }
    public SteamAchievements? Achievements { get; init; }
}

/// <summary>Auswertung der Steam-Dateien, getrennt vom Dateizugriff. Gelesen werden nur Spieldaten, nie Anmeldedaten.</summary>
public static class SteamFiles
{
    /// <summary>Laufzeitpakete, Server und Werkzeuge ohne eigenes Spiel.</summary>
    private static readonly HashSet<uint> Tools = [7, 218, 228980, 1070560, 1391110, 1493710, 1628350, 1826330, 2180100, 2805730, 3658110, 480, 90, 205, 211, 215, 310, 575, 629, 760, 764, 765, 766, 767];
    public static bool IsTool(uint appId) => Tools.Contains(appId);

    public static List<SteamAccount> Accounts(string loginUsers) => [.. (Vdf.Parse(loginUsers)["users"]?.Children ?? [])
        .Where(u => ulong.TryParse(u.Name, out _))
        .Select(u => new SteamAccount(u.Name, u.Text("PersonaName"), u.Text("MostRecent") == "1" || u.Text("AutoLogin") == "1", Unix(u.Number("Timestamp")) ?? DateTime.MinValue))
        .OrderByDescending(u => u.MostRecent).ThenByDescending(u => u.LastLogin)];

    public static List<string> LibraryFolders(string libraryFolders) => [.. (Vdf.Parse(libraryFolders)["libraryfolders"]?.Children ?? []).Select(f => f.Value ?? f.Text("path")).Where(p => p.Length > 3)];

    public static SteamGame? Manifest(string acf)
    {
        var state = Vdf.Parse(acf)["AppState"];
        if (state is null || !uint.TryParse(state.Text("appid"), out var id)) return null;
        // Bit 4 = vollständig installiert.
        return new(id, state.Text("name")) { Installed = (state.Number("StateFlags") & 4) != 0, SizeOnDisk = state.Number("SizeOnDisk"), LastPlayed = Unix(state.Number("LastPlayed")) };
    }

    public static Dictionary<uint, SteamGame> Playtimes(string localConfig)
    {
        var result = new Dictionary<uint, SteamGame>();
        foreach (var app in Vdf.Parse(localConfig).Children.FirstOrDefault()?.Find("Software", "Valve", "Steam", "Apps")?.Children ?? [])
        {
            if (!uint.TryParse(app.Name, out var id) || app["Playtime"] is null && app["LastPlayed"] is null) continue;
            result[id] = new(id, "") { Playtime = TimeSpan.FromMinutes(app.Number("Playtime")), Playtime2Weeks = TimeSpan.FromMinutes(app.Number("Playtime2wks")), LastPlayed = Unix(app.Number("LastPlayed")) };
        }
        return result;
    }

    private static DateTime? Unix(long seconds) => seconds is > 86_400 and < 4_102_444_800 ? DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime : null;

    /// <summary>
    /// Liest Namen aus appcache/appinfo/appinfo_XX.vdf. Aufbau: Kopf (44 Byte), Verzeichnis, Namenstabelle, Daten.
    /// Das Format ist nicht dokumentiert. Passt etwas nicht, fehlt nur der Name.
    /// </summary>
    public static Dictionary<uint, (string Name, string Type)> AppNames(byte[] file)
    {
        var result = new Dictionary<uint, (string, string)>();
        if (file.Length < 44 || BitConverter.ToUInt32(file, 0) != 0x0756442A) return result;
        int count = BitConverter.ToInt32(file, 0x10), record = BitConverter.ToInt32(file, 0x14), tableSize = BitConverter.ToInt32(file, 0x1C);
        if (count is < 0 or > 100_000 || record is < 12 or > 1024 || tableSize < 0 || 44L + (long)count * record + tableSize > file.Length) return result;
        var tableAt = 44 + count * record;
        var names = Encoding.UTF8.GetString(file, tableAt, tableSize).Split('\0');
        var data = tableAt + tableSize;
        for (var i = 0; i < count; i++)
        {
            var at = 44 + i * record;
            uint id = BitConverter.ToUInt32(file, at), offset = BitConverter.ToUInt32(file, at + 4), size = BitConverter.ToUInt32(file, at + 8);
            if (size <= 20 || data + (long)offset + size > file.Length) continue;
            try
            {
                var common = Vdf.ParseBinary(file.AsSpan(data + (int)offset + 20, (int)size - 20), names)["appinfo"]?["common"];
                if (common?.Text("name") is { Length: > 0 } name) result[id] = (name, common.Text("type").ToLowerInvariant());
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or IndexOutOfRangeException) { }
        }
        return result;
    }

    /// <summary>
    /// Zählt Erfolge aus der lokalen Statistik. Im Schema steht je Statistik vom Typ "ACHIEVEMENTS" eine Bitliste,
    /// in der Nutzerdatei die Zahl mit den gesetzten Bits.
    /// </summary>
    public static SteamAchievements? Achievements(byte[] schema, byte[] user)
    {
        var stats = Vdf.ParseBinary(schema).Children.FirstOrDefault()?["stats"];
        var cache = Vdf.ParseBinary(user)["cache"];
        if (stats is null) return null;
        int total = 0, unlocked = 0;
        foreach (var stat in stats.Children)
        {
            if (stat["bits"] is not { } bits) continue;
            var valid = 0u;
            foreach (var bit in bits.Children) if (int.TryParse(bit.Name, out var n) && n is >= 0 and < 32) { valid |= 1u << n; total++; }
            unlocked += BitOperations.PopCount(unchecked((uint)(cache?[stat.Name]?.Number("data") ?? 0)) & valid);
        }
        return total == 0 ? null : new(unlocked, total);
    }

    public static Dictionary<uint, SteamAchievements> AchievementProgress(string json)
    {
        var result = new Dictionary<uint, SteamAchievements>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("mapCache", out var map) || map.ValueKind != JsonValueKind.Array) return result;
        foreach (var pair in map.EnumerateArray())
        {
            if (pair.ValueKind != JsonValueKind.Array || pair.GetArrayLength() < 2) continue;
            var entry = pair[1];
            int Get(string name) => entry.TryGetProperty(name, out var v) && v.TryGetInt32(out var n) ? n : 0;
            if (Get("appid") > 0 && Get("total") > 0) result[(uint)Get("appid")] = new(Get("unlocked"), Get("total"));
        }
        return result;
    }
}

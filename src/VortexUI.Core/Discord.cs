using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace VortexUI.Core;

/// <summary>Rahmen der lokalen Discord-Schnittstelle: Art und Länge als 32-Bit-Zahlen, danach JSON.</summary>
public static class DiscordFrame
{
    public const int Handshake = 0, Message = 1, Close = 2, Ping = 3, Pong = 4;
    public const int HeaderSize = 8, MaxLength = 8 << 20;

    public static byte[] Encode(int kind, ReadOnlySpan<byte> json)
    {
        var frame = new byte[HeaderSize + json.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, kind);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4), json.Length);
        json.CopyTo(frame.AsSpan(HeaderSize));
        return frame;
    }

    public static (int Kind, int Length) ReadHeader(ReadOnlySpan<byte> header)
    {
        var length = BinaryPrimitives.ReadInt32LittleEndian(header[4..]);
        if (length is < 0 or > MaxLength) throw new InvalidDataException("Unplausible Länge in der Antwort von Discord.");
        return (BinaryPrimitives.ReadInt32LittleEndian(header), length);
    }
}

/// <summary>Anmeldung ohne geheimen Schlüssel im Programm (PKCE): Nur wer den Prüfwert erzeugt hat, kann den Code einlösen.</summary>
public static class Pkce
{
    public static string CreateVerifier() => Encode(RandomNumberGenerator.GetBytes(48));
    public static string Challenge(string verifier) => Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
    private static string Encode(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>Wird nur verschlüsselt abgelegt (Windows-Datenschutz, an das Benutzerkonto gebunden).</summary>
public sealed class DiscordTokens
{
    public string ClientId { get; set; } = "";
    public string Access { get; set; } = "";
    public string Refresh { get; set; } = "";
    public DateTime ExpiresUtc { get; set; }

    public bool NeedsRefresh(DateTime nowUtc) => nowUtc >= ExpiresUtc - TimeSpan.FromDays(1);

    public static DiscordTokens Parse(string json, string clientId, DateTime nowUtc)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var access = root.Text("access_token");
        if (access.Length == 0) throw new InvalidDataException("Discord hat keinen Zugang geliefert.");
        return new DiscordTokens { ClientId = clientId, Access = access, Refresh = root.Text("refresh_token"), ExpiresUtc = nowUtc.AddSeconds(root.Number("expires_in", 604800)) };
    }
}

/// <param name="MutedByMe">Nur bei dir stumm, die anderen hören die Person weiter.</param>
public sealed record DiscordPerson(string Id, string Name, string Avatar, bool Muted, bool Deafened, bool MutedByMe, double Volume)
{
    /// <summary>Adresse des Profilbilds oder null. Kennung und Prüfsumme kommen von außen und dürfen nichts anderes in die Adresse schreiben.</summary>
    public string? AvatarUrl => Avatar.Length is > 0 and < 80 && Avatar.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') && IsId(Id) ? $"https://cdn.discordapp.com/avatars/{Id}/{Avatar}.png?size=64" : null;

    public static bool IsId(string id) => id.Length is > 0 and <= 20 && id.All(char.IsAsciiDigit);

    public static DiscordPerson? Parse(JsonElement e)
    {
        if (!e.Child("user", out var user) || user.Text("id") is not { Length: > 0 } id) return null;
        e.Child("voice_state", out var state);
        var name = e.Text("nick") is { Length: > 0 } nick ? nick : user.Text("global_name") is { Length: > 0 } global ? global : user.Text("username");
        return new DiscordPerson(id, name.Length > 0 ? name : "Unbekannt", user.Text("avatar"), state.Flag("mute") || state.Flag("self_mute") || state.Flag("suppress"), state.Flag("deaf") || state.Flag("self_deaf"), e.Flag("mute"), e.Number("volume", 100));
    }
}

public sealed record DiscordCall(string ChannelId, string Name, int Type, string GuildId, IReadOnlyList<DiscordPerson> People)
{
    public const int Direct = 1, Voice = 2, Group = 3, Stage = 13;

    /// <summary>Ergebnis von GET_SELECTED_VOICE_CHANNEL. Kein Kanal heißt: gerade kein Anruf.</summary>
    public static DiscordCall? Parse(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object || e.Text("id") is not { Length: > 0 } id) return null;
        var people = e.Child("voice_states", out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().Select(DiscordPerson.Parse).OfType<DiscordPerson>().DistinctBy(p => p.Id).ToList() : [];
        return new DiscordCall(id, e.Text("name"), (int)e.Number("type", Voice), e.Text("guild_id"), people);
    }

    public DiscordCall With(DiscordPerson person)
    {
        var people = People.ToList();
        var index = people.FindIndex(p => p.Id == person.Id);
        if (index < 0) people.Add(person); else people[index] = person;
        return this with { People = people };
    }

    public DiscordCall Without(string id) => this with { People = [.. People.Where(p => p.Id != id)] };

    /// <summary>Kanalname oder, bei privaten Anrufen ohne Namen, die Gesprächspartner.</summary>
    public string Title(string me)
    {
        if (Name.Length > 0 && Type != Direct) return Name;
        var others = People.Where(p => p.Id != me).Select(p => p.Name).ToList();
        return others.Count == 0 ? Name.Length > 0 ? Name : "Anruf" : others.Count <= 3 ? string.Join(", ", others) : $"{string.Join(", ", others.Take(2))} und {others.Count - 2} weitere";
    }
}

/// <summary>Eigenes Mikrofon und eigener Ton in Discord.</summary>
public sealed record DiscordVoice(bool Mute, bool Deaf)
{
    public static DiscordVoice Parse(JsonElement e) => new(e.Flag("mute"), e.Flag("deaf"));
}

/// <summary>Nachsichtiges Lesen: Fehlende oder andersartige Felder ergeben den Vorgabewert statt eines Absturzes.</summary>
public static class JsonReading
{
    public static bool Child(this JsonElement e, string name, out JsonElement child)
    {
        child = default;
        return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out child);
    }

    public static string Text(this JsonElement e, string name) => e.Child(name, out var v) ? v.ValueKind switch { JsonValueKind.String => v.GetString()!, JsonValueKind.Number => v.GetRawText(), _ => "" } : "";
    public static bool Flag(this JsonElement e, string name) => e.Child(name, out var v) && v.ValueKind == JsonValueKind.True;
    public static double Number(this JsonElement e, string name, double fallback = 0) => e.Child(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? d : fallback;
}

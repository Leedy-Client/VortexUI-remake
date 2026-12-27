using System.Text.Json;

/// <summary>Prüfungen für das Lesen der Discord-Schnittstelle. Die Beispiele folgen der offiziellen Dokumentation.</summary>
internal static class DiscordTests
{
    private static void Is<T>(T expected, T actual, string what = "Wert")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"{what}: erwartet {expected}, war {actual}");
    }

    private static void True(bool condition, string what) { if (!condition) throw new Exception(what); }
    private static JsonElement Json(string text) { using var d = JsonDocument.Parse(text); return d.RootElement.Clone(); }

    private const string Channel = """
        {"id":"199737254929760257","name":"General","type":2,"bitrate":64000,"guild_id":"199737254929760256","voice_states":[
          {"voice_state":{"mute":false,"deaf":false,"self_mute":false,"self_deaf":false,"suppress":false},"user":{"id":"190320984123768832","username":"test 2","avatar":"b004ec1740a63ca06ae2e14c5cee11f3","bot":false},"nick":"test user 2","mute":false,"volume":110},
          {"voice_state":{"mute":false,"deaf":false,"self_mute":true,"self_deaf":true,"suppress":false},"user":{"id":"2","username":"zwei","avatar":null},"mute":true,"volume":100}]}
        """;

    public static void Run(Action<string, Action> test, string folder)
    {
        Console.WriteLine("Discord");
        test("Rahmen: Art und Länge stehen vor dem Inhalt", () =>
        {
            var frame = DiscordFrame.Encode(DiscordFrame.Message, "{\"ä\":1}"u8);
            Is((1, 8), DiscordFrame.ReadHeader(frame), "Kopf");
            Is(16, frame.Length, "Länge");
        });
        test("Rahmen: unsinnige Längen werden abgelehnt", () =>
        {
            foreach (var length in new[] { -1, int.MaxValue })
            {
                var header = new byte[8];
                BitConverter.TryWriteBytes(header.AsSpan(4), length);
                try { DiscordFrame.ReadHeader(header); } catch (InvalidDataException) { continue; }
                throw new Exception($"Länge {length} wurde angenommen");
            }
        });
        test("PKCE entspricht dem Beispiel aus RFC 7636", () =>
        {
            Is("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", Pkce.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));
            var verifier = Pkce.CreateVerifier();
            True(verifier.Length is >= 43 and <= 128 && verifier.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'), "Zeichen oder Länge passen nicht: " + verifier.Length);
            True(verifier != Pkce.CreateVerifier(), "Prüfwert wiederholt sich");
        });
        test("Anruf wird vollständig gelesen", () =>
        {
            var call = DiscordCall.Parse(Json(Channel))!;
            Is(2, call.People.Count, "Personen");
            var (a, b) = (call.People[0], call.People[1]);
            Is(("test user 2", 110.0, false, false), (a.Name, a.Volume, a.Muted, a.Deafened), "erste Person");
            Is(("zwei", true, true, true), (b.Name, b.Muted, b.Deafened, b.MutedByMe), "zweite Person");
            Is("https://cdn.discordapp.com/avatars/190320984123768832/b004ec1740a63ca06ae2e14c5cee11f3.png?size=64", a.AvatarUrl);
            Is(null, b.AvatarUrl, "ohne Bild");
        });
        test("Kein Kanal bedeutet kein Anruf", () => { foreach (var text in new[] { "null", "{}", "[]", "7" }) Is(null, DiscordCall.Parse(Json(text)), text); });
        test("Kaputte Daten führen nicht zum Absturz", () =>
        {
            Is(null, DiscordPerson.Parse(Json("""{"user":7,"voice_state":"x"}""")));
            Is(0, DiscordCall.Parse(Json("""{"id":"1","voice_states":[1,null,{"user":{}}]}"""))!.People.Count);
            Is(new DiscordVoice(false, false), DiscordVoice.Parse(Json("""{"mute":"ja","deaf":3}""")));
        });
        test("Bildadresse lässt sich nicht umlenken", () =>
        {
            Is(null, new DiscordPerson("1/../2", "x", "abc", false, false, false, 100).AvatarUrl);
            Is(null, new DiscordPerson("1", "x", "a/../../evil?x=", false, false, false, 100).AvatarUrl);
        });
        test("Titel: Kanalname, sonst die Gesprächspartner", () =>
        {
            static DiscordPerson P(string id) => new(id, "P" + id, "", false, false, false, 100);
            Is("Runde", new DiscordCall("1", "Runde", DiscordCall.Voice, "9", [P("1")]).Title("1"));
            Is("P2", new DiscordCall("1", "", DiscordCall.Direct, "", [P("1"), P("2")]).Title("1"));
            Is("P2, P3 und 2 weitere", new DiscordCall("1", "", DiscordCall.Group, "", [P("1"), P("2"), P("3"), P("4"), P("5")]).Title("1"));
            Is("Anruf", new DiscordCall("1", "", DiscordCall.Direct, "", [P("1")]).Title("1"));
        });
        test("Kommen, Ändern und Gehen", () =>
        {
            var call = DiscordCall.Parse(Json(Channel))!;
            call = call.With(call.People[0] with { Muted = true });
            Is(2, call.People.Count, "Ändern legt niemanden neu an");
            True(call.People[0].Muted, "Änderung fehlt");
            Is(1, call.Without("2").People.Count, "Gehen");
        });
        test("Zugang: rechtzeitig erneuern", () =>
        {
            var now = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var tokens = DiscordTokens.Parse("""{"access_token":"a","refresh_token":"r","expires_in":604800}""", "5", now);
            True(!tokens.NeedsRefresh(now.AddDays(5)) && tokens.NeedsRefresh(now.AddDays(6.5)), "Zeitpunkt");
            try { DiscordTokens.Parse("""{"error":"x"}""", "5", now); } catch (InvalidDataException) { return; }
            throw new Exception("Antwort ohne Zugang wurde angenommen");
        });
    }
}

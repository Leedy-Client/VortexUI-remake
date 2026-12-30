/// <summary>Prüfungen für die Nutzerzahlen: nichts ohne Zustimmung, höchstens einmal am Tag und nie mehr als zugesagt.</summary>
internal static class UsageTests
{
    private static void Is<T>(T expected, T actual, string what = "Wert")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"{what}: erwartet {expected}, war {actual}");
    }

    private static void True(bool condition, string what) { if (!condition) throw new Exception(what); }

    public static void Run(Action<string, Action> test, string folder)
    {
        Console.WriteLine("Nutzerzahlen");
        var day = new DateOnly(2026, 12, 30);
        static string? Report(UsageState state, DateOnly today) => state.Report(today, "0.9.4", "windows");
        test("Ohne Zustimmung gibt es keine Meldung", () =>
        {
            Is(null, Report(new UsageState(), day), "nicht gefragt");
            Is(null, Report(new UsageState { Allowed = false }, day), "abgelehnt");
            Is(null, Report(new UsageState { Allowed = false, LastReport = day.AddDays(-40) }, day), "widerrufen");
        });
        test("Eine Meldung enthält genau die fünf zugesagten Angaben", () =>
        {
            Is("""{"programm":"vortexui","version":"0.9.4","system":"windows","neu":true,"monat":true}""", Report(new UsageState { Allowed = true }, day));
            Is("""{"programm":"vortexui","version":"1.0.0","system":"mac","neu":false,"monat":false}""", new UsageState { Allowed = true, LastReport = day.AddDays(-1) }.Report(day, "1.0.0", "mac"));
        });
        test("Höchstens eine Meldung am Tag", () =>
        {
            var state = new UsageState { Allowed = true, LastReport = day };
            Is(null, Report(state, day), "am selben Tag");
            True(Report(state, day.AddDays(1)) is not null, "am nächsten Tag");
        });
        test("Der erste Tag im Monat zählt auch über den Jahreswechsel", () =>
        {
            foreach (var (last, today, first) in new[] { (day, day.AddDays(1), false), (day, day.AddDays(2), true), (new DateOnly(2025, 12, 30), day, true) })
                True(Report(new UsageState { Allowed = true, LastReport = last }, today)!.Contains($"\"neu\":false,\"monat\":{(first ? "true" : "false")}"), $"{last} bis {today}");
        });
        test("Zeitzonen und eine verstellte Uhr", () =>
        {
            // Wer nach Westen reist, erlebt denselben Tag zweimal. Eine Uhr, die einmal weit vorging, darf VortexUI nicht jahrelang verstummen lassen.
            Is(null, Report(new UsageState { Allowed = true, LastReport = day.AddDays(1) }, day), "ein Tag zurück");
            True(Report(new UsageState { Allowed = true, LastReport = day.AddYears(4) }, day) is not null, "Uhr ging vier Jahre vor");
        });
        test("Die Vorschau meldet nichts, Prüfungen nur an den eigenen Rechner", () =>
        {
            Is("https://vortextools.de/api/ping", UsageState.Address(false, null)?.ToString());
            Is(null, UsageState.Address(true, null), "Vorschau");
            Is("http://127.0.0.1:8080/api/ping", UsageState.Address(true, "http://127.0.0.1:8080/api/ping")?.ToString());
            foreach (var other in new[] { "https://example.org/api/ping", "http://192.168.0.2/", "unsinn", "" })
            {
                Is("https://vortextools.de/api/ping", UsageState.Address(false, other)?.ToString(), other);
                Is(null, UsageState.Address(true, other), "Vorschau mit " + other);
            }
        });
        test("Antwort und Tag überstehen Neustart, Zurücksetzen und eine Rückkehr zu alten Einstellungen", () =>
        {
            Is(null, UsageState.Load().Allowed, "vor der Frage");
            using (var service = new SettingsService()) { service.SaveSoon(); service.Flush(); }
            var point = RestorePoint.Create("0.9.3", "Test");
            new UsageState { Allowed = true, LastReport = day }.Save();
            using (var service = new SettingsService()) service.ResetSettings();
            True(RestorePoint.Restore(point.Folder), "nicht eingespielt");
            var state = UsageState.Load();
            Is(true, state.Allowed); Is(day, state.LastReport);
        });
        test("Ein Widerruf gilt auch, wenn die Datei verloren geht", () =>
        {
            new UsageState { Allowed = true }.Save();
            new UsageState { Allowed = true, LastReport = day }.Save();
            new UsageState { Allowed = false, LastReport = day }.Save();
            Is(false, UsageState.Load().Allowed, "gespeichert");
            File.Delete(VortexPaths.Usage);
            Is(null, UsageState.Load().Allowed, "alte Zustimmung aus einer Sicherung");
        });
        test("Ein Import bringt keine Zustimmung mit", () =>
        {
            var other = Path.Combine(folder, "anderes-vortexui");
            Directory.CreateDirectory(other);
            File.WriteAllText(Path.Combine(other, "settings.json"), "{}");
            File.WriteAllText(Path.Combine(other, Path.GetFileName(VortexPaths.Usage)), """{"Allowed":true}""");
            True(RestorePoint.Restore(RestorePoint.Import(other).Folder), "nicht eingespielt");
            Is(null, UsageState.Load().Allowed);
        });
        test("Eine schreibgeschützte Datei stört den Betrieb nicht", () =>
        {
            Directory.CreateDirectory(VortexPaths.Usage); // Steht an dieser Stelle ein Ordner, lässt sich nichts speichern.
            try { new UsageState { Allowed = true }.Save(); Is(null, UsageState.Load().Allowed); }
            finally { Directory.Delete(VortexPaths.Usage); }
        });
    }
}

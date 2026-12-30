using System.Security.Cryptography;
using System.Text;

/// <summary>Prüfungen für Leistensymbol und Update-System.</summary>
internal static class UpdateTests
{
    private static void Is<T>(T expected, T actual, string what = "Wert")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"{what}: erwartet {expected}, war {actual}");
    }

    private static void True(bool condition, string what) { if (!condition) throw new Exception(what); }

    private static string Refused(Action action)
    {
        try { action(); }
        catch (UpdateException ex) { return ex.Message; }
        throw new Exception("wurde angenommen");
    }

    private static Release Make(string version) => new()
    {
        Version = version, Date = new DateTime(2026, 12, 27), Title = "Probe",
        Files = [new ReleaseFile { Kind = "exe", Url = "VortexUI.exe", Size = 5, Sha256 = new string('A', 64) }],
    };

    private static byte[] Feed(params string[] versions) => ReleaseFeed.Serialize(new ReleaseFeed { Issued = DateTime.UtcNow, Releases = [.. versions.Select(Make)] });

    public static void Run(Action<string, Action> test, string folder)
    {
        Console.WriteLine("SVG und Leistensymbol");
        test("Pfade werden eindeutig geschrieben", () =>
        {
            Is("M12,8 a2,2,0,1,0,0,4 a2,2,0,0,0,0.5,0.5 Z", Compact(SvgText.NormalizePath("M12 8a2 2 0 100 4 2 2 0 00.5.5z")));
            Is("M1,2 L3,4 L-5,-6 H7 V0.5", Compact(SvgText.NormalizePath("M1,2 3,4-5-6H7V.5")));
            Is("", SvgText.NormalizePath("12 13"));
        });
        test("SVG-Farben", () =>
        {
            Is((1.0, 1.0, 0.0, 0.0), SvgText.Color("#f00")!.Value);
            Is((0.0, 0.0, 0.0, 1.0), SvgText.Color("#0000FF00")!.Value);
            Is((0.5, 1.0, 0.0, 0.0), SvgText.Color("rgba(255, 0, 0, .5)")!.Value);
            var green = SvgText.Color("hsl(120 100% 50%)")!.Value;
            True(Math.Abs(green.G - 1) < 1e-9 && Math.Abs(green.R) < 1e-9, green.ToString());
            True(SvgText.Color("#12") is null, "ungültig angenommen");
        });
        test("Unsinnige Symbolwerte werden bereinigt", () =>
        {
            var b = new BrandSettings { Icon = "", Scale = 99, Radius = double.NaN, Color = "akzent", PlateColor = "akzent", HoverColor = "javascript:", ActiveColor = "#12AB9f" };
            b.Normalize();
            Is("vortex", b.Icon); Is(0.85, b.Scale); Is("akzent", b.Color); Is("", b.PlateColor); Is("", b.HoverColor); Is("#12AB9f", b.ActiveColor);
            True(double.IsFinite(b.Radius), "Rundung");
            Is("x.svg", new BrandSettings { Icon = "eigen:C:\\fremd\\x.svg" }.OwnFile);
        });

        Console.WriteLine("Updates");
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pem = signer.ExportSubjectPublicKeyInfoPem();
        test("Signierte Liste wird gelesen und richtig sortiert", () =>
        {
            var data = Feed("0.4.1", "0.10.0", "0.3.9");
            Is("0.10.0,0.4.1", string.Join(',', ReleaseFeed.Verify(data, ReleaseFeed.Sign(data, signer), pem).NewerThan(new Version(0, 4, 0)).Select(r => r.Version)));
        });
        test("Fremde, veränderte und unsignierte Listen werden abgelehnt", () =>
        {
            var data = Feed("9.9.9");
            var signature = ReleaseFeed.Sign(data, signer);
            Refused(() => ReleaseFeed.Verify(data, ReleaseFeed.Sign(data, stranger), pem));
            Refused(() => ReleaseFeed.Verify(data, "", pem));
            Refused(() => ReleaseFeed.Verify(data, "kein base64!", pem));
            data[^20] ^= 1;
            Refused(() => ReleaseFeed.Verify(data, signature, pem));
            var other = Encoding.UTF8.GetBytes("""{"Product":"Anderes","Releases":[]}""");
            True(Refused(() => ReleaseFeed.Verify(other, ReleaseFeed.Sign(other, signer), pem)).Contains("anderen Programm"), "anderes Programm");
        });
        test("Unvollständige Einträge fallen heraus", () =>
        {
            var data = Encoding.UTF8.GetBytes("""{"Product":"VortexUI","Format":1,"Releases":[null,{"Version":"abc"},{"Version":"1.0.0","Files":[{"Kind":"exe","Url":"a.exe","Size":3,"Sha256":"kurz"},null],"Changes":null}]}""");
            var feed = ReleaseFeed.Verify(data, ReleaseFeed.Sign(data, signer), pem);
            Is(1, feed.Releases.Count); Is(0, feed.Releases[0].Files.Count); Is(0, feed.Releases[0].Changes.Count);
        });
        test("Quellen: nur verschlüsselt oder Ordner, keine Ausbrüche", () =>
        {
            foreach (var good in new[] { "https://example.org/vortex/", @"C:\Releases", @"\\server\freigabe", "http://localhost:8123/" }) True(UpdatePolicy.IsValidSource(good), good);
            foreach (var bad in new[] { "", "http://example.org/", "ftp://example.org", "example.org", "https://name:pw@example.org/", "file:///C:/x", "javascript:1" }) True(!UpdatePolicy.IsValidSource(bad), "angenommen: " + bad);
            Is("https://example.org/a/b.exe", UpdatePolicy.Resolve("https://example.org/a/", "b.exe"));
            Is("https://example.org/a/b.exe", UpdatePolicy.Resolve("https://example.org/a/vortexui-releases.json", "b.exe"));
            Is(@"C:\R\b.exe", UpdatePolicy.Resolve(@"C:\R", "b.exe"));
            Is("https://cdn.example.org/b.exe", UpdatePolicy.Resolve(@"C:\R", "https://cdn.example.org/b.exe"));
            var up = new string('.', 2);
            foreach (var bad in new[] { up + "/b.exe", up + "\\b.exe", @"C:\Windows\b.exe", "http://example.org/b.exe", @"\\fremd\b.exe", "file:///C:/b.exe" }) Refused(() => UpdatePolicy.Resolve(@"C:\R", bad));
        });
        test("Prüfintervall, Erinnern und Überspringen", () =>
        {
            var now = new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);
            var s = new UpdateSettings();
            var state = new UpdateState();
            True(UpdatePolicy.IsDue(s, now.AddMinutes(-11), now, false) && !UpdatePolicy.IsDue(s, now.AddMinutes(-9), now, false) && UpdatePolicy.IsDue(s, now.AddMinutes(-1), now, true), "laufend ist die Vorgabe");
            s.Live = false;
            True(UpdatePolicy.IsDue(s, default, now, false) && !UpdatePolicy.IsDue(s, now.AddHours(-23), now, true) && UpdatePolicy.IsDue(s, now.AddHours(-25), now, false), "täglich");
            s.Interval = UpdateInterval.EveryStart;
            True(UpdatePolicy.IsDue(s, now.AddMinutes(-1), now, true) && !UpdatePolicy.IsDue(s, now.AddMinutes(-1), now, false), "jeder Start");
            True(UpdatePolicy.IsDue(s, now.AddDays(3), now, false), "Uhr wurde zurückgestellt");
            s.AutoCheck = false;
            True(!UpdatePolicy.IsDue(s, default, now, true), "aus");
            True(UpdatePolicy.ShouldNotify(s, state, "1.0.0", now), "neu");
            state.RemindVersion = "1.0.0"; state.RemindAfterUtc = now.AddHours(1);
            True(!UpdatePolicy.ShouldNotify(s, state, "1.0.0", now) && UpdatePolicy.ShouldNotify(s, state, "1.0.1", now) && UpdatePolicy.ShouldNotify(s, state, "1.0.0", now.AddHours(2)), "später");
            state.Skipped.Add("1.0.1");
            True(!UpdatePolicy.ShouldNotify(s, state, "1.0.1", now), "übersprungen");
            s.Notify = false;
            True(!UpdatePolicy.ShouldNotify(s, state, "2.0.0", now), "stumm");
        });
        test("Original und Remake sperren sich nicht gegenseitig die Release-Liste", () =>
        {
            // Beide benutzen dieselbe Datei, haben aber eigene Listen mit eigenen Daten.
            File.WriteAllText(VortexPaths.UpdateState, """{ "Source": "", "LastIssuedUtc": "2027-01-05T08:00:00Z", "Skipped": ["0.7.1"] }""");
            var state = UpdateState.Load();
            Is(default, state.LastIssuedUtc, "Datum des Originals"); Is("0.7.1", string.Join(',', state.Skipped));
            state.LastIssuedUtc = new DateTime(2027, 2, 1, 0, 0, 0, DateTimeKind.Utc);
            state.Save();
            using (var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(VortexPaths.UpdateState))) True(!json.RootElement.TryGetProperty("LastIssuedUtc", out _), "Das Original hielte dieses Datum für seines");
            Is(state.LastIssuedUtc, UpdateState.Load().LastIssuedUtc, "Eigenes Datum");
            foreach (var file in new[] { VortexPaths.UpdateState, VortexPaths.UpdateState + ".bak" }) File.Delete(file);
        });
        test("Die eingetragene Quelle des Originals zählt nicht als eigene Wahl", () =>
        {
            foreach (var original in new[] { "https://github.com/nomsko111-crypto/VortexUI-Updates/releases/latest/download/", "https://GitHub.com/Nomsko111-Crypto/VortexUI-Updates/releases/latest/download/vortexui-releases.json" })
                Is("", new UpdateState { Source = original }.OwnSource, original);
            foreach (var own in new[] { "", @"C:\Releases", "https://example.org/github.com/nomsko111-crypto/", "https://github.com/zqmv3/VortexUI-remake/releases/latest/download/" })
                Is(own, new UpdateState { Source = own }.OwnSource, own);
        });
        test("Die Seite eines GitHub-Projekts reicht als Quelle", () =>
        {
            const string files = "https://github.com/zqmv3/VortexUI-remake/releases/latest/download/";
            foreach (var page in new[] { files, "https://github.com/zqmv3/VortexUI-remake", "https://github.com/zqmv3/VortexUI-remake/", "https://github.com/zqmv3/VortexUI-remake.git", "https://github.com/zqmv3/VortexUI-remake/releases", "https://github.com/zqmv3/VortexUI-remake/releases/latest/" })
                Is(files, UpdatePolicy.Complete(page), page);
            foreach (var other in new[] { "", @"C:\Releases", "https://example.org/a/b", "https://github.com/zqmv3", "https://github.com/zqmv3/VortexUI-remake/releases/download/v0.9.3/", files + "vortexui-releases.json" })
                Is(other, UpdatePolicy.Complete(other), other);
        });
        test("Ältere Kopien werden unter jedem üblichen Dateinamen erkannt", () =>
        {
            var current = new Version(0, 9, 4);
            foreach (var path in new[] { @"C:\Users\x\VortexUI.exe", @"C:\Users\x\Downloads\VortexUI-0.7.0.exe", @"C:\Users\x\Downloads\VortexUI-0.7.0 (1).exe" })
                Is(new Version(0, 7, 0), UpdatePolicy.OlderCopy(path, "VortexUI", "0.7.0.0", current), path);
            foreach (var (path, product, version) in new[] { (@"C:\VortexGuard.exe", "VortexUI", "0.7.0.0"), (@"C:\VortexUI.exe", "Anderes", "0.7.0.0"), (@"C:\VortexUI.exe", "VortexUI", "0.9.4.0"), (@"C:\VortexUI.exe", "VortexUI", "1.0.0.0"), (@"C:\VortexUI.exe", "VortexUI", "") })
                True(UpdatePolicy.OlderCopy(path, product, version, current) is null, $"angenommen: {path} {product} {version}");
        });
        test("Ein Update-Helfer gilt nur unter seinem Namen als laufend", () =>
        {
            // Nach einem Stromausfall bleibt der Auftrag liegen, und seine Prozessnummer gehört irgendwann einem anderen Programm.
            Directory.CreateDirectory(VortexPaths.Updates);
            JsonStore.Save(VortexPaths.UpdateJob, new UpdateJob { Kind = "exe", HelperPid = Environment.ProcessId });
            True(!UpdateJob.IsRunning(), "Ein fremder Prozess gilt als Helfer");
            var helper = Path.Combine(folder, "VortexGuard.exe");
            File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), helper, overwrite: true);
            using (var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(helper, "-n 30 127.0.0.1") { UseShellExecute = false, RedirectStandardOutput = true })!)
                try
                {
                    JsonStore.Save(VortexPaths.UpdateJob, new UpdateJob { Kind = "exe", HelperPid = process.Id });
                    True(UpdateJob.IsRunning(), "Der laufende Helfer wird nicht erkannt");
                }
                finally { process.Kill(); process.WaitForExit(); }
            True(!UpdateJob.IsRunning(), "Der beendete Helfer gilt als laufend");
            foreach (var file in new[] { VortexPaths.UpdateJob, VortexPaths.UpdateJob + ".bak" }) File.Delete(file);
        });
        test("Alte Update-Einstellungen: Unverändertes wird neu, Gewähltes bleibt", () =>
        {
            VortexSettings Old(string updates)
            {
                File.WriteAllText(VortexPaths.Settings, $$"""{ "SchemaVersion": 3, "Updates": { {{updates}} } }""");
                var settings = JsonStore.Load<VortexSettings>(VortexPaths.Settings);
                settings.Normalize();
                return settings;
            }
            const string untouched = "\"AutoCheck\": true, \"Interval\": \"Daily\", \"AutoDownload\": false, \"AskBeforeInstall\": true, \"Notify\": true";
            var a = Old(untouched).Updates;
            True(a is { Live: true, AutoDownload: true, AskBeforeInstall: true }, "unverändert");
            var b = Old(untouched.Replace("Daily", "Weekly")).Updates;
            True(b is { Live: false, AutoDownload: false, Interval: UpdateInterval.Weekly }, "wöchentlich gewählt");
            True(Old(untouched.Replace("\"Notify\": true", "\"Notify\": false")).Updates is { AutoDownload: false, Notify: false }, "Hinweise abgeschaltet");
            var again = Old(untouched);
            again.Updates.AutoDownload = false;
            again.Normalize();
            True(!again.Updates.AutoDownload, "spätere Wahl wird nicht überschrieben");
            var fresh = new VortexSettings();
            fresh.Normalize();
            True(fresh.Updates is { Live: true, AutoDownload: true, AskBeforeInstall: true }, "neu");
        });
        test("Teil-Update setzt die neue Datei genau zusammen", () =>
        {
            var random = new Random(7);
            var old = new byte[3_000_000];
            random.NextBytes(old);
            Array.Clear(old, 900_000, 200_000);
            // Eingefügt, gelöscht, verschoben und verstreut geändert, so wie es bei einer neu gebauten EXE vorkommt.
            var fresh = new List<byte>(old);
            fresh.InsertRange(500_001, "eine neue Stelle"u8.ToArray());
            fresh.RemoveRange(1_700_000, 12_345);
            fresh.AddRange(old.AsSpan(100_000, 50_000).ToArray());
            for (var i = 2_000_000; i < 2_200_000; i += 997) fresh[i] ^= 0x55;
            var result = fresh.ToArray();
            foreach (var (from, limit) in new[] { (old, 30_000), (Array.Empty<byte>(), result.Length + 1000) })
            {
                string a = Path.Combine(folder, "alt.bin"), p = Path.Combine(folder, "teil.bin"), b = Path.Combine(folder, "neu.bin");
                File.WriteAllBytes(a, from);
                using (var stream = File.Create(p)) FilePatch.Create(from, result, stream);
                True(new FileInfo(p).Length < limit, $"Teil-Update hat {new FileInfo(p).Length} Byte");
                var last = 0.0;
                FilePatch.Apply(from.Length == 0 ? null : a, p, b, result.Length, UpdateFiles.Hash(result), v => { True(v >= last, "Fortschritt läuft rückwärts"); last = v; });
                True(File.ReadAllBytes(b).AsSpan().SequenceEqual(result) && last == 1, "Ergebnis weicht ab");
            }
        });
        test("Teil-Update: winzige und gleiche Dateien", () =>
        {
            foreach (var (x, y) in new[] { ("", "a"), ("a", "b"), (new string('x', 500), new string('x', 500)), (new string('x', 500), new string('x', 501)), ("kurz", new string('y', 64)) })
            {
                byte[] from = Encoding.ASCII.GetBytes(x), to = Encoding.ASCII.GetBytes(y);
                string a = Path.Combine(folder, "alt.bin"), p = Path.Combine(folder, "teil.bin"), b = Path.Combine(folder, "neu.bin");
                File.WriteAllBytes(a, from);
                using (var stream = File.Create(p)) FilePatch.Create(from, to, stream);
                FilePatch.Apply(a, p, b, to.Length, UpdateFiles.Hash(to));
                Is(y, File.ReadAllText(b));
            }
        });
        test("Beschädigtes oder fremdes Teil-Update wird abgelehnt", () =>
        {
            var random = new Random(3);
            var old = new byte[200_000];
            random.NextBytes(old);
            var fresh = (byte[])old.Clone();
            random.NextBytes(fresh.AsSpan(50_000, 4000));
            string a = Path.Combine(folder, "alt.bin"), p = Path.Combine(folder, "teil.bin"), b = Path.Combine(folder, "neu.bin");
            File.WriteAllBytes(a, old);
            using (var stream = File.Create(p)) FilePatch.Create(old, fresh, stream);
            var good = File.ReadAllBytes(p);
            var hash = UpdateFiles.Hash(fresh);
            Refused(() => FilePatch.Apply(a, p, b, fresh.Length, new string('0', 64)));
            Refused(() => FilePatch.Apply(a, p, b, fresh.Length + 1, hash));
            Refused(() => FilePatch.Apply(null, p, b, fresh.Length, hash));
            for (var i = 0; i < 400; i++)
            {
                var bad = (byte[])good.Clone();
                if (i % 3 == 0) Array.Resize(ref bad, random.Next(bad.Length)); else bad[random.Next(bad.Length)] ^= (byte)random.Next(1, 256);
                File.WriteAllBytes(p, bad);
                try { FilePatch.Apply(a, p, b, fresh.Length, hash); True(File.ReadAllBytes(b).AsSpan().SequenceEqual(fresh), "falsches Ergebnis angenommen"); }
                catch (UpdateException) { }
            }
            old[10] ^= 1;
            File.WriteAllBytes(a, old); File.WriteAllBytes(p, good);
            Refused(() => FilePatch.Apply(a, p, b, fresh.Length, hash));
        });
        test("Das kleinste passende Paket kommt zuerst, danach die größeren", () =>
        {
            ReleaseFile File(string kind, long size, string from = "") => new() { Kind = kind, Url = "p" + size, Size = size, Sha256 = new string('B', 64), FromSha256 = from };
            var r = new Release { Version = "1.0.0", Files = [File("msi", 500), File("exe", 1000), File(ReleaseFile.PatchKind, 400), File(ReleaseFile.PatchKind, 2000), File(ReleaseFile.PatchKind, 20, new string('D', 64)), File(ReleaseFile.PatchKind, 10, new string('E', 64))] };
            Is("20 400 1000", string.Join(' ', r.Packages(new string('d', 64)).Select(f => f.Size))); Is("400 1000", string.Join(' ', r.Packages("").Select(f => f.Size)));
            r.Files.RemoveAll(f => f.Kind == ReleaseFile.PatchKind); Is("1000", string.Join(' ', r.Packages("").Select(f => f.Size)));
            r.Files.RemoveAll(f => f.Kind == "exe"); Is(0, r.Packages("").Count, "Ohne Prüfsumme der EXE");
        });
        test("Dateitausch prüft die Kopie und lässt keine Reste", () =>
        {
            var dir = Directory.CreateDirectory(Path.Combine(folder, "tausch")).FullName;
            string a = Path.Combine(dir, "neu.bin"), b = Path.Combine(dir, "ziel.bin");
            File.WriteAllText(a, "neu"); File.WriteAllText(b, "alt");
            Refused(() => UpdateFiles.ReplaceFile(a, b, new string('0', 64)));
            Is("alt", File.ReadAllText(b));
            UpdateFiles.ReplaceFile(a, b, UpdateFiles.Hash(a));
            Is("neu", File.ReadAllText(b)); Is(2, Directory.GetFiles(dir).Length, "Dateien");
            True(UpdateFiles.Matches(a, 3, UpdateFiles.Hash(b)) && !UpdateFiles.Matches(a, 4, UpdateFiles.Hash(b)), "Abgleich");
            using (new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.Read)) // Hält das Ziel fest wie ein Virenscanner, der nicht loslässt.
                try { UpdateFiles.ReplaceFile(a, b, UpdateFiles.Hash(a), attempts: 1); throw new Exception("festgehaltenes Ziel ersetzt"); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            Is("neu.bin,ziel.bin", string.Join(',', Directory.GetFiles(dir).Select(Path.GetFileName).Order()), "Nach dem Fehlschlag");
        });
        test("Wiederherstellungspunkt bringt genau den alten Stand zurück", () =>
        {
            File.WriteAllText(VortexPaths.Settings, "A"); File.Delete(VortexPaths.Timers);
            var w = Directory.CreateDirectory(VortexPaths.CustomWidgets).FullName;
            foreach (var old in Directory.GetFiles(w)) File.Delete(old);
            File.WriteAllText(Path.Combine(w, "eins.json"), "1");
            var point = RestorePoint.Create("0.4.0", "Test");
            File.WriteAllText(VortexPaths.Settings, "B"); File.WriteAllText(VortexPaths.Timers, "neu");
            File.Delete(Path.Combine(w, "eins.json")); File.WriteAllText(Path.Combine(w, "zwei.json"), "2");
            True(RestorePoint.Restore(point.Folder), "nicht eingespielt");
            Is("A", File.ReadAllText(VortexPaths.Settings)); True(!File.Exists(VortexPaths.Timers), "Timer blieb");
            Is("eins.json", string.Join(',', Directory.GetFiles(w).Select(Path.GetFileName)));
            True(!RestorePoint.Restore(folder) && !RestorePoint.Restore(VortexPaths.Data), "fremder Ordner angenommen");
            for (var i = 0; i < 9; i++) { RestorePoint.Create("0.4." + i, "x"); Thread.Sleep(5); }
            Is(RestorePoint.Keep, RestorePoint.List().Count); Is("0.4.8", RestorePoint.List()[0].Version);
            var oldest = RestorePoint.List()[^1].Folder;
            RestorePoint.Create("0.5.0", "Vor dem Wiederherstellen", spare: oldest);
            True(RestorePoint.Restore(oldest), "älteste Sicherung beim Aufräumen gelöscht");
            File.Delete(VortexPaths.Settings); File.Delete(VortexPaths.Settings + ".bak"); Directory.Delete(w, true);
        });
        test("Import übernimmt alles aus einem fremden Datenordner und überschreibt keine eigenen Liedtexte", () =>
        {
            var other = Directory.CreateDirectory(Path.Combine(folder, "original")).FullName;
            foreach (var sub in new[] { "widgets/images", "icons/leiste", "lyrics" }) Directory.CreateDirectory(Path.Combine(other, sub));
            foreach (var (name, text) in new[] { ("settings.json", "{ \"SchemaVersion\": 4 }"), ("layouts.json", "L"), ("timers.json", "T"), ("widgets/w.json", "W"), ("widgets/images/b.png", "B"), ("icons/leiste/i.svg", "I"), ("lyrics/a.lrc", "fremd"), ("lyrics/b.lrc", "neu"), ("discord.dat", "D") })
                File.WriteAllText(Path.Combine(other, name), text);
            Directory.CreateDirectory(VortexPaths.Lyrics); File.WriteAllText(Path.Combine(VortexPaths.Lyrics, "a.lrc"), "eigen");
            True(RestorePoint.Restore(RestorePoint.Import(other).Folder), "nicht eingespielt");
            foreach (var (name, text) in new[] { ("settings.json", "{ \"SchemaVersion\": 4 }"), ("layouts.json", "L"), ("timers.json", "T"), ("widgets/w.json", "W"), ("widgets/images/b.png", "B"), ("icons/leiste/i.svg", "I"), ("lyrics/a.lrc", "eigen"), ("lyrics/b.lrc", "neu"), ("discord.dat", "D") })
                Is(text, File.ReadAllText(Path.Combine(VortexPaths.Data, name)), name);
            foreach (var bad in new[] { VortexPaths.Data, VortexPaths.Data + Path.DirectorySeparatorChar, Path.Combine(other, "lyrics") })
                try { RestorePoint.Import(bad); throw new Exception("angenommen: " + bad); } catch (InvalidDataException) { }
            File.WriteAllText(Path.Combine(other, "settings.json"), "kaputt");
            try { RestorePoint.Import(other); throw new Exception("kaputte Einstellungen angenommen"); } catch (InvalidDataException) { }
            foreach (var file in new[] { VortexPaths.Settings, VortexPaths.Layouts, VortexPaths.Timers, VortexPaths.Discord }) File.Delete(file);
            foreach (var dir in new[] { VortexPaths.CustomWidgets, VortexPaths.Icons, VortexPaths.Lyrics }) Directory.Delete(dir, true);
        });
    }

    private static string Compact(string path) => System.Text.RegularExpressions.Regex.Replace(path.Trim(), @"\s+", " ");
}

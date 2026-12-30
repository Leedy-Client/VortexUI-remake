using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Text;
using System.Text.Json;
using VortexUI.Core;

// ReleaseGen key <privat.pem> <oeffentlich.pem>
//   Legt ein Schlüsselpaar an. Ein vorhandener privater Schlüssel wird nie überschrieben, nur der öffentliche Teil neu geschrieben.
// ReleaseGen add <Releaseordner> <privat.pem> <oeffentlich.pem> <versionen.json> <Version> <Datei.exe|Datei.msi|Datei-Mac-Intel.zip|Datei-Mac-Apple-Chip.zip> …
//   Kopiert die Dateien in den Ordner, trägt die Version mit Größe und SHA-256 ein und signiert die Liste neu.
//   Dazu entstehen Teil-Updates von den letzten Versionen, deren EXE noch im Ordner liegt, und ein gepacktes Gesamtpaket für alle anderen.
Console.OutputEncoding = Encoding.UTF8;
try
{
    switch (args)
    {
        case ["key", var secret, var open]: CreateKey(secret, open); return 0;
        case ["add", var folder, var secret, var open, var notes, var version, .. var files] when files.Length > 0: Add(folder, secret, open, notes, version, files); return 0;
        default: Console.Error.WriteLine("Aufruf: ReleaseGen key <privat> <öffentlich>  oder  ReleaseGen add <Ordner> <privat> <öffentlich> <versionen.json> <Version> <Dateien …>"); return 2;
    }
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UpdateException or JsonException or CryptographicException or ArgumentException)
{
    Console.Error.WriteLine("Fehler: " + ex.Message);
    return 1;
}

static void CreateKey(string secret, string open)
{
    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    if (File.Exists(secret)) key.ImportFromPem(File.ReadAllText(secret));
    else
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(secret))!);
        using var stream = new FileStream(secret, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(Encoding.ASCII.GetBytes(key.ExportPkcs8PrivateKeyPem() + "\n"));
    }
    var pem = key.ExportSubjectPublicKeyInfoPem();
    File.WriteAllText(open, pem + "\n");
    Console.WriteLine("Schlüssel bereit, Fingerabdruck " + ReleaseFeed.Fingerprint(pem));
}

static void Add(string folder, string secret, string open, string notes, string version, string[] files)
{
    var history = JsonSerializer.Deserialize<List<Release>>(File.ReadAllText(notes), JsonStore.Options)!;
    var release = history.Find(r => r.Version == version) ?? throw new UpdateException($"In {Path.GetFileName(notes)} fehlt der Eintrag für Version {version}.");
    var publicKey = File.ReadAllText(open);
    using var key = ECDsa.Create();
    key.ImportFromPem(File.ReadAllText(secret));

    Directory.CreateDirectory(folder);
    var feedPath = Path.Combine(folder, ReleaseFeed.FileName);
    var signaturePath = Path.Combine(folder, ReleaseFeed.SignatureName);
    // Eine vorhandene Liste muss selbst gültig signiert sein, sonst würde fremder Inhalt mit unterschrieben.
    var feed = File.Exists(feedPath) ? ReleaseFeed.Verify(File.ReadAllBytes(feedPath), File.ReadAllText(signaturePath), publicKey) : new ReleaseFeed();

    release.Files = [];
    foreach (var file in files)
    {
        var extension = Path.GetExtension(file).ToLowerInvariant();
        // Beide Mac-Pakete enden auf .zip, die Prozessorart steht im Namen.
        var (kind, mac) = extension != ".zip" ? (extension.TrimStart('.'), "") : file.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? ("mac-x64", "-Mac-Intel") : file.Contains("Apple", StringComparison.OrdinalIgnoreCase) ? ("mac-arm64", "-Mac-Apple-Chip") : throw new UpdateException($"{Path.GetFileName(file)}: Im Namen fehlt „Intel“ oder „Apple“.");
        var name = $"VortexUI-{version}{mac}{extension}";
        var target = Path.Combine(folder, name);
        File.Copy(file, target, overwrite: true);
        release.Files.Add(new ReleaseFile { Kind = kind, Url = name, Size = new FileInfo(target).Length, Sha256 = UpdateFiles.Hash(target) });
    }
    AddPatches(folder, release);
    feed.Releases.RemoveAll(r => r.Version == version);
    feed.Releases.Add(release);
    feed.Releases = [.. feed.Releases.OrderByDescending(r => r.Number)];
    // Zum Herunterladen steht immer nur die neueste Version bereit, ältere bleiben als Änderungsübersicht in der Liste, mit dem heutigen Text aus versionen.json.
    feed.Releases = [feed.Releases[0], .. feed.Releases.Skip(1).Select(old => history.Find(r => r.Version == old.Version) ?? old)];
    foreach (var old in feed.Releases.Skip(1)) old.Files = [];
    feed.Issued = DateTime.UtcNow;

    var data = ReleaseFeed.Serialize(feed);
    var signature = ReleaseFeed.Sign(data, key);
    ReleaseFeed.Verify(data, signature, publicKey); // Passt der private Schlüssel nicht zum eingebauten, fällt das hier auf und nicht erst beim Benutzer.
    File.WriteAllBytes(feedPath, data);
    File.WriteAllText(signaturePath, signature);
    Console.WriteLine($"Version {version} eingetragen und signiert: {string.Join(", ", release.Files.Select(f => $"{f.Url} ({f.Size / 1e6:0.0##} MB)"))}");
    Console.WriteLine("Zum Veröffentlichen gehören diese Dateien zusammen: " + string.Join(", ", release.Files.Select(f => f.Url).Concat([ReleaseFeed.FileName, ReleaseFeed.SignatureName])));
}

static void AddPatches(string folder, Release release)
{
    const int previous = 4;
    foreach (var stale in Directory.GetFiles(folder, "VortexUI-*.patch")) File.Delete(stale); // Teil-Updates auf ältere Versionen braucht niemand mehr.
    if (release.File("exe") is not { } full) return;
    var fresh = File.ReadAllBytes(Path.Combine(folder, full.Url));
    var pack = Write("", []);
    var bases = Directory.GetFiles(folder, "VortexUI-*.exe").Select(f => (File: f, Match: Regex.Match(Path.GetFileName(f), @"^VortexUI-(\d+\.\d+\.\d+)\.exe$"))).Where(b => b.Match.Success)
        .Select(b => (b.File, Version: Version.Parse(b.Match.Groups[1].Value))).Where(b => b.Version < release.Number).OrderByDescending(b => b.Version).Take(previous);
    foreach (var (file, from) in bases)
        // Hat sich die Laufzeit geändert, spart der Unterschied kaum etwas gegenüber dem Gesamtpaket.
        if (Write(from.ToString(), File.ReadAllBytes(file)) is { } patch && patch.Size > pack.Size * 0.8) { File.Delete(Path.Combine(folder, patch.Url)); release.Files.Remove(patch); }

    ReleaseFile Write(string from, byte[] old)
    {
        var name = $"VortexUI-{release.Version}-{(from.Length == 0 ? "komplett" : "von-" + from)}.patch";
        var path = Path.Combine(folder, name);
        using (var stream = File.Create(path)) FilePatch.Create(old, fresh, stream);
        // Jedes Paket wird sofort einmal angewendet. Veröffentlicht wird nur, was nachweislich die richtige EXE ergibt.
        string before = path + ".alt", after = path + ".neu";
        try { File.WriteAllBytes(before, old); FilePatch.Apply(before, path, after, full.Size, full.Sha256); }
        finally { File.Delete(before); File.Delete(after); }
        var file = new ReleaseFile { Kind = ReleaseFile.PatchKind, Url = name, Size = new FileInfo(path).Length, Sha256 = UpdateFiles.Hash(path), FromSha256 = old.Length == 0 ? null : UpdateFiles.Hash(old) };
        release.Files.Add(file);
        return file;
    }
}

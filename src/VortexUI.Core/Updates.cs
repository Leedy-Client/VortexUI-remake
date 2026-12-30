using System.Security.Cryptography;
using System.Text.Json;

namespace VortexUI.Core;

public enum ReleaseKind { Major, Feature, Fix, Security, Minor }
public enum ChangeKind { New, Improved, Fixed, Security }
public enum UpdateInterval { EveryStart, SixHours, Daily, Weekly }

public sealed class ReleaseChange
{
    public ChangeKind Kind { get; set; }
    public string Text { get; set; } = "";
}

/// <summary>
/// Eine herunterladbare Datei. Kind: "exe" für die einzelne Datei, "msi" für den Installer, "patch" für einen Unterschied, aus dem die EXE entsteht,
/// "mac-x64" und "mac-arm64" für das Programmpaket auf dem Mac. Versionen, die eine Art nicht kennen, überlesen sie.
/// </summary>
public sealed class ReleaseFile
{
    public const string PatchKind = "patch";

    public string Kind { get; set; } = "";
    public string Url { get; set; } = "";
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
    /// <summary>Nur bei "patch": Prüfsumme der EXE, auf die er passt. Leer: Er enthält alles und passt immer.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public string? FromSha256 { get; set; }
}

public sealed class Release
{
    public string Version { get; set; } = "";
    public DateTime Date { get; set; }
    public ReleaseKind Kind { get; set; }
    public string Title { get; set; } = "";
    public List<ReleaseChange> Changes { get; set; } = [];
    public List<ReleaseFile> Files { get; set; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public Version Number => System.Version.Parse(Version);
    public ReleaseFile? File(string kind) => Files.Find(f => f.Kind == kind);

    /// <summary>
    /// Downloads, aus denen die vollständige EXE entsteht: der kleinste zuerst, die EXE selbst zuletzt. Lässt sich einer nicht laden, ist der nächste dran.
    /// Ohne eigene Prüfsumme der EXE in der Liste gibt es keinen.
    /// </summary>
    public IReadOnlyList<ReleaseFile> Packages(string installedSha256) => File("exe") is not { } full ? [] : [.. Files.Where(f => f.Kind == ReleaseFile.PatchKind && f.Size < full.Size
        && (string.IsNullOrEmpty(f.FromSha256) || f.FromSha256.Equals(installedSha256, StringComparison.OrdinalIgnoreCase))).OrderBy(f => f.Size), full];
}

/// <summary>Inhalt von vortexui-releases.json. Gültig nur zusammen mit der Signatur in vortexui-releases.json.sig.</summary>
public sealed class ReleaseFeed
{
    public const string FileName = "vortexui-releases.json", SignatureName = FileName + ".sig", ProductName = "VortexUI";
    public const int CurrentFormat = 1;

    public string Product { get; set; } = ProductName;
    public int Format { get; set; } = CurrentFormat;
    public DateTime Issued { get; set; }
    public List<Release> Releases { get; set; } = [];

    public static byte[] Serialize(ReleaseFeed feed) => JsonSerializer.SerializeToUtf8Bytes(feed, JsonStore.Options);
    public static string Sign(byte[] feed, ECDsa key) => Convert.ToBase64String(key.SignData(feed, HashAlgorithmName.SHA256));

    /// <summary>Prüft erst die Signatur über die rohen Bytes und liest danach. Unsignierter Inhalt erreicht den JSON-Leser nie.</summary>
    public static ReleaseFeed Verify(byte[] feed, string signature, string publicKeyPem)
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(publicKeyPem);
        byte[] raw;
        try { raw = Convert.FromBase64String(signature.Trim()); }
        catch (FormatException) { throw new UpdateException("Die Signatur der Release-Liste ist unlesbar. Es wird nichts geladen."); }
        if (!key.VerifyData(feed, raw, HashAlgorithmName.SHA256)) throw new UpdateException("Die Release-Liste ist nicht mit dem VortexUI-Schlüssel signiert. Sie könnte manipuliert sein, es wird nichts geladen.");
        ReleaseFeed? result;
        try { result = JsonSerializer.Deserialize<ReleaseFeed>(feed, JsonStore.Options); }
        catch (JsonException ex) { throw new UpdateException("Die Release-Liste ist beschädigt.", ex); }
        if (result?.Product != ProductName) throw new UpdateException("Die Release-Liste gehört zu einem anderen Programm.");
        if (result.Format > CurrentFormat) throw new UpdateException("Die Release-Liste braucht eine neuere VortexUI-Version. Bitte das Update einmal von Hand installieren.");
        result.Releases ??= [];
        result.Releases.RemoveAll(r => r is null || !System.Version.TryParse(r.Version, out _));
        foreach (var r in result.Releases)
        {
            r.Changes ??= []; r.Files ??= []; r.Title ??= "";
            r.Changes.RemoveAll(c => c is null || string.IsNullOrWhiteSpace(c.Text));
            r.Files.RemoveAll(f => f is null || f.Size <= 0 || f.Sha256 is not { Length: 64 } || string.IsNullOrWhiteSpace(f.Url));
        }
        return result;
    }

    public static string Fingerprint(string publicKeyPem)
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(publicKeyPem);
        var hash = Convert.ToHexString(SHA256.HashData(key.ExportSubjectPublicKeyInfo()), 0, 10);
        return string.Join(' ', Enumerable.Range(0, 5).Select(i => hash.Substring(i * 4, 4)));
    }

    /// <summary>Alle neueren Versionen, die neueste zuerst.</summary>
    public List<Release> NewerThan(Version current) => [.. Releases.Where(r => r.Number > current).OrderByDescending(r => r.Number)];
}

/// <summary>Fehler, dessen Text dem Benutzer gezeigt werden darf.</summary>
public sealed class UpdateException(string message, Exception? inner = null) : Exception(message, inner);

public sealed class UpdateSettings
{
    public bool AutoCheck { get; set; } = true;
    /// <summary>Alle paar Minuten nachsehen. Bewusst kein weiterer Wert von <see cref="Interval"/>: Ältere Versionen könnten die Einstellungen sonst nicht mehr lesen.</summary>
    public bool Live { get; set; } = true;
    public UpdateInterval Interval { get; set; } = UpdateInterval.Daily;
    public bool AutoDownload { get; set; } = true;
    public bool AskBeforeInstall { get; set; } = true;
    public bool Notify { get; set; } = true;

    /// <summary>Stand vor 0.6.0: Wer nichts verändert hatte, bekommt die neuen Vorgaben. Alles selbst Gewählte bleibt.</summary>
    public void AdoptDefaults()
    {
        Live = Interval == UpdateInterval.Daily;
        if (Live && AutoCheck && Notify && AskBeforeInstall) AutoDownload = true;
    }
}

/// <summary>Merkt sich den Stand der Updates. Liegt getrennt von den Einstellungen, damit Zurücksetzen und ältere Versionen ihn nicht verlieren.</summary>
public sealed class UpdateState
{
    /// <summary>Selbst gewählte Release-Quelle (https-Adresse oder Ordner). Leer = eingebaute Quelle.</summary>
    public string Source { get; set; } = "";
    public DateTime LastCheckUtc { get; set; }
    /// <summary>
    /// Ausstellungszeit der neuesten je gesehenen Release-Liste. Ältere Listen werden abgelehnt. In der Datei hat sie einen eigenen Namen:
    /// Das ursprüngliche VortexUI benutzt dieselbe Datei für eine andere Liste, die beiden würden sich sonst gegenseitig sperren.
    /// </summary>
    [System.Text.Json.Serialization.JsonPropertyName("LastIssuedRemakeUtc")]
    public DateTime LastIssuedUtc { get; set; }
    public List<string> Skipped { get; set; } = [];
    public List<string> Failed { get; set; } = [];
    public DateTime RemindAfterUtc { get; set; }
    public string RemindVersion { get; set; } = "";
    /// <summary>Ältere VortexUI-Dateien, die auf Wunsch so bleiben sollen, wie sie sind.</summary>
    public List<string> KeepOlder { get; set; } = [];

    public static UpdateState Load()
    {
        var state = JsonStore.Load<UpdateState>(VortexPaths.UpdateState);
        state.Source ??= ""; state.Skipped ??= []; state.Failed ??= []; state.RemindVersion ??= ""; state.KeepOlder ??= [];
        return state;
    }

    /// <summary>
    /// Selbst gewählte Quelle ohne die des ursprünglichen VortexUI: Dessen Listen sind mit einem anderen Schlüssel signiert, hier ginge nie ein Update ein.
    /// In der Datei bleibt sie stehen, nach einer Rückkehr zum Original gilt sie wieder.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string OwnSource => Source.StartsWith("https://github.com/nomsko111-crypto/", StringComparison.OrdinalIgnoreCase) ? "" : Source;

    public void Save() => JsonStore.Save(VortexPaths.UpdateState, this);
}

public static class UpdatePolicy
{
    public static readonly TimeSpan LiveLength = TimeSpan.FromMinutes(10);
    /// <summary>So lange muss der PC unbenutzt sein, bevor ein Update ohne Rückfrage installiert wird.</summary>
    public static readonly TimeSpan QuietTime = TimeSpan.FromMinutes(5);

    public static TimeSpan Length(UpdateSettings settings) => settings.Live ? LiveLength : Length(settings.Interval);

    public static TimeSpan Length(UpdateInterval interval) => interval switch
    {
        UpdateInterval.SixHours => TimeSpan.FromHours(6),
        UpdateInterval.Weekly => TimeSpan.FromDays(7),
        _ => TimeSpan.FromDays(1),
    };

    public static bool IsDue(UpdateSettings settings, DateTime lastCheckUtc, DateTime nowUtc, bool isStart) =>
        settings.AutoCheck && (isStart && (settings.Live || settings.Interval == UpdateInterval.EveryStart) || nowUtc - lastCheckUtc >= Length(settings) || lastCheckUtc > nowUtc);

    /// <summary>Soll für diese Version von selbst ein Hinweis erscheinen?</summary>
    public static bool ShouldNotify(UpdateSettings settings, UpdateState state, string version, DateTime nowUtc) =>
        settings.Notify && !state.Skipped.Contains(version) && !state.Failed.Contains(version) && (state.RemindVersion != version || nowUtc >= state.RemindAfterUtc);

    /// <summary>Wer die Seite eines GitHub-Projekts einträgt, meint dessen neueste Veröffentlichung. Deren Dateien haben eine eigene Adresse.</summary>
    public static string Complete(string source) => System.Text.RegularExpressions.Regex.Replace(source, @"^(https://github\.com/[^/?#]+/[^/?#]+?)(\.git)?(/releases(/latest)?)?/?$", "$1/releases/latest/download/", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Version einer EXE, wenn sie ein älteres VortexUI ist, sonst null. Downloads heißen oft noch „VortexUI-0.7.0.exe“.</summary>
    public static Version? OlderCopy(string path, string? product, string? fileVersion, Version current) =>
        Ipc.IsApp(Path.GetFileNameWithoutExtension(path)) && product == "VortexUI" && Version.TryParse(fileVersion, out var v) && new Version(v.Major, v.Minor, Math.Max(0, v.Build)) is var version && version < current ? version : null;

    public static bool IsFolder(string source) => source.Length > 2 && (source[1] == ':' && source[2] is '\\' or '/' || source.StartsWith(@"\\", StringComparison.Ordinal) || OperatingSystem.IsMacOS() && source[0] == '/');

    /// <summary>Erlaubt sind https-Adressen und Ordner. Unverschlüsselt nur auf dem eigenen Rechner.</summary>
    public static bool IsValidSource(string source) =>
        IsFolder(source) || Uri.TryCreate(source, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback) && uri.UserInfo.Length == 0;

    /// <summary>Adresse einer Datei neben der Release-Liste. Vollständige Adressen in der (signierten) Liste sind ebenfalls erlaubt, wenn sie verschlüsselt sind.</summary>
    public static string Resolve(string source, string file)
    {
        if (Uri.TryCreate(file, UriKind.Absolute, out var absolute) && !absolute.IsFile) return IsValidSource(file) ? file : throw new UpdateException("Der Download-Link der Release-Liste ist nicht verschlüsselt.");
        if (file.Contains("..", StringComparison.Ordinal) || file.Contains(':') || Path.IsPathRooted(file)) throw new UpdateException("Der Download-Link der Release-Liste ist ungültig.");
        if (IsFolder(source)) return Path.Combine(source, file.Replace('/', Path.DirectorySeparatorChar));
        var root = source.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? source[..(source.LastIndexOf('/') + 1)] : source.TrimEnd('/') + "/";
        return new Uri(new Uri(root), file).ToString();
    }
}

/// <summary>Auftrag an den Helfer, der VortexUI von außen austauscht. Er läuft als eigener Prozess weiter, wenn VortexUI beendet ist.</summary>
public sealed class UpdateJob
{
    /// <summary>"exe" = Datei austauschen, "config" = nur Einstellungen zurückholen.</summary>
    public string Kind { get; set; } = "";
    public int AppPid { get; set; }
    public int HelperPid { get; set; }
    public string Target { get; set; } = "";
    public string Package { get; set; } = "";
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    /// <summary>Sicherungsordner. Bei "config" wird er eingespielt, sonst nur nach einem Fehlschlag.</summary>
    public string RestorePoint { get; set; } = "";
    /// <summary>Spielt den Wiederherstellungspunkt auch bei Erfolg ein: Rückkehr zu einer alten Version mit ihren damaligen Einstellungen.</summary>
    public bool RestoreConfig { get; set; }
    /// <summary>Stand direkt vor einer solchen Rückkehr, falls sie misslingt.</summary>
    public string UndoPoint { get; set; } = "";
    public List<string> Arguments { get; set; } = [];

    public static UpdateJob Load() => JsonStore.Load<UpdateJob>(VortexPaths.UpdateJob);

    /// <summary>Arbeitet gerade ein Helfer? Dann startet der Wächter VortexUI nach einem Absturz nicht selbst neu.</summary>
    public static bool IsRunning()
    {
        if (!System.IO.File.Exists(VortexPaths.UpdateJob)) return false;
        var pid = Load().HelperPid;
        if (pid == 0) return false;
        // Der Name zählt mit: Nach einem Stromausfall bleibt der Auftrag liegen, und die Nummer gehört später einem anderen Programm.
        try { using var process = System.Diagnostics.Process.GetProcessById(pid); return !process.HasExited && process.ProcessName.Equals("VortexGuard", StringComparison.OrdinalIgnoreCase); }
        catch (ArgumentException) { return false; }
    }
}

public sealed class UpdateOutcome
{
    public string Kind { get; set; } = "";
    public bool Success { get; set; }
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public string Message { get; set; } = "";

    /// <summary>Liest das Ergebnis des letzten Updates genau einmal.</summary>
    public static UpdateOutcome? Take()
    {
        if (!File.Exists(VortexPaths.UpdateOutcome)) return null;
        var outcome = JsonStore.Load<UpdateOutcome>(VortexPaths.UpdateOutcome);
        foreach (var file in new[] { VortexPaths.UpdateOutcome, VortexPaths.UpdateOutcome + ".bak" }) File.Delete(file);
        return outcome;
    }
}

public static class UpdateFiles
{
    public static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    public static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));

    public static bool Matches(string path, long size, string sha256) =>
        File.Exists(path) && new FileInfo(path).Length == size && Hash(path).Equals(sha256, StringComparison.OrdinalIgnoreCase);

    /// <summary>Kopiert unter Zwischennamen, prüft das Ergebnis und tauscht erst dann. Die alte Datei bleibt bis zum Schluss vollständig.</summary>
    public static void ReplaceFile(string source, string target, string sha256, int attempts = 20)
    {
        var fresh = target + ".neu";
        File.Copy(source, fresh, overwrite: true);
        if (!Hash(fresh).Equals(sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(fresh);
            throw new UpdateException("Die kopierte Datei stimmt nicht mit dem Original überein.");
        }
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (File.Exists(target)) File.Replace(fresh, target, target + ".alt", ignoreMetadataErrors: true); else File.Move(fresh, target);
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt < attempts) { Thread.Sleep(500); continue; } // Virenscanner und Windows halten EXE-Dateien kurz fest.
                File.Delete(fresh);
                throw;
            }
        }
        try { File.Delete(target + ".alt"); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>Sicherung der Einstellungen vor einem Update.</summary>
public sealed class RestorePoint
{
    private static readonly string[] Files = ["settings.json", "layouts.json", "timers.json"];
    private static readonly string[] Folders = ["widgets", "icons"];
    public const int Keep = 6;

    public DateTime CreatedUtc { get; set; }
    public string Version { get; set; } = "";
    public string Reason { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore]
    public string Folder { get; private set; } = "";

    /// <param name="source">Datenordner, der gesichert wird. Ohne Angabe der eigene.</param>
    /// <param name="spare">Sicherung, die beim Aufräumen bleibt, weil sie gleich eingespielt wird.</param>
    public static RestorePoint Create(string version, string reason, string? source = null, string? spare = null)
    {
        source ??= VortexPaths.Data;
        var now = DateTime.UtcNow;
        var folder = Path.Combine(VortexPaths.Backups, now.ToString("yyyyMMdd-HHmmss-fff"));
        Directory.CreateDirectory(folder);
        foreach (var file in Files.Where(f => File.Exists(Path.Combine(source, f)))) File.Copy(Path.Combine(source, file), Path.Combine(folder, file));
        foreach (var name in Folders.Where(f => Directory.Exists(Path.Combine(source, f)))) CopyFolder(Path.Combine(source, name), Path.Combine(folder, name));
        var point = new RestorePoint { CreatedUtc = now, Version = version, Reason = reason, Folder = folder };
        JsonStore.Save(Path.Combine(folder, "info.json"), point); // Zuletzt: Ohne diese Datei gilt eine Sicherung als unvollständig.
        foreach (var old in List().Skip(Keep).Where(p => p.Folder != spare)) try { Directory.Delete(old.Folder, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return point;
    }

    /// <summary>
    /// Übernimmt den Datenordner eines anderen VortexUI als Sicherung, die danach eingespielt wird. Der fremde Ordner bleibt unverändert.
    /// Liedtexte und der Discord-Zugang gehören nicht zu Sicherungen und werden sofort ergänzt, ohne Eigenes zu überschreiben.
    /// </summary>
    public static RestorePoint Import(string source)
    {
        source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
        if (source.Equals(Path.TrimEndingDirectorySeparator(VortexPaths.Data), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Diese Version benutzt den gewählten Ordner bereits. Es gibt nichts zu importieren.");
        if (!File.Exists(Path.Combine(source, "settings.json"))) throw new InvalidDataException("In diesem Ordner liegen keine Daten von VortexUI. Gesucht ist der Ordner mit der Datei settings.json.");
        try { System.Text.Json.JsonSerializer.Deserialize<VortexSettings>(File.ReadAllText(Path.Combine(source, "settings.json")), JsonStore.Options); }
        catch (System.Text.Json.JsonException) { throw new InvalidDataException("Die Einstellungen in diesem Ordner sind beschädigt."); }
        var point = Create("unbekannt", "Import aus " + source, source);
        if (Directory.Exists(Path.Combine(source, "lyrics"))) CopyFolder(Path.Combine(source, "lyrics"), VortexPaths.Lyrics, overwrite: false);
        if (File.Exists(Path.Combine(source, "discord.dat")) && !File.Exists(VortexPaths.Discord)) File.Copy(Path.Combine(source, "discord.dat"), VortexPaths.Discord);
        return point;
    }

    /// <summary>Vollständige Sicherungen, die neueste zuerst.</summary>
    public static List<RestorePoint> List()
    {
        if (!Directory.Exists(VortexPaths.Backups)) return [];
        var result = new List<RestorePoint>();
        foreach (var folder in Directory.GetDirectories(VortexPaths.Backups).Where(f => File.Exists(Path.Combine(f, "info.json"))))
        {
            var point = JsonStore.Load<RestorePoint>(Path.Combine(folder, "info.json"));
            point.Folder = folder;
            result.Add(point);
        }
        return [.. result.OrderByDescending(p => p.CreatedUtc)];
    }

    /// <summary>Spielt eine Sicherung ein. VortexUI darf dabei nicht laufen, es würde seine eigenen Werte zurückschreiben.</summary>
    public static bool Restore(string folder)
    {
        var full = Path.GetFullPath(folder);
        if (!full.StartsWith(Path.GetFullPath(VortexPaths.Backups) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(Path.Combine(full, "info.json"))) return false;
        foreach (var file in Files)
        {
            var target = Path.Combine(VortexPaths.Data, file);
            if (File.Exists(Path.Combine(full, file))) File.Copy(Path.Combine(full, file), target, overwrite: true);
            else { File.Delete(target); File.Delete(target + ".bak"); } // Gab es damals nicht.
        }
        foreach (var name in Folders)
        {
            var target = Path.Combine(VortexPaths.Data, name);
            if (Directory.Exists(target)) Directory.Delete(target, true);
            if (Directory.Exists(Path.Combine(full, name))) CopyFolder(Path.Combine(full, name), target);
        }
        return true;
    }

    private static void CopyFolder(string from, string to, bool overwrite = true)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from).Where(f => overwrite || !File.Exists(Path.Combine(to, Path.GetFileName(f))))) File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite);
        foreach (var folder in Directory.GetDirectories(from)) CopyFolder(folder, Path.Combine(to, Path.GetFileName(folder)), overwrite);
    }
}

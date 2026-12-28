using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;

namespace VortexUI.App;

public enum UpdatePhase { Idle, Checking, Downloading, Ready, Installing }

/// <summary>Wie dieses VortexUI auf den Rechner kam. Danach richtet sich, was heruntergeladen und wie ausgetauscht wird.</summary>
public enum InstallKind { SingleFile, Installer, Folder }

/// <summary>
/// Sucht, lädt und installiert neue Versionen. Vertraut wird nur der Signatur der Release-Liste, nicht dem Ort, von dem sie kommt.
/// Installiert wird ausschließlich, was diese Liste mit Größe und SHA-256 nennt, und nur nach Zustimmung.
/// Geladen wird möglichst nur der Unterschied zur vorhandenen EXE. Ausgetauscht wird immer die EXE an ihrem Platz, auch wenn sie ein Installer dorthin gebracht hat.
/// </summary>
public sealed class UpdateService : IDisposable
{
    private const int MaxFeedBytes = 2_000_000;
    private const string ProductFamily = "{5C0E7A34-9B1D-4F62-A8C7-2D3E91F4B6A8}", ProgramComponent = "{E1B7C6D2-3A58-4C0F-9D41-7F20A6C5B913}";

    public static readonly Version Current = Trim(typeof(UpdateService).Assembly.GetName().Version!);
    private static readonly string PublicKey = ReadResource("update-schluessel.pem");
    private static readonly HttpClient Http = CreateClient();

    private readonly VortexHost _host;
    private readonly DispatcherTimer _timer;
    private CancellationTokenSource? _download;
    private (byte[] Data, string Signature)? _raw;
    private UpdateToast? _toast;
    private bool _notified;
    private int _healthTicks;
    private string _ownHash = "";

    public UpdateState State { get; } = UpdateState.Load();
    public UpdatePhase Phase { get; private set; }
    public double Progress { get; private set; }
    /// <summary>Alle Versionen, die neuer sind als diese. Die erste wird angeboten.</summary>
    public IReadOnlyList<Release> Newer { get; private set; } = [];
    public Release? Available => Newer.FirstOrDefault();
    public string Error { get; private set; } = "";
    public InstallKind Kind { get; }

    /// <summary>Zustand hat sich geändert, immer im UI-Thread.</summary>
    public event Action? Changed;
    public event Action? ProgressChanged;

    public UpdateService(VortexHost host)
    {
        _host = host;
        Kind = !AppFiles.IsSingleFile ? InstallKind.Folder : Installed().Contains(Environment.ProcessPath!, StringComparer.OrdinalIgnoreCase) ? InstallKind.Installer : InstallKind.SingleFile;
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(20), DispatcherPriority.Background, (_, _) => OnTimer(), host.Dispatcher) { IsEnabled = false };
    }

    private UpdateSettings Config => _host.Settings.Current.Updates;
    private static Version Trim(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));
    /// <summary>Was für das angebotene Update wirklich geladen wird. Null, solange nichts gefunden wurde.</summary>
    public ReleaseFile? Download { get; private set; }
    public string KindName => Kind switch { InstallKind.Installer => "Mit dem Installer eingerichtet", InstallKind.Folder => "Ordner mit Begleitdateien", _ => "Einzelne EXE" };
    public static string KeyFingerprint { get; } = ReleaseFeed.Fingerprint(PublicKey);

    private static string ReadResource(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name) ?? throw new InvalidOperationException(name + " fehlt.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(15), PooledConnectionLifetime = TimeSpan.FromMinutes(5), UseCookies = false }) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("VortexUI/" + Current);
        return client;
    }

    // ---------------------------------------------------------------- Quelle

    private static readonly string BuiltIn = typeof(UpdateService).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "UpdateSource")?.Value ?? "";

    public bool UsesOfficialSource => State.Source.Length == 0 && BuiltIn.Length > 0;

    /// <summary>Selbst gewählte Quelle, sonst die eingebaute, sonst ein Ordner "Releases" neben der EXE.</summary>
    public string Source
    {
        get
        {
            if (State.Source.Length > 0) return State.Source;
            if (BuiltIn.Length > 0) return BuiltIn;
            var beside = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath!)!, "Releases");
            return File.Exists(Path.Combine(beside, ReleaseFeed.FileName)) ? beside : "";
        }
    }

    public bool SetSource(string source)
    {
        source = source.Trim();
        if (source.Length > 0 && !UpdatePolicy.IsValidSource(source)) return false;
        State.Source = source;
        State.LastIssuedUtc = default;
        State.LastCheckUtc = default;
        State.Save();
        (Newer, _raw, _notified, Error) = ([], null, false, "");
        if (Phase == UpdatePhase.Ready) Phase = UpdatePhase.Idle;
        Raise();
        return true;
    }

    // ---------------------------------------------------------------- Start

    /// <summary>Liefert true, wenn VortexUI sich für eine bereits genehmigte Installation sofort wieder beendet.</summary>
    public bool Begin(StartOptions options, bool wantsDesktop)
    {
        if (Kind == InstallKind.SingleFile && options is { UpdatedFrom: null, Safe: false, Recovered: false, Autostart: false } && RenewOlder(options.Activate || wantsDesktop, options.Preview > 0)) return true;
        var outcome = UpdateOutcome.Take();
        if (options.UpdatedFrom is not null) WatchHealth(options.UpdatedFrom, wantsDesktop);
        else if (outcome is null && !options.Recovered) FindReady();
        if (Phase == UpdatePhase.Ready && !Config.AskBeforeInstall && !options.Safe && Install(options.Activate || wantsDesktop)) return true;
        if (outcome is not null) _host.Ui(() => ShowOutcome(outcome));
        _timer.Start();
        return false;
    }

    /// <summary>Meldet dem Helfer erst dann Erfolg, wenn die Oberfläche einige Sekunden läuft und der Desktop wirklich steht.</summary>
    private void WatchHealth(string from, bool wantsDesktop)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background, _host.Dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            if (++_healthTicks < 4 || wantsDesktop && !_host.HasDesktop) return;
            timer.Stop();
            Program.Signal(Ipc.HealthyEvent);
            Log.Info($"Update von {from} auf {Current} erfolgreich.");
            ShowToast(UpdateToast.Updated(_host, from));
        };
        timer.Start();
    }

    private void ShowOutcome(UpdateOutcome outcome) => ShowToast(UpdateToast.Result(_host, outcome));

    /// <summary>Ein früher geladenes und noch nicht installiertes Update wird samt Signatur erneut geprüft.</summary>
    private void FindReady()
    {
        if (Kind == InstallKind.Folder || !Directory.Exists(VortexPaths.Updates)) return;
        foreach (var folder in Directory.GetDirectories(VortexPaths.Updates).Where(d => File.Exists(Path.Combine(d, ReleaseFeed.FileName))))
        {
            try
            {
                var data = File.ReadAllBytes(Path.Combine(folder, ReleaseFeed.FileName));
                var signature = File.ReadAllText(Path.Combine(folder, ReleaseFeed.SignatureName));
                var newer = ReleaseFeed.Verify(data, signature, PublicKey).NewerThan(Current);
                if (newer.FirstOrDefault() is not { } release || release.File("exe") is not { } file || State.Skipped.Contains(release.Version) || State.Failed.Contains(release.Version)
                    || !UpdateFiles.Matches(PackagePath(release), file.Size, file.Sha256)) { DeleteFolder(folder); continue; }
                (Newer, _raw, Phase) = (newer, (data, signature), UpdatePhase.Ready);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UpdateException) { Log.Warn("Bereitliegendes Update: " + ex.Message); }
        }
    }

    private static void DeleteFolder(string folder)
    {
        try { Directory.Delete(folder, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private bool _first = true;

    private async void OnTimer()
    {
        var first = _first;
        _first = false;
        _timer.Interval = TimeSpan.FromMinutes(1);
        if (_toast is null && Phase is (UpdatePhase.Idle or UpdatePhase.Ready) && Source.Length > 0 && UpdatePolicy.IsDue(Config, State.LastCheckUtc, DateTime.UtcNow, first) && DateTime.UtcNow >= _retryUtc) await CheckAsync();
        else if (first && Phase == UpdatePhase.Idle && Config.AutoCheck && Source.Length > 0 && State.LastCheckUtc != default) await CheckAsync(); // Einmal je Start, damit die Seite den aktuellen Stand kennt.
        if (TryInstallQuietly()) return;
        TryNotify();
    }

    [StructLayout(LayoutKind.Sequential)] private struct LastInput { public uint Size, Time; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput info);

    private string _tried = "";
    private string? _waiting;

    /// <summary>Was gerade gegen einen Neustart spricht, oder null.</summary>
    private string? WaitReason()
    {
        var last = new LastInput { Size = 8 };
        if (!TestQuiet && (!GetLastInputInfo(ref last) || unchecked((uint)Environment.TickCount - last.Time) < UpdatePolicy.QuietTime.TotalMilliseconds)) return "Der PC wird benutzt";
        if (_host.IsEditing) return "Einstellungen oder Bearbeitungsmodus sind offen";
        if (_host.Media.State is { IsPlaying: true }) return "Es läuft Musik oder ein Video";
        if (_host.Discord.Call is not null) return "Ein Discord-Anruf läuft";
        return IsBusy() ? "Ein Vollbildprogramm läuft" : null;
    }

    /// <summary>Prüfungen in der Vorschau können den Benutzer nicht wegschicken, und auf ihrem eigenen Desktop meldet Windows immer „beschäftigt“.</summary>
    private bool TestQuiet => _host.Preview && Environment.GetEnvironmentVariable("VORTEXUI_TEST_QUIET") == "1";

    /// <summary>Nur wenn der Benutzer Installationen ohne Rückfrage ausdrücklich eingeschaltet hat, und nur, wenn gerade niemand gestört wird.</summary>
    private bool TryInstallQuietly()
    {
        if (Config.AskBeforeInstall || Phase != UpdatePhase.Ready || !IsOffered || Available is not { } release || State.Failed.Contains(release.Version) || _tried == release.Version) return false;
        var reason = WaitReason();
        if (reason != _waiting && reason is not null) Log.Info($"Update {release.Version} wartet: {reason}.");
        _waiting = reason;
        if (reason is not null) return false;
        _tried = release.Version; // Misslingt die Übergabe, folgt der normale Hinweis statt einer Endlosschleife.
        Log.Info($"Update {release.Version} wird installiert, der PC ist gerade unbenutzt.");
        return Install(_host.HasDesktop);
    }

    private DateTime _retryUtc;
    private bool _checked;
    private string _failure = "";

    // ---------------------------------------------------------------- Prüfen

    public async Task CheckAsync()
    {
        if (Phase is UpdatePhase.Checking or UpdatePhase.Downloading or UpdatePhase.Installing) return;
        if (Source is not { Length: > 0 } source) { Error = "Es ist keine Release-Quelle eingestellt."; Raise(); return; }
        var before = Phase;
        (Phase, Error) = (UpdatePhase.Checking, "");
        Raise();
        try
        {
            var (feed, data, signature) = await Task.Run(() => FetchAsync(source));
            if (feed.Issued < State.LastIssuedUtc) throw new UpdateException("Die Release-Liste ist älter als eine schon gesehene. Aus Sicherheitsgründen wird sie nicht verwendet.");
            (State.LastCheckUtc, State.LastIssuedUtc) = (DateTime.UtcNow, feed.Issued);
            State.Save();
            var old = Available?.Version;
            var known = _checked;
            _checked = true;
            (Newer, _raw) = (feed.NewerThan(Current), (data, signature));
            if (Available is not null && _ownHash.Length == 0) _ownHash = await Task.Run(() => UpdateFiles.Hash(Environment.ProcessPath!));
            Download = Available?.Best(_ownHash);
            if (Available?.Version != old) _notified = false;
            Phase = before == UpdatePhase.Ready && Available?.Version == old ? UpdatePhase.Ready : UpdatePhase.Idle;
            if (!known || Available?.Version != old) Log.Info(Available is { } r ? $"Update {r.Version} verfügbar." : "VortexUI ist aktuell.");
        }
        catch (Exception ex) when (Explain(ex) is { } message)
        {
            (Phase, Error, _retryUtc) = (before, message, DateTime.UtcNow.AddMinutes(Config.Live ? 5 : 20));
            if (_failure != message) Log.Warn("Update-Prüfung: " + message);
            _failure = message;
        }
        Raise();
        if (Phase == UpdatePhase.Idle && Config.AutoDownload && IsOffered && Download is not null && !State.Failed.Contains(Available!.Version) && Kind != InstallKind.Folder && !IsMetered(source)) await DownloadAsync();
    }

    /// <summary>Neuere Version vorhanden und nicht übersprungen.</summary>
    public bool IsOffered => Available is { } r && !State.Skipped.Contains(r.Version);
    public bool HasPackage => Kind != InstallKind.Folder && Available?.File("exe") is not null;

    /// <summary>„3,2 MB, nur die Änderungen“</summary>
    public string DownloadText => Download is not { } file ? "" : (file.Size < 1_000_000 ? $"{Math.Max(1, file.Size / 1000)} KB" : file.Size < 10_000_000 ? $"{file.Size / 1e6:0.0} MB" : $"{file.Size / 1e6:0} MB")
        + (file.Kind != ReleaseFile.PatchKind ? "" : string.IsNullOrEmpty(file.FromSha256) ? ", gepacktes Gesamtpaket" : ", nur die Änderungen");

    private static bool IsMetered(string source)
    {
        if (UpdatePolicy.IsFolder(source)) return false;
        try { return Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile()?.GetConnectionCost().NetworkCostType is Windows.Networking.Connectivity.NetworkCostType.Fixed or Windows.Networking.Connectivity.NetworkCostType.Variable; }
        catch (COMException) { return false; }
    }

    private static async Task<(ReleaseFeed Feed, byte[] Data, string Signature)> FetchAsync(string source)
    {
        var data = await ReadAsync(UpdatePolicy.Resolve(source, ReleaseFeed.FileName), MaxFeedBytes);
        var signature = Encoding.ASCII.GetString(await ReadAsync(UpdatePolicy.Resolve(source, ReleaseFeed.SignatureName), 4096));
        return (ReleaseFeed.Verify(data, signature, PublicKey), data, signature);
    }

    private static async Task<byte[]> ReadAsync(string address, int limit)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var (stream, _) = await OpenAsync(address, timeout.Token);
        await using (stream)
        {
            var result = new MemoryStream();
            var buffer = new byte[16384];
            for (int read; (read = await stream.ReadAsync(buffer, timeout.Token)) > 0;)
            {
                result.Write(buffer, 0, read);
                if (result.Length > limit) throw new UpdateException("Die Antwort der Release-Quelle ist unerwartet groß.");
            }
            return result.ToArray();
        }
    }

    private static async Task<(Stream Stream, long? Length)> OpenAsync(string address, CancellationToken token)
    {
        if (UpdatePolicy.IsFolder(address))
        {
            var file = new FileStream(address, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 17, useAsync: true);
            return (file, file.Length);
        }
        var response = await Http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadAsStreamAsync(token), response.Content.Headers.ContentLength);
    }

    /// <summary>Verständlicher Text für erwartbare Fehler, null für Programmfehler.</summary>
    private static string? Explain(Exception ex) => ex switch
    {
        UpdateException => ex.Message,
        FileNotFoundException or DirectoryNotFoundException => "Am angegebenen Ort liegt keine Release-Liste.",
        HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound } => "Unter der Adresse gibt es keine Release-Liste (404).",
        HttpRequestException { StatusCode: { } code } => $"Die Release-Quelle antwortet mit Fehler {(int)code}.",
        HttpRequestException => "Die Release-Quelle ist nicht erreichbar. Besteht eine Internetverbindung?",
        OperationCanceledException => "Die Release-Quelle hat nicht rechtzeitig geantwortet.",
        HttpIOException or IOException { InnerException: System.Net.Sockets.SocketException } => "Die Verbindung ist mittendrin abgebrochen. Versuche es bitte noch einmal.",
        IOException or UnauthorizedAccessException => "Datei nicht lesbar oder nicht beschreibbar: " + ex.Message,
        _ => null,
    };

    // ---------------------------------------------------------------- Laden

    private string PackagePath(Release release) => Path.Combine(VortexPaths.Updates, release.Version, "VortexUI.exe");

    public void CancelDownload() => _download?.Cancel();

    public async Task<bool> DownloadAsync()
    {
        if (Phase == UpdatePhase.Ready) return true;
        if (Phase != UpdatePhase.Idle || Available is not { } release || release.File("exe") is not { } file || _raw is not { } raw) return false;
        (Phase, Progress, Error) = (UpdatePhase.Downloading, 0, "");
        _download = new CancellationTokenSource();
        var token = _download.Token;
        Raise();
        var target = PackagePath(release);
        var part = target + ".teil";
        try
        {
            var source = Source;
            await Task.Run(async () =>
            {
                foreach (var old in Directory.Exists(VortexPaths.Updates) ? Directory.GetDirectories(VortexPaths.Updates) : [])
                    if (Path.GetFileName(old) != release.Version && Path.GetFileName(old) != "vorher") DeleteFolder(old);
                if (!UpdateFiles.Matches(target, file.Size, file.Sha256))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    var free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(target))!).AvailableFreeSpace;
                    if (free < file.Size * 4) throw new UpdateException($"Für das Update sind etwa {file.Size * 4 / 1_000_000_000.0:0.0} GB freier Speicher nötig.");
                    try { await FetchPackageAsync(source, Download ?? file, file, part, token); }
                    catch (Exception ex) when (Download is { Kind: ReleaseFile.PatchKind } && !token.IsCancellationRequested && Explain(ex) is { } reason)
                    {
                        // Das kleine Paket ist nur eine Abkürzung. Klappt sie nicht, kommt eben die vollständige Datei.
                        Log.Warn("Teil-Update nicht nutzbar: " + reason);
                        Download = file;
                        await FetchPackageAsync(source, file, file, part, token);
                    }
                    File.Move(part, target, overwrite: true);
                }
                // Liste und Signatur bleiben beim Paket, damit es auch nach einem Neustart vollständig geprüft werden kann.
                File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(target)!, ReleaseFeed.FileName), raw.Data);
                File.WriteAllText(Path.Combine(Path.GetDirectoryName(target)!, ReleaseFeed.SignatureName), raw.Signature);
            });
            Phase = UpdatePhase.Ready;
            Log.Info($"Update {release.Version} geladen und geprüft.");
        }
        catch (Exception ex) when (Explain(ex) is { } message)
        {
            (Phase, Error) = (UpdatePhase.Idle, token.IsCancellationRequested ? "" : message);
            foreach (var rest in new[] { part, part + ".patch" }) try { File.Delete(rest); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            if (Error.Length > 0) Log.Warn("Update-Download: " + message);
        }
        finally { _download.Dispose(); _download = null; }
        Raise();
        return Phase == UpdatePhase.Ready;
    }

    /// <summary>Lädt ein Paket und legt danach die vollständige, geprüfte EXE unter <paramref name="part"/> ab.</summary>
    private async Task FetchPackageAsync(string source, ReleaseFile package, ReleaseFile full, string part, CancellationToken token)
    {
        var patched = package.Kind == ReleaseFile.PatchKind;
        var file = patched ? part + ".patch" : part;
        await CopyAsync(UpdatePolicy.Resolve(source, package.Url), file, package.Size, patched ? 0.85 : 1, token);
        if (!UpdateFiles.Matches(file, package.Size, package.Sha256)) throw new UpdateException("Die geladene Datei stimmt nicht mit der signierten Prüfsumme überein. Sie wurde gelöscht.");
        if (!patched) return;
        FilePatch.Apply(Environment.ProcessPath, file, part, full.Size, full.Sha256, v => Report(0.85 + v * 0.15), token);
        File.Delete(file);
    }

    private long _reported;
    private void Report(double progress)
    {
        if (progress < 1 && Environment.TickCount64 - _reported < 80) return;
        _reported = Environment.TickCount64;
        _host.Ui(() => { Progress = progress; ProgressChanged?.Invoke(); });
    }

    private async Task CopyAsync(string address, string part, long size, double share, CancellationToken token)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(token);
        stall.CancelAfter(TimeSpan.FromSeconds(45));
        var (source, length) = await OpenAsync(address, stall.Token);
        await using (source)
        {
            if (length is { } announced && announced != size) throw new UpdateException("Die Datei hat eine andere Größe als in der signierten Liste.");
            await using var target = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 17, useAsync: true);
            var buffer = new byte[1 << 17];
            long done = 0;
            for (int read; (read = await source.ReadAsync(buffer, stall.Token)) > 0;)
            {
                stall.CancelAfter(TimeSpan.FromSeconds(45)); // Bricht nur ab, wenn gar nichts mehr ankommt.
                done += read;
                if (done > size) throw new UpdateException("Die Datei ist größer als in der signierten Liste.");
                await target.WriteAsync(buffer.AsMemory(0, read), stall.Token);
                Report((double)done / size * share);
            }
        }
    }

    // ---------------------------------------------------------------- Installieren

    /// <summary>Fragt nach, lädt bei Bedarf und startet die Installation.</summary>
    public async Task UpdateNowAsync()
    {
        if (Kind == InstallKind.Folder) { VxDialog.Info("Automatisches Update nicht möglich", "Diese Ausgabe besteht aus einem Ordner mit mehreren Dateien. Lade bitte die neue Version aus der Release-Quelle und ersetze den Ordner von Hand."); return; }
        if (!await DownloadAsync() || Available is not { } release) return;
        if (Config.AskBeforeInstall && !ConfirmInstall(release)) return;
        Install(_host.HasDesktop);
    }

    /// <summary>Holt die ausdrückliche Zustimmung zu Installationen ohne Rückfrage.</summary>
    public bool AgreeToAutomatic()
    {
        if (!VxDialog.Confirm("Updates ohne Rückfrage installieren?", "VortexUI installiert dann jedes geladene und geprüfte Update von selbst: sobald du fünf Minuten nicht am PC bist oder beim nächsten Start. Während Musik, Vollbildprogrammen, einem Discord-Anruf oder offenen Einstellungen wartet es.\n\nWiederherstellungspunkt und Rückkehr zur alten Version gelten weiter. Du kannst das unter „Updates & Versionen“ jederzeit wieder ändern.", "Ohne Rückfrage installieren")) return false;
        _host.Settings.Update(SettingsSection.None, s => s.Updates.AskBeforeInstall = false);
        Raise();
        return true;
    }

    private static bool ConfirmInstall(Release release) => VxDialog.Confirm($"VortexUI {release.Version} installieren?",
        "VortexUI wird dafür neu gestartet. Die Windows-Taskleiste ist kurz zu sehen, deine offenen Programme laufen weiter.\n\nVorher wird ein Wiederherstellungspunkt deiner Einstellungen angelegt. Startet die neue Version nicht, kommt die jetzige automatisch zurück.", "Neu starten und installieren");

    /// <summary>Übergibt an den Helfer und beendet VortexUI. Alle Prüfungen des Pakets wiederholt der Helfer unmittelbar vor dem Austausch.</summary>
    private bool Install(bool desktop)
    {
        if (Phase != UpdatePhase.Ready || Available is not { } release || release.File("exe") is not { } file) return false;
        return Hand(new UpdateJob { Kind = "exe", Package = PackagePath(release), Size = file.Size, Sha256 = file.Sha256, To = release.Version }, $"Vor dem Update auf {release.Version}", desktop);
    }

    private bool Hand(UpdateJob job, string reason, bool desktop)
    {
        var target = job.Target.Length > 0 ? job.Target : Environment.ProcessPath!;
        try
        {
            if (job.Kind != "config") ProbeWritable(Path.GetDirectoryName(target)!);
            _host.Settings.Flush();
            job.AppPid = Environment.ProcessId;
            job.Target = target;
            if (job.From.Length == 0) job.From = Current.ToString();
            job.Arguments = _host.Preview ? ["--preview"] : [desktop ? "--activate" : "--no-activate"];
            if (job.Kind != "config")
            {
                var point = RestorePoint.Create(job.From, reason).Folder;
                if (job.RestoreConfig) job.UndoPoint = point; else job.RestorePoint = point;
            }
            JsonStore.Save(VortexPaths.UpdateJob, job);
            var exe = AppFiles.PrepareGuard();
            using var helper = Process.Start(new ProcessStartInfo(exe, ["--update"]) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! });
            if (helper is null || helper.WaitForExit(400)) throw new UpdateException("Der Update-Helfer ließ sich nicht starten.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UpdateException or System.ComponentModel.Win32Exception)
        {
            Log.Error("Update übergeben", ex);
            Error = ex is UnauthorizedAccessException ? "VortexUI darf seinen eigenen Ordner nicht beschreiben. Lege die EXE an einen Ort, an dem du Schreibrechte hast." : ex.Message;
            Raise();
            return false;
        }
        Phase = UpdatePhase.Installing;
        Raise();
        _host.Ui(_host.Exit);
        return true;
    }

    private static void ProbeWritable(string folder)
    {
        var probe = Path.Combine(folder, $".vortexui-{Environment.ProcessId}.tmp");
        File.WriteAllText(probe, "");
        File.Delete(probe);
    }

    // ---------------------------------------------------------------- Zurück

    public static string? PreviousVersion
    {
        get
        {
            if (!File.Exists(VortexPaths.PreviousExe)) return null;
            return Version.TryParse(FileVersionInfo.GetVersionInfo(VortexPaths.PreviousExe).FileVersion, out var v) && Trim(v) != Current ? Trim(v).ToString() : null;
        }
    }

    /// <summary>Kehrt zur vorherigen Version zurück, mit den Einstellungen, die damals galten.</summary>
    public void ReturnToPrevious(string version)
    {
        var point = RestorePoint.List().FirstOrDefault(p => p.Version == version);
        if (!VxDialog.Confirm($"Zu VortexUI {version} zurückkehren?", (point is null ? "Zu dieser Version gibt es keinen Wiederherstellungspunkt, deine Einstellungen bleiben, wie sie sind." : $"Zusammen mit dem Programm kommen die Einstellungen vom {point.CreatedUtc.ToLocalTime():d. MMMM, HH:mm} Uhr zurück.")
            + $" Der jetzige Stand wird vorher gesichert.\n\nVortexUI wird dafür neu gestartet. Version {Current} wird übersprungen, bis du sie wieder anzeigst.", "Neu starten und zurückkehren")) return;
        try
        {
            // Der Platz für die vorherige Version wird gleich mit der jetzigen belegt.
            var package = Path.Combine(VortexPaths.Updates, "zurueck", "VortexUI.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(package)!);
            File.Copy(VortexPaths.PreviousExe, package, overwrite: true);
            Skip(Current.ToString());
            if (!Hand(new UpdateJob { Kind = "exe", Package = package, Size = new FileInfo(package).Length, Sha256 = UpdateFiles.Hash(package), To = version, RestorePoint = point?.Folder ?? "", RestoreConfig = true }, $"Vor der Rückkehr zu {version}", _host.HasDesktop))
                VxDialog.Info("Rückkehr nicht möglich", Error);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { VxDialog.Info("Rückkehr nicht möglich", ex.Message); }
    }

    public void RestoreConfiguration(RestorePoint point)
    {
        if (!VxDialog.Confirm("Einstellungen wiederherstellen?", $"Einstellungen, Layouts, eigene Widgets und Symbole kehren auf den Stand vom {point.CreatedUtc.ToLocalTime():d. MMMM yyyy, HH:mm} Uhr zurück. Der jetzige Stand wird vorher gesichert.\n\nVortexUI wird dafür neu gestartet.", "Neu starten und wiederherstellen")) return;
        HandConfiguration(point);
    }

    /// <summary>Übernimmt alles aus dem Datenordner eines anderen VortexUI, zum Beispiel der Originalversion.</summary>
    public void ImportConfiguration(string folder)
    {
        if (!VxDialog.Confirm("Daten importieren?", $"Einstellungen, Layouts, Timer, eigene Widgets und Symbole werden durch die Daten aus diesem Ordner ersetzt:\n{folder}\n\nDer jetzige Stand wird vorher gesichert. VortexUI wird dafür neu gestartet.", "Neu starten und importieren")) return;
        try { HandConfiguration(RestorePoint.Import(folder)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { VxDialog.Info("Import nicht möglich", ex.Message); }
    }

    private void HandConfiguration(RestorePoint point)
    {
        if (!Hand(new UpdateJob { Kind = "config", RestorePoint = point.Folder, To = Current.ToString() }, "", _host.HasDesktop)) VxDialog.Info("Wiederherstellen nicht möglich", Error);
    }

    // ---------------------------------------------------------------- Hinweis

    public void Skip(string version)
    {
        if (!State.Skipped.Contains(version)) State.Skipped.Add(version);
        State.Save();
        if (Phase == UpdatePhase.Ready && Available?.Version == version) { DeleteFolder(Path.Combine(VortexPaths.Updates, version)); Phase = UpdatePhase.Idle; }
        Raise();
    }

    public void Unskip(string version)
    {
        State.Skipped.Remove(version);
        State.Failed.Remove(version);
        if (State.RemindVersion == version) State.RemindVersion = "";
        State.Save();
        _notified = false;
        Raise();
        TryNotify();
    }

    public void RemindLater(TimeSpan delay)
    {
        if (Available is not { } release) return;
        (State.RemindVersion, State.RemindAfterUtc) = (release.Version, DateTime.UtcNow + delay);
        State.Save();
        _notified = false; // Läuft VortexUI bis dahin durch, erscheint der Hinweis ohne Neustart wieder.
    }

    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);

    /// <summary>Spiele, Vollbildvideos und Präsentationen werden nie unterbrochen. Der Hinweis kommt dann später.</summary>
    private bool IsBusy()
    {
        if (TestQuiet) return false;
        if (SHQueryUserNotificationState(out var state) == 0 && state is 2 or 3 or 4) return true;
        // Randlose Spiele und Videos meldet Windows nicht immer, und solange seine Taskleiste ausgeblendet ist, manchmal gar nichts.
        var front = Native.GetForegroundWindow();
        Native.GetWindowThreadProcessId(front, out var pid);
        return pid != Environment.ProcessId && Monitors.GetAll().Any(m => WindowActions.IsFullscreen(front, m.Bounds));
    }

    private void TryNotify()
    {
        if (_notified || _toast is not null || Phase is not (UpdatePhase.Idle or UpdatePhase.Ready) || Available is not { } release || !UpdatePolicy.ShouldNotify(Config, State, release.Version, DateTime.UtcNow) || IsBusy()) return;
        _notified = true;
        ShowToast(UpdateToast.Offer(_host));
    }

    private void ShowToast(UpdateToast toast)
    {
        _toast?.Close();
        _toast = toast;
        toast.Closed += (_, _) => { if (_toast == toast) _toast = null; };
        toast.Present();
    }

    public void ShowChanges(IReadOnlyList<Release> releases, string title = "Änderungsübersicht") => VxDialog.ShowForm(title, Ui.Column(18, [.. releases.Select(r => ReleaseNotes.Full(r))]));

    private void Raise() => Changed?.Invoke();

    // ---------------------------------------------------------------- Installer erkennen

    [DllImport("msi.dll", CharSet = CharSet.Unicode)] private static extern uint MsiEnumRelatedProductsW(string family, uint reserved, uint index, StringBuilder product);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] private static extern int MsiGetComponentPathW(string product, string component, StringBuilder path, ref uint length);

    /// <summary>Alle Orte, an denen der Installer VortexUI eingerichtet hat.</summary>
    private static List<string> Installed()
    {
        var found = new List<string>();
        try
        {
            var product = new StringBuilder(39);
            for (var i = 0u; MsiEnumRelatedProductsW(ProductFamily, 0, i, product) == 0; i++)
            {
                var length = 1024u;
                var path = new StringBuilder((int)length);
                if (MsiGetComponentPathW(product.ToString(), ProgramComponent, path, ref length) == 3) found.Add(path.ToString());
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { Log.Warn("Installer-Abfrage: " + ex.Message); }
        return found;
    }

    // ---------------------------------------------------------------- Umstieg

    /// <summary>
    /// Einmaliger Umstieg: Diese EXE wurde von Hand gestartet, und an anderer Stelle liegt ein älteres VortexUI, vielleicht noch ohne Update-Funktion.
    /// Auf Wunsch tauscht der Helfer jene Datei an ihrem Platz aus. Verknüpfungen, Autostart und Einstellungen gelten dadurch weiter.
    /// </summary>
    private bool RenewOlder(bool desktop, bool preview)
    {
        if (OlderCopy(preview) is not { } older) return false;
        var choice = VxDialog.Choose($"VortexUI {older.Version} auf {Current} aktualisieren?",
            $"Auf diesem PC ist schon VortexUI {older.Version} eingerichtet:\n{older.Path}\n\nEs lässt sich an seinem Platz erneuern. Einstellungen, Widgets, Themes, Layouts und Taskleiste bleiben erhalten, vorher wird ein Wiederherstellungspunkt angelegt. Spätere Updates kommen dann direkt in VortexUI, und diese Datei hier wird nicht mehr gebraucht.",
            ("Nur diese Datei starten", "CardButton"), ("Jetzt aktualisieren", "AccentButton"));
        if (choice != 1)
        {
            if (choice == 0) { State.KeepOlder.Add(older.Path); State.Save(); }
            return false;
        }
        var own = Environment.ProcessPath!;
        if (Hand(new UpdateJob { Kind = "exe", Target = older.Path, From = older.Version.ToString(), Package = own, Size = new FileInfo(own).Length, Sha256 = UpdateFiles.Hash(own), To = Current.ToString() }, $"Vor dem Umstieg auf {Current}", desktop)) return true;
        VxDialog.Info("Aktualisieren nicht möglich", Error + "\n\nVortexUI startet jetzt aus dieser Datei. Das ältere bleibt unverändert.");
        return false;
    }

    private (string Path, Version Version)? OlderCopy(bool preview)
    {
        string?[] places = [Program.Replaced, .. Installed(), Autostart.Target, AppCatalog.ShortcutTarget(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "VortexUI.lnk"))];
        foreach (var path in places.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (path.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(path).Equals("VortexUI.exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(path) || State.KeepOlder.Contains(path, StringComparer.OrdinalIgnoreCase)) continue;
            var info = FileVersionInfo.GetVersionInfo(path);
            if (info.ProductName != "VortexUI" || !Version.TryParse(info.FileVersion, out var version) || Trim(version) >= Current) continue;
            Log.Info($"Älteres VortexUI {Trim(version)} gefunden: {path}");
            // Eine Vorschau darf nur anbieten, was sie selbst abgelöst hat, nicht das eingerichtete VortexUI.
            if (!preview || path == Program.Replaced) return (path, Trim(version));
        }
        return null;
    }

    public void Dispose()
    {
        _timer.Stop();
        _download?.Cancel();
        _toast?.Close();
    }
}

/// <summary>Stellt Änderungen einer Version dar, im Hinweis, auf der Seite und in der Übersicht gleich.</summary>
public static class ReleaseNotes
{
    private static readonly Lazy<IReadOnlyList<Release>> LazyHistory = new(() =>
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("versionen.json")!;
        return System.Text.Json.JsonSerializer.Deserialize<List<Release>>(stream, JsonStore.Options)!.OrderByDescending(r => r.Number).ToList();
    });

    /// <summary>Verlauf aller Versionen bis zur laufenden, die neueste zuerst.</summary>
    public static IReadOnlyList<Release> History => LazyHistory.Value;

    public static string Name(ReleaseKind kind) => kind switch { ReleaseKind.Major => "Neue Hauptversion", ReleaseKind.Feature => "Neue Funktionen", ReleaseKind.Fix => "Fehlerbehebungen", ReleaseKind.Security => "Sicherheitsupdate", _ => "Kleine Verbesserungen" };

    private static (string Glyph, string Name) Look(ChangeKind kind) => kind switch { ChangeKind.New => ("\uE710", "Neu"), ChangeKind.Improved => ("\uE74A", "Verbessert"), ChangeKind.Fixed => ("\uE73E", "Behoben"), _ => ("\uEA18", "Sicherheit") };

    public static UIElement List(IEnumerable<ReleaseChange> changes, double size = 13)
    {
        var panel = new StackPanel();
        foreach (var change in changes)
        {
            var (glyph, name) = Look(change.Kind);
            var text = Ui.Text(change.Text, size);
            (text.TextWrapping, text.TextTrimming, text.LineHeight) = (TextWrapping.Wrap, TextTrimming.None, size * 1.45);
            var icon = Ui.Glyph(glyph, size - 1, "AccentBrightBrush");
            (icon.VerticalAlignment, icon.Margin, icon.ToolTip) = (VerticalAlignment.Top, new Thickness(0, 4, 10, 0), name);
            panel.Children.Add(Ui.Columns((Ui.Auto, icon), (Ui.Star, text)).With(g => g.Margin = new Thickness(0, 2, 0, 2)));
        }
        return panel;
    }

    /// <summary>Nach Art geordnet: Neue Funktionen, Verbesserungen, Bugfixes.</summary>
    /// <param name="each">Höchstens so viele je Gruppe, der Rest wird gezählt.</param>
    public static UIElement Groups(IReadOnlyList<ReleaseChange> changes, double size = 13, int each = int.MaxValue)
    {
        var panel = new StackPanel();
        foreach (var (kind, name) in new[] { (ChangeKind.Security, "Sicherheit"), (ChangeKind.New, "Neue Funktionen"), (ChangeKind.Improved, "Verbesserungen"), (ChangeKind.Fixed, "Bugfixes") })
        {
            var group = changes.Where(c => c.Kind == kind).ToList();
            if (group.Count == 0) continue;
            panel.Children.Add(Ui.Text(name, size - 1, "TextDimBrush", FontWeights.SemiBold).With(t => t.Margin = new Thickness(0, panel.Children.Count == 0 ? 0 : 10, 0, 2)));
            // Eine einzelne übrige Zeile wird gezeigt statt gezählt.
            var shown = group.Count <= each + 1 ? group.Count : each;
            panel.Children.Add(List(group.Take(shown), size));
            if (shown < group.Count) panel.Children.Add(Ui.Text($"und {group.Count - shown} weitere", size - 1, "TextFaintBrush").With(t => t.Margin = new Thickness(size + 9, 1, 0, 0)));
        }
        return panel;
    }

    public static UIElement Full(Release release) => Ui.Column(6,
        Ui.Row(10, Ui.Text("Version " + release.Version, 16, weight: FontWeights.SemiBold), Badge(Name(release.Kind), release.Kind == ReleaseKind.Security)),
        Ui.Text(Date(release) + (release.Title.Length > 0 ? " · " + release.Title : ""), 12, "TextFaintBrush"), Groups(release.Changes));

    public static string Date(Release release) => release.Date.ToString("d. MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("de-DE"));

    public static Border Badge(string text, bool strong = false) => new Border { Child = Ui.Text(text, 11, weight: FontWeights.SemiBold), Padding = new Thickness(9, 3, 9, 3), CornerRadius = new CornerRadius(9), VerticalAlignment = VerticalAlignment.Center }
        .Res(Border.BackgroundProperty, strong ? "AccentGradient" : "AccentSoftBrush");
}

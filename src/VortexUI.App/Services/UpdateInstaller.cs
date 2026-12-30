using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;

namespace VortexUI.App;

/// <summary>
/// Austausch der EXE unter Windows. Geladen wird möglichst nur der Unterschied zur vorhandenen EXE. Ausgetauscht wird immer die EXE an ihrem Platz,
/// auch wenn sie ein Installer dorthin gebracht hat.
/// </summary>
public sealed partial class UpdateService
{
    private const string PackageKind = "exe", PackageName = "VortexUI.exe";
    private const string ProductFamily = "{5C0E7A34-9B1D-4F62-A8C7-2D3E91F4B6A8}", ProgramComponent = "{E1B7C6D2-3A58-4C0F-9D41-7F20A6C5B913}";

    private int _healthTicks;
    private string _ownHash = "";

    private static InstallKind DetectKind() => !AppFiles.IsSingleFile ? InstallKind.Folder : Installed().Contains(Environment.ProcessPath!, StringComparer.OrdinalIgnoreCase) ? InstallKind.Installer : InstallKind.SingleFile;
    public string KindName => Kind switch { InstallKind.Installer => "Mit dem Installer eingerichtet", InstallKind.Folder => "Ordner mit Begleitdateien", _ => "Einzelne EXE" };

    private async Task<IReadOnlyList<ReleaseFile>> ChooseAsync(Release release)
    {
        if (_ownHash.Length == 0) _ownHash = await Task.Run(() => UpdateFiles.Hash(Environment.ProcessPath!));
        return release.Packages(_ownHash);
    }

    private static TimeSpan IdleTime()
    {
        var last = new LastInput { Size = 8 };
        return GetLastInputInfo(ref last) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - last.Time)) : TimeSpan.Zero;
    }

    /// <summary>Liefert true, wenn VortexUI sich für eine bereits genehmigte Installation sofort wieder beendet.</summary>
    public bool Begin(StartOptions options, bool wantsDesktop)
    {
        if (options is { UpdatedFrom: null, Safe: false, Recovered: false, Autostart: false })
        {
            if (Kind == InstallKind.SingleFile && RenewOlder(options.Activate || wantsDesktop, options.Preview > 0)) return true;
            if (Kind == InstallKind.Installer && options.Preview == 0) RenewAutostart();
        }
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
        _fresh = true;
        var timer = new DispatcherTimer(DispatcherPriority.Background, _host.Dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            if (++_healthTicks < 4 || wantsDesktop && !_host.HasDesktop) return;
            timer.Stop();
            _fresh = false;
            Program.Signal(Ipc.HealthyEvent);
            Log.Info($"Update von {from} auf {Current} erfolgreich.");
            ShowToast(UpdateToast.Updated(_host, from));
        };
        timer.Start();
    }

    [StructLayout(LayoutKind.Sequential)] private struct LastInput { public uint Size, Time; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput info);

    private static void ReplaceByHand() => VxDialog.Info("Automatisches Update nicht möglich", "Diese Ausgabe besteht aus einem Ordner mit mehreren Dateien. Lade bitte die neue Version aus der Release-Quelle und ersetze den Ordner von Hand.");

    private static bool IsMetered(string source)
    {
        if (UpdatePolicy.IsFolder(source)) return false;
        try { return Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile()?.GetConnectionCost().NetworkCostType is Windows.Networking.Connectivity.NetworkCostType.Fixed or Windows.Networking.Connectivity.NetworkCostType.Variable; }
        catch (COMException) { return false; }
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

    private void HandConfiguration(RestorePoint point)
    {
        if (!Hand(new UpdateJob { Kind = "config", RestorePoint = point.Folder, To = Current.ToString() }, "", _host.HasDesktop)) VxDialog.Info("Wiederherstellen nicht möglich", Error);
    }

    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);

    /// <summary>Spiele, Vollbildvideos und Präsentationen werden nie unterbrochen. Der Hinweis kommt dann später.</summary>
    internal bool IsBusy()
    {
        if (TestQuiet) return false;
        if (SHQueryUserNotificationState(out var state) == 0 && state is 2 or 3 or 4) return true;
        // Randlose Spiele und Videos meldet Windows nicht immer, und solange seine Taskleiste ausgeblendet ist, manchmal gar nichts.
        var front = Native.GetForegroundWindow();
        Native.GetWindowThreadProcessId(front, out var pid);
        return pid != Environment.ProcessId && Monitors.GetAll().Any(m => WindowActions.IsFullscreen(front, m.Bounds));
    }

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

    /// <summary>
    /// Der Installer legt VortexUI an seinen eigenen Ort. Startete bisher eine einzelne EXE beim Anmelden, wäre am nächsten Tag wieder die alte Version da.
    /// </summary>
    private void RenewAutostart()
    {
        if (Autostart.Target is not { } path || Older(path) is not { } version) return;
        var choice = VxDialog.Choose("Beim Anmelden die neue Version starten?",
            $"Beim Anmelden startet auf diesem PC noch VortexUI {version}:\n{path}\n\nKünftig kann das die neu installierte Version {Current} übernehmen. Die ältere Datei bleibt liegen und wird danach nicht mehr gebraucht.",
            ("So lassen", "CardButton"), ("Neue Version starten", "AccentButton"));
        if (choice == 0) { State.KeepOlder.Add(path); State.Save(); }
        if (choice != 1) return;
        try { Autostart.Set(true); }
        catch (Exception ex) { Log.Error("Autostart", ex); VxDialog.Info("Nicht möglich", "Windows hat den Eintrag für den Start beim Anmelden abgelehnt: " + ex.Message); }
    }

    /// <summary>Version eines älteren VortexUI an anderer Stelle. Null, wenn dort keines liegt oder es so bleiben soll.</summary>
    private Version? Older(string path)
    {
        if (path.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) || !File.Exists(path) || State.KeepOlder.Contains(path, StringComparer.OrdinalIgnoreCase)) return null;
        var info = FileVersionInfo.GetVersionInfo(path);
        return UpdatePolicy.OlderCopy(path, info.ProductName, info.FileVersion, Current);
    }

    private (string Path, Version Version)? OlderCopy(bool preview)
    {
        string?[] places = [Program.Replaced, .. Installed(), Autostart.Target, AppCatalog.ShortcutTarget(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "VortexUI.lnk"))];
        foreach (var path in places.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (Older(path) is not { } version) continue;
            Log.Info($"Älteres VortexUI {version} gefunden: {path}");
            // Eine Vorschau darf nur anbieten, was sie selbst abgelöst hat, nicht das eingerichtete VortexUI.
            if (!preview || path == Program.Replaced) return (path, version);
        }
        return null;
    }
}

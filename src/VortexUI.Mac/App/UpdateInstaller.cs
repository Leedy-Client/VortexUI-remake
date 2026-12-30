using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace VortexUI.App;

/// <summary>
/// Austausch des Programmpakets auf dem Mac. VortexUI lädt das ZIP selbst und prüft es gegen die signierte Liste, macOS verlangt dabei keine Freigabe
/// wie nach einem Download im Browser. Getauscht wird von einem kleinen Skript, sobald VortexUI beendet ist. Meldet sich die neue Fassung nicht,
/// holt es die alte zurück.
/// </summary>
public sealed partial class UpdateService
{
    private static readonly string PackageKind = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "mac-arm64" : "mac-x64";
    private const string PackageName = "VortexUI-Mac.zip", DownloadPage = "https://github.com/zqmv3/VortexUI-remake/releases/latest";

    private static readonly string Bundle = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..")));
    private static string Previous => Path.Combine(VortexPaths.Updates, "vorher", "VortexUI.app");
    private static string Alive => Path.Combine(VortexPaths.Updates, "laeuft");

    [DllImport("libc")] private static extern int access(string path, int mode);
    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")] private static extern double CGEventSourceSecondsSinceLastEventType(int state, uint type);

    /// <summary>Ersetzen lässt sich nur ein Paket an seinem festen Platz. Aus dem Download-Ordner startet macOS eine schreibgeschützte Kopie.</summary>
    private static InstallKind DetectKind() => ObjC.Available && Bundle.EndsWith(".app", StringComparison.OrdinalIgnoreCase) && access(Bundle, 2 /* schreiben */) == 0 && access(Path.GetDirectoryName(Bundle)!, 2) == 0
        ? InstallKind.SingleFile : InstallKind.Folder;
    public string KindName => Kind == InstallKind.Folder ? "Programm für macOS, nicht im Ordner „Programme“" : "Programm für macOS";
    private static Task<IReadOnlyList<ReleaseFile>> ChooseAsync(Release release) => Task.FromResult<IReadOnlyList<ReleaseFile>>(release.File(PackageKind) is { } file ? [file] : []);

    /// <summary>Liefert true, wenn VortexUI sich für eine bereits genehmigte Installation sofort wieder beendet.</summary>
    public bool Begin(StartOptions options, bool wantsDesktop)
    {
        var outcome = UpdateOutcome.Take();
        if (options.UpdatedFrom is { } from) WatchHealth(from, wantsDesktop);
        else if (outcome is null) FindReady();
        else if (!outcome.Success && !State.Failed.Contains(outcome.To)) { State.Failed.Add(outcome.To); State.Save(); }
        if (Phase == UpdatePhase.Ready && !Config.AskBeforeInstall && !options.Safe && Install(options.Activate || wantsDesktop)) return true;
        if (outcome is not null) _host.Ui(() => ShowOutcome(outcome));
        _timer.Start();
        return false;
    }

    private bool _fresh;

    /// <summary>Das Lebenszeichen kommt erst, wenn die Oberfläche einige Sekunden läuft und der Desktop wirklich steht.</summary>
    private void WatchHealth(string from, bool wantsDesktop)
    {
        _fresh = true;
        var ticks = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            if (++ticks < 4 || wantsDesktop && !_host.HasDesktop) return;
            timer.Stop();
            ConfirmHealth();
            Log.Info($"Update von {from} auf {Current} erfolgreich.");
            ShowToast(UpdateToast.Updated(_host, from));
        };
        timer.Start();
    }

    /// <summary>Auch wer die neue Fassung sofort wieder beendet, hat sie gesehen. Dann kommt nicht die alte zurück.</summary>
    public void ConfirmHealth()
    {
        if (!_fresh) return;
        _fresh = false;
        try { File.WriteAllText(Alive, ""); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Lebenszeichen: " + ex.Message); }
    }

    private static TimeSpan IdleTime() => ObjC.Available ? TimeSpan.FromSeconds(CGEventSourceSecondsSinceLastEventType(0, uint.MaxValue)) : TimeSpan.Zero;
    private static bool IsMetered(string source) => false;
    internal bool IsBusy() => DesktopWindow.FullscreenInFront();

    private async Task FetchPackageAsync(string source, ReleaseFile package, ReleaseFile full, string part, CancellationToken token)
    {
        await CopyAsync(UpdatePolicy.Resolve(source, package.Url), part, package.Size, 1, token);
        if (!UpdateFiles.Matches(part, package.Size, package.Sha256)) throw new UpdateException("Die geladene Datei stimmt nicht mit der signierten Prüfsumme überein. Sie wurde gelöscht.");
    }

    private bool Install(bool desktop)
    {
        if (Phase != UpdatePhase.Ready || Available is not { } release || release.File(PackageKind) is not { } file) return false;
        var package = PackagePath(release);
        try
        {
            // Zwischen Download und Austausch kann Zeit vergangen sein, deshalb zählt nur diese Prüfung.
            if (!UpdateFiles.Matches(package, file.Size, file.Sha256)) throw new UpdateException("Die heruntergeladene Datei wurde nach der Prüfung verändert oder beschädigt. Sie wurde nicht installiert.");
            var fresh = Unpack(package);
            _host.Settings.Flush();
            RestorePoint.Create(Current.ToString(), $"Vor dem Update auf {release.Version}");
            Swap(fresh, release.Version, desktop);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UpdateException or InvalidDataException or System.ComponentModel.Win32Exception)
        {
            Log.Error("Update installieren", ex);
            Error = ex.Message;
            Raise();
            return false;
        }
        Phase = UpdatePhase.Installing;
        Raise();
        _host.Ui(_host.Exit);
        return true;
    }

    /// <summary>Entpackt das Programm neben das ZIP. Die Rechte zum Ausführen setzt .NET auf dem Mac nach den Angaben im ZIP.</summary>
    internal static string Unpack(string package)
    {
        var folder = Path.Combine(Path.GetDirectoryName(package)!, "neu");
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        ZipFile.ExtractToDirectory(package, folder);
        var fresh = Path.Combine(folder, "VortexUI.app");
        return File.Exists(Path.Combine(fresh, "Contents", "MacOS", "VortexUI")) ? fresh : throw new UpdateException("Das geladene Paket enthält kein vollständiges Programm.");
    }

    /// <summary>
    /// $1 Prozess, $2 VortexUI.app, $3 neue Fassung, $4 Platz für die jetzige, $5 Lebenszeichen, $6 Meldung für den Fehlschlag, $7 ihr Ziel, $8 und $9 Startangaben.
    /// Bis die neue läuft, wird die jetzige nur an Ort und Stelle umbenannt. Das gelingt ganz oder gar nicht, anders als eine Kopie auf ein anderes Laufwerk.
    /// </summary>
    internal static readonly string SwapScript = """
        while kill -0 "$1" 2>/dev/null; do sleep 0.2; done
        rm -rf "$5" "$2.alt"
        if mv "$2" "$2.alt"; then
          if mv "$3" "$2" && /usr/bin/open -n "$2" --args "$8" "$9"; then
            wait=0
            while [ $wait -lt 90 ]; do
              if [ -e "$5" ]; then
                rm -rf "$4"; mkdir -p "$(dirname "$4")"
                mv "$2.alt" "$4" || rm -rf "$2.alt" "$4"
                exit 0
              fi
              wait=$((wait+1)); sleep 1
            done
          fi
          pkill -f "$2/Contents/MacOS/VortexUI"; sleep 1
          rm -rf "$2"; mv "$2.alt" "$2"
        fi
        mv "$6" "$7"
        exec /usr/bin/open -n "$2" --args "$8"
        """.ReplaceLineEndings("\n"); // Diese Datei hat Zeilenenden von Windows, daran scheitert die Shell.

    private static void Swap(string fresh, string to, bool desktop)
    {
        var failure = Path.Combine(VortexPaths.Updates, "fehlschlag.json");
        JsonStore.Save(failure, new UpdateOutcome { Kind = "app", From = Current.ToString(), To = to, Message = "Die neue Version ließ sich nicht starten. Die bisherige ist wieder da." });
        Process.Start(new ProcessStartInfo("/bin/sh", ["-c", SwapScript, "sh", Environment.ProcessId.ToString(), Bundle, fresh, Previous, Alive, failure, VortexPaths.UpdateOutcome, desktop ? "--activate" : "--no-activate", "--updated=" + Current]) { UseShellExecute = false });
    }

    // ---------------------------------------------------------------- Zurück

    public static string? PreviousVersion
    {
        get
        {
            var info = Path.Combine(Previous, "Contents", "Info.plist");
            return File.Exists(info) && Regex.Match(File.ReadAllText(info), @"<key>CFBundleShortVersionString</key>\s*<string>([\d.]+)</string>") is { Success: true } m && m.Groups[1].Value != Current.ToString() ? m.Groups[1].Value : null;
        }
    }

    /// <summary>Kehrt zur vorherigen Version zurück, mit den Einstellungen, die damals galten.</summary>
    public void ReturnToPrevious(string version)
    {
        var point = RestorePoint.List().FirstOrDefault(p => p.Version == version);
        if (!VxDialog.Confirm($"Zu VortexUI {version} zurückkehren?", (point is null ? "Zu dieser Version gibt es keinen Wiederherstellungspunkt, deine Einstellungen bleiben, wie sie sind." : $"Zusammen mit dem Programm kommen die Einstellungen vom {point.CreatedUtc.ToLocalTime():d. MMMM yyyy, HH:mm} Uhr zurück.")
            + $" Der jetzige Stand wird vorher gesichert.\n\nVortexUI wird dafür neu gestartet. Version {Current} wird übersprungen, bis du sie wieder anzeigst.", "Neu starten und zurückkehren")) return;
        try
        {
            // Der Platz für die vorherige Version wird gleich mit der jetzigen belegt.
            var fresh = Path.Combine(VortexPaths.Updates, "zurueck", "VortexUI.app");
            if (Directory.Exists(fresh)) Directory.Delete(fresh, true);
            Directory.CreateDirectory(Path.GetDirectoryName(fresh)!);
            Directory.Move(Previous, fresh);
            Skip(Current.ToString());
            var desktop = _host.HasDesktop;
            _host.Settings.Dispose(); // Ab jetzt schreibt niemand mehr eigene Werte zurück.
            RestorePoint.Create(Current.ToString(), $"Vor der Rückkehr zu {version}", spare: point?.Folder);
            if (point is not null) RestorePoint.Restore(point.Folder);
            Swap(fresh, version, desktop);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { Log.Error("Rückkehr", ex); VxDialog.Info("Rückkehr nicht möglich", ex.Message); return; }
        Environment.Exit(0);
    }

    private static void ReplaceByHand()
    {
        if (VxDialog.Confirm("Neue Version laden?", "Der Browser öffnet die Download-Seite. Beende danach VortexUI und ziehe die neue Fassung in den Ordner „Programme“. Deine Einstellungen bleiben erhalten, und ab dann aktualisiert sich VortexUI von selbst.", "Download-Seite öffnen")) Launcher.Open(DownloadPage);
    }

    /// <summary>Ersetzt die Einstellungen durch einen gesicherten Stand und startet neu, damit nichts Altes zurückgeschrieben wird.</summary>
    private void HandConfiguration(RestorePoint point)
    {
        try
        {
            _host.Settings.Dispose();
            RestorePoint.Create(Current.ToString(), "Vor dem Wiederherstellen", spare: point.Folder);
            if (!RestorePoint.Restore(point.Folder)) throw new IOException("Der gesicherte Stand ist unvollständig.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Wiederherstellen", ex);
            VxDialog.Info("Wiederherstellen nicht möglich", ex.Message);
        }
        Program.Restart(_host.HasDesktop);
    }
}

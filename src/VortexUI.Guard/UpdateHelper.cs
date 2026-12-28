using System.Diagnostics;
using VortexUI.Core;
using VortexUI.Platform;

namespace VortexUI.Guard;

/// <summary>
/// Tauscht VortexUI aus, während es nicht läuft. Reihenfolge: warten, Paket erneut prüfen, alte Version sichern, austauschen, starten,
/// auf das Lebenszeichen der neuen Version warten. Bleibt es aus, kommen alte Version und alte Einstellungen zurück.
/// Wird auch in VortexUI.exe übersetzt und darf deshalb nichts von der Oberfläche benutzen.
/// </summary>
internal static class UpdateHelper
{
    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(60), StartTimeout = TimeSpan.FromSeconds(100);

    internal static int Run()
    {
        var job = UpdateJob.Load();
        if (job.Kind.Length == 0 || job.Target.Length == 0) { Log.Warn("Update-Helfer ohne Auftrag gestartet."); return 2; }
        job.HelperPid = Environment.ProcessId;
        JsonStore.Save(VortexPaths.UpdateJob, job);
        Log.Info($"Update-Helfer: {job.Kind} {job.From} -> {job.To}, Ziel {job.Target}");
        try
        {
            if (!WaitForExit(job.AppPid)) { Finish(job, false, "VortexUI hat sich nicht rechtzeitig beendet. Es wurde nichts verändert."); return 1; }
            return job.Kind == "config" ? RestoreConfiguration(job) : Replace(job);
        }
        catch (Exception ex)
        {
            Log.Error("Update-Helfer", ex);
            Finish(job, false, "Das Update wurde wegen eines unerwarteten Fehlers abgebrochen: " + ex.Message);
            Launch(job, []);
            return 1;
        }
        finally
        {
            foreach (var file in new[] { VortexPaths.UpdateJob, VortexPaths.UpdateJob + ".bak" })
                try { File.Delete(file); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static int RestoreConfiguration(UpdateJob job)
    {
        RestorePoint.Create(job.From, "Vor dem Wiederherstellen", spare: job.RestorePoint);
        var done = RestorePoint.Restore(job.RestorePoint);
        Finish(job, done, done ? "Die Einstellungen aus dem Wiederherstellungspunkt sind wieder aktiv." : "Der Wiederherstellungspunkt ist unvollständig. Deine Einstellungen wurden nicht verändert.");
        Launch(job, []);
        return done ? 0 : 1;
    }

    private static int Replace(UpdateJob job)
    {
        // Zwischen Download und Austausch kann Zeit vergangen sein, deshalb zählt nur diese Prüfung.
        if (!UpdateFiles.Matches(job.Package, job.Size, job.Sha256))
        {
            Finish(job, false, "Die heruntergeladene Datei wurde nach der Prüfung verändert oder beschädigt. Sie wurde nicht installiert.");
            Launch(job, []);
            return 1;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(VortexPaths.PreviousExe)!);
        UpdateFiles.ReplaceFile(job.Target, VortexPaths.PreviousExe, UpdateFiles.Hash(job.Target));

        using var healthy = new EventWaitHandle(false, EventResetMode.ManualReset, Ipc.HealthyEvent);
        Process? process = null;
        string problem;
        try
        {
            UpdateFiles.ReplaceFile(job.Package, job.Target, job.Sha256);
            if (job.RestoreConfig && job.RestorePoint.Length > 0) RestorePoint.Restore(job.RestorePoint);
            process = Launch(job, ["--updated=" + job.From]);
            if (process is null) problem = "Die neue Version ließ sich nicht starten.";
            else if (IsHealthy(process, healthy))
            {
                Finish(job, true, "");
                TryDelete(Path.GetDirectoryName(job.Package)!);
                return 0;
            }
            else problem = process.HasExited ? $"Die neue Version hat sich beim Start beendet (Code {process.ExitCode})." : "Die neue Version hat nach dem Start nicht reagiert.";
        }
        catch (UpdateException ex) { problem = ex.Message; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { problem = "Die Programmdatei ließ sich nicht austauschen: " + ex.Message; }

        Log.Warn("Update wird zurückgenommen: " + problem);
        RollBack(job, process);
        Finish(job, false, problem);
        Launch(job, []);
        return 1;
    }

    private static bool WaitForExit(int pid)
    {
        try { using var process = Process.GetProcessById(pid); return process.WaitForExit(ExitTimeout); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return true; } // Schon beendet.
    }

    private static Process? Launch(UpdateJob job, string[] extra)
    {
        try { return Process.Start(new ProcessStartInfo(job.Target, [.. extra, .. job.Arguments]) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(job.Target)! }); }
        catch (System.ComponentModel.Win32Exception ex) { Log.Error("Start nach dem Update", ex); return null; }
    }

    private static bool IsHealthy(Process process, EventWaitHandle healthy)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < StartTimeout)
        {
            if (healthy.WaitOne(250)) return true;
            if (process.HasExited) return process.ExitCode == 0; // Der Benutzer hat VortexUI sofort wieder geschlossen.
        }
        return false;
    }

    private static void RollBack(UpdateJob job, Process? process)
    {
        try { if (process is { HasExited: false }) { process.Kill(); process.WaitForExit(5000); } }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { Log.Warn("Beenden der neuen Version: " + ex.Message); }
        if (SessionState.Load().Active) ExplorerTaskbar.Restore();
        UpdateFiles.ReplaceFile(VortexPaths.PreviousExe, job.Target, UpdateFiles.Hash(VortexPaths.PreviousExe));
        // War das Ziel die Rückkehr zu einer alten Version, gelten die Einstellungen von direkt davor.
        var point = job.UndoPoint.Length > 0 ? job.UndoPoint : job.RestorePoint;
        if (point.Length > 0 && !RestorePoint.Restore(point)) Log.Warn("Der Wiederherstellungspunkt fehlt, die Einstellungen bleiben, wie sie sind.");
        var state = UpdateState.Load();
        if (!state.Failed.Contains(job.To)) state.Failed.Add(job.To);
        state.Save();
        CrashHistory.Clear(); // Die Abstürze gehörten zur neuen Version.
    }

    private static void Finish(UpdateJob job, bool success, string message)
    {
        Log.Info(success ? $"Update auf {job.To} abgeschlossen." : "Update fehlgeschlagen: " + message);
        if (success && message.Length == 0) return; // Den Erfolg meldet die neue Version selbst.
        JsonStore.Save(VortexPaths.UpdateOutcome, new UpdateOutcome { Kind = job.Kind, Success = success, From = job.From, To = job.To, Message = message });
    }

    private static void TryDelete(string folder)
    {
        if (!Path.GetFullPath(folder).StartsWith(Path.GetFullPath(VortexPaths.Updates) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return;
        if (folder.Equals(Path.GetDirectoryName(VortexPaths.PreviousExe), StringComparison.OrdinalIgnoreCase)) return;
        try { Directory.Delete(folder, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

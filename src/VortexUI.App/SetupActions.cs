using System.Diagnostics;

namespace VortexUI.App;

/// <summary>
/// Aufrufe des Windows-Installers. Er kann eine laufende EXE weder ersetzen noch löschen, und die Windows-Taskleiste muss vorher zurück sein.
/// Betroffen ist immer nur das VortexUI aus dem eigenen Ordner, eine Kopie an anderer Stelle läuft weiter.
/// </summary>
internal static class SetupActions
{
    /// <summary>--setup-stop: vor Aktualisieren, Reparieren und Entfernen.</summary>
    public static int Stop()
    {
        var running = Running().Where(IsOwn).ToList();
        if (running.Count == 0) return 0;
        Log.Info("Installer: VortexUI wird für Änderungen beendet.");
        Program.Signal(Ipc.ExitEvent);
        // Kein hartes Beenden: Der Wächter hielte das für einen Absturz und würde VortexUI neu starten.
        var clock = Stopwatch.StartNew();
        var ended = running.All(p => p.WaitForExit((int)Math.Max(0, 15000 - clock.ElapsedMilliseconds)));
        if (!ended) Log.Warn("Installer: VortexUI hat sich nicht beendet.");
        return ended ? 0 : 1;
    }

    /// <summary>--setup-remove: räumt weg, was VortexUI außerhalb seines Ordners angelegt hat. Einstellungen und Layouts bleiben.</summary>
    public static int Remove()
    {
        var code = Stop();
        try { if (Autostart.IsEnabled) Autostart.Set(false); } catch (Exception ex) { Log.Error("Installer: Autostart", ex); }
        if (Running().Count > 0) return code; // Eine andere Kopie benutzt die gemeinsamen Dateien noch.
        if (SessionState.Load().Active) ExplorerTaskbar.Restore();
        // Der Wächter schließt erst kurz nach VortexUI.
        foreach (var folder in new[] { VortexPaths.Program, VortexPaths.Updates })
            for (var attempt = 0; attempt < 12 && Directory.Exists(folder); attempt++)
                try { Directory.Delete(folder, true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(500); }
        Log.Info("Installer: VortexUI wurde entfernt, Einstellungen bleiben erhalten.");
        return code;
    }

    private static List<Process> Running()
    {
        var session = Process.GetCurrentProcess().SessionId;
        return [.. Process.GetProcessesByName("VortexUI").Where(p => p.Id != Environment.ProcessId && p.SessionId == session)];
    }

    private static bool IsOwn(Process process)
    {
        try { return process.MainModule!.FileName.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
    }
}

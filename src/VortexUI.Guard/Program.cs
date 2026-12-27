using System.Diagnostics;
using VortexUI.Core;
using VortexUI.Platform;

namespace VortexUI.Guard;

/// <summary>
/// Überwacht VortexUI von außen und garantiert, dass der Windows-Desktop erreichbar bleibt:
/// 1. Absturz oder Beenden im Task-Manager: Taskleiste wiederherstellen.
/// 2. Eingefrorene Oberfläche: Taskleiste wiederherstellen, dann VortexUI beenden.
/// 3. Notfall-Tastenkombination: funktioniert auch, wenn VortexUI selbst nicht mehr reagiert.
/// Aufruf: VortexGuard.exe --pid &lt;PID&gt; --app &lt;Pfad zu VortexUI.exe&gt;   oder   VortexGuard.exe --restore
/// Diese Datei wird auch in VortexUI.exe übersetzt. Darf deshalb nichts von der Oberfläche benutzen.
/// </summary>
internal static class Program
{
    private const int HotkeyId = 1;
    private static string _appPath = Path.Combine(AppContext.BaseDirectory, "VortexUI.exe");

    [STAThread]
    internal static int Main(string[] args)
    {
        Log.Init("waechter");
        try
        {
            if (Array.IndexOf(args, "--app") is >= 0 and var at && at + 1 < args.Length) _appPath = args[at + 1];
            if (args.Contains("--restore")) return RestoreNow();
            if (args.Contains("--update")) { Log.Init("update"); return UpdateHelper.Run(); }
            var index = Array.IndexOf(args, "--pid");
            if (index < 0 || index + 1 >= args.Length || !int.TryParse(args[index + 1], out var pid)) return 2;
            Watch(pid);
            return 0;
        }
        catch (Exception ex)
        {
            Log.Error("Wächter", ex);
            ExplorerTaskbar.Restore();
            return 1;
        }
    }

    /// <summary>Manuelle Wiederherstellung per Doppelklick auf "Windows-Taskleiste wiederherstellen.cmd".</summary>
    private static int RestoreNow()
    {
        Log.Info("Manuelle Wiederherstellung.");
        var apps = Process.GetProcessesByName("VortexUI").Where(p => p.Id != Environment.ProcessId).ToArray();
        RequestExit();
        foreach (var app in apps) StopProcess(app, 4000);
        var done = ExplorerTaskbar.Restore();
        RestoreApps();
        return done ? 0 : 1;
    }

    private static void Watch(int pid)
    {
        Process app;
        try { app = Process.GetProcessById(pid); }
        catch (ArgumentException) { FinishAfterExit(); return; }

        using var heartbeat = new EventWaitHandle(true, EventResetMode.AutoReset, Ipc.HeartbeatEvent(pid));
        var settings = JsonStore.Load<VortexSettings>(VortexPaths.Settings);
        settings.Normalize();
        RegisterEmergency(settings);
        Log.Info($"Wächter überwacht Prozess {pid}.");

        var handles = new[] { app.Handle };
        var lastBeat = Environment.TickCount64;
        var lastLoop = lastBeat;
        while (true)
        {
            var wait = Native.MsgWaitForMultipleObjectsEx(1, handles, 2000, 0x04FF /* QS_ALLINPUT */, 4 /* INPUTAVAILABLE */);
            if (wait == 0) { FinishAfterExit(); return; }

            while (Native.PeekMessage(out var msg, 0, 0, 0, 1))
            {
                if (msg.Message == Native.WM_HOTKEY && msg.WParam == HotkeyId) { Emergency(app); return; }
                Native.TranslateMessage(ref msg);
                Native.DispatchMessage(ref msg);
            }

            var now = Environment.TickCount64;
            // Lief auch der Wächter lange nicht, war der PC im Standby. Das ist kein Hänger.
            if (now - lastLoop > 10_000 || heartbeat.WaitOne(0)) lastBeat = now;
            lastLoop = now;
            if (settings.Recovery.DetectHang && now - lastBeat > settings.Recovery.HangTimeoutSeconds * 1000L && SessionState.Load().Active && !Debugger.IsAttached)
            {
                Log.Warn($"VortexUI reagiert seit {(now - lastBeat) / 1000} s nicht.");
                RevealWindows();
                ExplorerTaskbar.ShowWindowsOnly();
                StopProcess(app, 0); // Erst danach den vollen Zustand setzen: das eingefrorene VortexUI könnte sonst blockieren.
                ExplorerTaskbar.Restore();
                RestoreApps();
                AfterCrash(settings);
                return;
            }
        }
    }

    private static void RegisterEmergency(VortexSettings settings)
    {
        Hotkey.TryParse(settings.Hotkeys.Emergency, out var key);
        var modifiers = (key.Alt ? 1u : 0) | (key.Ctrl ? 2u : 0) | (key.Shift ? 4u : 0) | (key.Win ? 8u : 0) | 0x4000 /* NOREPEAT */;
        if (!Native.RegisterHotKey(0, HotkeyId, modifiers, (uint)key.VirtualKey))
            Log.Warn($"Notfalltaste {key.ToDisplayString()} ist im Wächter nicht verfügbar (belegt).");
    }

    private static void Emergency(Process app)
    {
        Log.Warn("Notfall-Tastenkombination ausgelöst.");
        RevealWindows();
        ExplorerTaskbar.ShowWindowsOnly();
        RequestExit();
        StopProcess(app, 3500);
        ExplorerTaskbar.Restore();
        RestoreApps();
    }

    /// <summary>Zeigt sofort und nebenher alle Fenster, die mitten in einer Bewegung unsichtbar waren. Die Taskleiste wartet nicht darauf.</summary>
    private static void RevealWindows() => Task.Run(() =>
    {
        try { WindowVeil.RevealStrays(); }
        catch (Exception ex) { Log.Error("Unsichtbare Fenster zeigen", ex); }
    });

    /// <summary>Zweiter Durchgang für Fenster und setzt fremde Fenster zurück, die ein Absturz mit VortexUI-Design hinterlassen hat. Immer erst nach der Taskleiste.</summary>
    private static void RestoreApps()
    {
        try { WindowVeil.RevealStrays(); }
        catch (Exception ex) { Log.Error("Unsichtbare Fenster zeigen", ex); }
        try { WindowStyler.RestoreFromJournal(); }
        catch (Exception ex) { Log.Error("App-Designs zurücksetzen", ex); }
    }

    private static void RequestExit()
    {
        if (!EventWaitHandle.TryOpenExisting(Ipc.ExitEvent, out var exit)) return;
        using (exit) exit.Set();
    }

    private static void StopProcess(Process process, int graceMs)
    {
        try
        {
            if (process.WaitForExit(graceMs)) return;
            process.Kill();
            process.WaitForExit(3000);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { Log.Warn("Beenden: " + ex.Message); }
    }

    /// <summary>VortexUI ist weg. Ob geplant oder nicht, verrät die Sitzungsdatei.</summary>
    private static void FinishAfterExit()
    {
        RevealWindows();
        var crashed = SessionState.Load().Active;
        ExplorerTaskbar.Restore();
        RestoreApps();
        if (!crashed) { Log.Info("VortexUI wurde normal beendet."); return; }
        Log.Warn("VortexUI wurde unerwartet beendet.");
        var settings = JsonStore.Load<VortexSettings>(VortexPaths.Settings);
        settings.Normalize();
        AfterCrash(settings);
    }

    private static void AfterCrash(VortexSettings settings)
    {
        // Eine gerade eingespielte Version ist abgestürzt. Der Update-Helfer holt die alte zurück, ein Neustart käme ihm in die Quere.
        if (UpdateJob.IsRunning()) { Log.Info("Ein Update läuft, der Update-Helfer übernimmt."); return; }
        CrashHistory.Record();
        if (settings.Recovery.AfterCrash == CrashAction.None) return;
        if (!File.Exists(_appPath)) return;
        // Mehrere Abstürze kurz hintereinander: nicht erneut in denselben Fehler laufen.
        var full = settings.Recovery.AfterCrash == CrashAction.Full && !CrashHistory.ShouldForceSafeMode();
        Process.Start(new ProcessStartInfo(_appPath, full ? "--recovered --activate" : "--recovered --safe") { UseShellExecute = false })?.Dispose();
    }
}

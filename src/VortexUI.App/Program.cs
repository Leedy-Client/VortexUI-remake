using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace VortexUI.App;

internal static class Program
{
    /// <summary>
    /// In der einzelnen EXE steckt auch der Wächter. Die Weiche steht in einer eigenen Methode, damit er ohne WPF auskommt:
    /// Er muss auch dann noch arbeiten, wenn die Oberfläche der Grund für den Absturz ist.
    /// </summary>
    [STAThread]
    private static int Main(string[] args) => args.Contains("--guard") || args.Contains("--restore") || args.Contains("--update") ? VortexUI.Guard.Program.Main(args) : RunApp(args);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunApp(string[] args)
    {
        Log.Init("vortexui");
        if (args.Contains("--exit")) return Signal(Ipc.ExitEvent) ? 0 : 1;
        if (args.Contains("--setup-stop")) return SetupActions.Stop();
        if (args.Contains("--setup-remove")) return SetupActions.Remove();

        using var mutex = new Mutex(true, Ipc.InstanceMutex, out var first);
        if (!first)
        {
            if (args.Contains(Autostart.Argument)) return 0; // Beim Anmelden schon von Hand geöffnet.
            // Nach einem Absturz startet der Wächter neu, während die alte Instanz noch endet.
            if (args.Contains("--recovered")) { try { first = mutex.WaitOne(5000); } catch (AbandonedMutexException) { first = true; } }
            else if (OtherVersions() is { Count: > 0 } others) first = TakeOver(mutex, others);
            if (!first) { Signal(args.Contains("--activate") ? Ipc.ActivateEvent : Ipc.ShowEvent); return 0; }
        }

        if (args.Contains(Autostart.Argument) && !ExplorerTaskbar.WaitForShell()) { Log.Warn("Beim Anmelden lief kein Explorer als Shell, VortexUI bleibt aus."); return 0; }
        RepairAbandonedSession();
        var options = StartOptions.Parse(args);
        Log.Info($"VortexUI {typeof(Program).Assembly.GetName().Version?.ToString(3)} startet ({string.Join(' ', args)}).");
        var app = new VortexApp { Options = options };
        app.InitializeComponent();
        var code = app.Run();
        GC.KeepAlive(mutex);
        return code;
    }

    /// <summary>EXE der Version, die sich für diesen Start nachweislich beendet hat. Andere laufende VortexUI zählen nicht.</summary>
    internal static string? Replaced { get; private set; }

    /// <summary>Laufende VortexUI, sofern alle aus einer anderen EXE mit anderer Versionsnummer stammen. Sonst leer.</summary>
    private static List<(Process Process, string Path)> OtherVersions()
    {
        try
        {
            var own = Environment.ProcessPath!;
            var session = Process.GetCurrentProcess().SessionId;
            var running = Process.GetProcessesByName("VortexUI").Where(p => p.Id != Environment.ProcessId && p.SessionId == session).Select(p => (Process: p, Path: p.MainModule!.FileName)).ToList();
            return running.All(r => !r.Path.Equals(own, StringComparison.OrdinalIgnoreCase) && FileVersionInfo.GetVersionInfo(r.Path).FileVersion != FileVersionInfo.GetVersionInfo(own).FileVersion) ? running : [];
        }
        catch (Exception ex) { Log.Warn("Laufende Version nicht feststellbar: " + ex.Message); return []; }
    }

    /// <summary>
    /// Nach einem Update läuft oft noch die alte Version im Hintergrund. Sie wird über ihr eigenes Signal geordnet beendet und
    /// stellt dabei die Windows-Taskleiste selbst wieder her. Reagiert sie nicht, bleibt sie unangetastet.
    /// </summary>
    private static bool TakeOver(Mutex mutex, List<(Process Process, string Path)> others)
    {
        Log.Info("Eine andere Version läuft noch und wird abgelöst.");
        if (!Signal(Ipc.ExitEvent)) return false;
        bool free;
        try { free = mutex.WaitOne(10000); } catch (AbandonedMutexException) { free = true; }
        if (!free) { Log.Warn("Die andere Version hat sich nicht beendet."); return false; }
        for (var i = 0; i < 40 && Replaced is null; i++)
        {
            try { Replaced = others.FirstOrDefault(o => o.Process.HasExited).Path; }
            catch (System.ComponentModel.Win32Exception ex) { Log.Warn("Abgelöste Version nicht feststellbar: " + ex.Message); break; }
            if (Replaced is null) Thread.Sleep(50);
        }
        return true;
    }

    internal static bool Signal(string name)
    {
        if (!EventWaitHandle.TryOpenExisting(name, out var handle)) return false;
        using (handle) return handle.Set();
    }

    /// <summary>Letzte Rückfallebene: Wurden App und Wächter zugleich beendet, räumt der nächste Start auf.</summary>
    private static void RepairAbandonedSession()
    {
        var session = SessionState.Load();
        if (!session.Active) return;
        var alive = session.AppPid != Environment.ProcessId && Process.GetProcessesByName("VortexUI").Any(p => p.Id == session.AppPid);
        if (alive) return;
        Log.Warn("Vorherige Sitzung wurde nicht sauber beendet, Windows-Taskleiste wird wiederhergestellt.");
        ExplorerTaskbar.Restore();
    }
}

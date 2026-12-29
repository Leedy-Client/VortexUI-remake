using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace VortexUI.App;

/// <param name="Preview">Anzahl simulierter Monitore im Vorschaumodus, 0 = normal.</param>
public sealed record StartOptions(bool Safe, bool Activate, bool NoActivate, bool Autostart, int Preview, string? Page = null, string? UpdatedFrom = null)
{
    public static StartOptions Parse(string[] args) => new(
        args.Contains("--safe"), args.Contains("--activate"), args.Contains("--no-activate"), args.Contains(VortexUI.Platform.Autostart.Argument),
        args.Contains("--preview=2") ? 2 : args.Contains("--preview") ? 1 : 0,
        args.FirstOrDefault(a => a.StartsWith("--page=", StringComparison.Ordinal))?[7..],
        args.FirstOrDefault(a => a.StartsWith("--updated=", StringComparison.Ordinal))?[10..]);
}

public static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Log.Init("vortexui");
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log.Error("Schwerer Fehler", a.ExceptionObject as Exception);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => SystemDock.Restore(); // Auch beim Abmelden und beim Beenden über die Aktivitätsanzeige.
        Avalonia.Logging.Logger.Sink = new SurfaceLog();
        TaskbarSettings.DockOnly = true;
        // Ein zweiter Start über den Finder kommt gar nicht erst an, macOS holt die laufende App nach vorn. Die Sperre gilt für Aufrufe im Terminal.
        FileStream single;
        try { single = new FileStream(Path.Combine(VortexPaths.Data, "instanz.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { Console.Error.WriteLine("VortexUI läuft schon."); return 0; }
        using (single)
        {
            Log.Info($"VortexUI {typeof(Program).Assembly.GetName().Version?.ToString(3)} startet ({string.Join(' ', args)}).");
            try { return Run(args); }
            catch (Exception ex)
            {
                Log.Error("Start fehlgeschlagen", ex);
                SystemDock.Restore();
                CrashHistory.Record();
                ObjC.Run("/usr/bin/osascript", ["-e", "on run argv", "-e", "display alert (item 1 of argv) message (item 2 of argv) as critical", "-e", "end run", "VortexUI konnte nicht starten", $"{ex.Message}\n\nDas Protokoll liegt in {VortexPaths.Logs}."], 600_000);
                return 1;
            }
        }
    }

    private static int Run(string[] args) => AppBuilder.Configure<VortexApp>().UseAvaloniaNative().UseSkia().With(VortexApp.Fonts)
        .With(new MacOSPlatformOptions { ShowInDock = false, DisableDefaultApplicationMenuItems = true })
        .StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);

    /// <summary>Beendet VortexUI ohne Aufräumen im Datenordner und startet es neu. „open“ wartet dafür, bis die Sperre frei ist.</summary>
    public static void Restart(bool activate)
    {
        SystemDock.Restore();
        if (ObjC.Available)
        {
            var program = Environment.ProcessPath!;
            var bundle = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(program)!, "..", ".."));
            var mode = activate ? "--activate" : "--no-activate";
            var start = bundle.EndsWith(".app", StringComparison.OrdinalIgnoreCase) ? "exec /usr/bin/open -n \"$2\" --args \"$3\"" : "exec \"$1\" \"$3\"";
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/bin/sh", ["-c", "while kill -0 \"$0\" 2>/dev/null; do sleep 0.2; done; " + start, Environment.ProcessId.ToString(), program, bundle, mode]) { UseShellExecute = false });
        }
        Environment.Exit(0);
    }
}

/// <summary>Fehler aus Avalonia, etwa beim Zugriff auf die Grafikkarte, landen im selben Protokoll wie alles andere.</summary>
internal sealed class SurfaceLog : Avalonia.Logging.ILogSink
{
    public bool IsEnabled(Avalonia.Logging.LogEventLevel level, string area) => level >= Avalonia.Logging.LogEventLevel.Error;
    public void Log(Avalonia.Logging.LogEventLevel level, string area, object? source, string text) => VortexUI.Core.Log.Warn($"Avalonia/{area}: {text}");
    public void Log(Avalonia.Logging.LogEventLevel level, string area, object? source, string text, params object?[] values) => VortexUI.Core.Log.Warn($"Avalonia/{area}: {text} | {string.Join(" | ", values)}");
}

public sealed class VortexApp : Application
{
    private readonly Queue<DateTime> _errors = new();
    /// <summary>Wird nie gezeigt. Avalonia nennt die Bildschirme nur über ein Fenster, gebraucht werden sie schon vor dem ersten.</summary>
    private Avalonia.Controls.Window? _probe;
    public VortexHost Host { get; private set; } = null!;
    /// <summary>Gilt überall, wo keine Schrift angegeben ist oder die angegebene fehlt.</summary>
    public static FontManagerOptions Fonts => new() { DefaultFamilyName = "avares://Avalonia.Fonts.Inter/Assets#Inter" };

    public override void Initialize()
    {
        Name = "VortexUI";
        AvaloniaXamlLoader.Load(this);
        // Ohne eigenes Menü setzt Avalonia ein englisches mit seinem Namen ein.
        NativeMenu.SetMenu(this, new NativeMenu { Items = { StatusIcon.Item("Einstellungen …", () => Host.ShowSettings(), Avalonia.Input.Key.OemComma), new NativeMenuItemSeparator(), StatusIcon.Item("VortexUI beenden", () => Host.Exit(), Avalonia.Input.Key.Q) } });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
        Dispatcher.UIThread.UnhandledException += OnUnhandled;
        TaskScheduler.UnobservedTaskException += (_, a) => { Log.Error("Hintergrundaufgabe", a.Exception); a.SetObserved(); };
        System.Windows.Input.Keyboard.Install();
        _probe = new Avalonia.Controls.Window();
        Monitors.Source = () => _probe.Screens;
        Log.Info($"macOS {Environment.OSVersion.Version}, {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}, Bildschirme: {string.Join("; ", Monitors.GetAll().Select(m => $"{m.FriendlyName} {m.Bounds.Width}x{m.Bounds.Height}, Faktor {m.Scale}, Lage {m.Origin}, frei {m.Free}"))}");
        Host = new VortexHost(this);
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return; // Ohne echtes Fenstersystem startet die Prüfung den Host selbst.
        desktop.ShutdownRequested += (_, _) => Host.Exit();
        if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime life) life.Activated += (_, e) => { if (e.Kind == ActivationKind.Reopen) Host.ShowSettings(); };
        Host.Start(StartOptions.Parse(desktop.Args ?? []));
    }

    /// <summary>Ein einzelner Fehler in einem Widget soll nicht den ganzen Desktop schließen. Häufen sie sich, beendet sich VortexUI.</summary>
    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Unerwarteter Fehler in der Oberfläche", e.Exception);
        e.Handled = true;
        var now = DateTime.UtcNow;
        _errors.Enqueue(now);
        while (now - _errors.Peek() > TimeSpan.FromSeconds(30)) _errors.Dequeue();
        if (_errors.Count < 6) return;
        Log.Error("Zu viele Fehler in kurzer Zeit, VortexUI wird beendet.");
        SystemDock.Restore();
        CrashHistory.Record();
        Environment.Exit(1);
    }

    public void Shutdown() => (ApplicationLifetime as IControlledApplicationLifetime)?.Shutdown();
}

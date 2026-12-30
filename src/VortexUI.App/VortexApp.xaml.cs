using System.Windows.Threading;

namespace VortexUI.App;

/// <param name="Preview">Anzahl simulierter Monitore im Vorschaumodus, 0 = normal.</param>
/// <param name="Designs">App-Designs auch in der Vorschau anwenden. Ohne diese Angabe lässt die Vorschau fremde Fenster in Ruhe.</param>
public sealed record StartOptions(bool Safe, bool Activate, bool NoActivate, bool Recovered, bool Autostart, int Preview, string? Page = null, string? UpdatedFrom = null, bool Designs = false)
{
    public static StartOptions Parse(string[] args) => new(
        args.Contains("--safe"), args.Contains("--activate"), args.Contains("--no-activate"), args.Contains("--recovered"), args.Contains(VortexUI.Platform.Autostart.Argument),
        args.Contains("--preview=2") ? 2 : args.Contains("--preview") ? 1 : 0,
        args.FirstOrDefault(a => a.StartsWith("--page=", StringComparison.Ordinal))?[7..],
        args.FirstOrDefault(a => a.StartsWith("--updated=", StringComparison.Ordinal))?[10..],
        args.Contains("--designs"));
}

public partial class VortexApp : Application
{
    private readonly Queue<DateTime> _errors = new();
    public required StartOptions Options { get; init; }
    public VortexHost Host { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log.Error("Schwerer Fehler", a.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, a) => { Log.Error("Hintergrundaufgabe", a.Exception); a.SetObserved(); };
        Host = new VortexHost(this);
        Host.Start(Options);
    }

    /// <summary>
    /// Ein einzelner Fehler in einem Widget soll nicht den ganzen Desktop schließen. Häufen sie sich,
    /// wird Windows wiederhergestellt und VortexUI beendet.
    /// </summary>
    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Unerwarteter Fehler in der Oberfläche", e.Exception);
        e.Handled = true;
        var now = DateTime.UtcNow;
        _errors.Enqueue(now);
        while (_errors.Count > 0 && now - _errors.Peek() > TimeSpan.FromSeconds(30)) _errors.Dequeue();
        if (_errors.Count < 6) return;
        Log.Error("Zu viele Fehler in kurzer Zeit, VortexUI wird beendet.");
        ExplorerTaskbar.Restore();
        CrashHistory.Record();
        Environment.Exit(1);
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        Host.Usage.Dispose(); // Eine offene Frage gilt beim Abmelden nicht als Nein.
        Host.Deactivate();
        Host.Settings.Flush();
    }
}

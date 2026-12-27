using System.Collections.Concurrent;
using System.Windows.Threading;

namespace VortexUI.App;

/// <summary>
/// Verbindet die Fensterbewegung mit der Leiste: sagt der Engine, wo welches Symbol liegt, und lässt Symbole auf Start und Ankunft antworten.
/// Die Engine fragt aus ihrem eigenen Thread. Deshalb liegen die Orte als fertige, unveränderliche Karte bereit.
/// </summary>
public sealed class WindowMotionService
{
    /// <summary>Ein Symbol der Leiste.</summary>
    public sealed record Spot(string Key, string? PinId, IReadOnlyList<IntPtr> Windows, RECT Rect);
    /// <param name="End">Platz, an dem das Symbol eines noch unbekannten Programms erscheinen wird.</param>
    public sealed record BarMap(IntPtr Monitor, bool IsPrimary, IntPtr Window, RECT Bar, MotionSide Side, IReadOnlyList<Spot> Spots, RECT End);

    private readonly VortexHost _host;
    private readonly DispatcherTimer _publish;
    private readonly ConcurrentDictionary<IntPtr, string> _homes = new();
    private readonly ConcurrentDictionary<IntPtr, long> _leaving = new();
    private readonly ConcurrentDictionary<IntPtr, bool> _excluded = new();
    private readonly HashSet<uint>? _onlyProcesses;
    private volatile IReadOnlyList<BarMap> _maps = [];
    private volatile MotionExclusion[] _exclusions = [];
    private volatile string? _launched;
    private long _launchedAt;
    private WindowMotionEngine? _engine;

    public WindowMotionService(VortexHost host)
    {
        _host = host;
        _publish = new DispatcherTimer(DispatcherPriority.Background, host.Dispatcher) { Interval = TimeSpan.FromMilliseconds(60) };
        _publish.Tick += (_, _) => { _publish.Stop(); _maps = _host.Bars.CreateMaps(); };
        // Nur für Tests: In der Vorschau bewegt die Engine ausschließlich Fenster dieser Prozesse.
        if (Environment.GetEnvironmentVariable("VORTEXUI_PROZESSE") is { Length: > 0 } list) _onlyProcesses = [.. list.Split(',').Select(uint.Parse)];
    }

    public bool IsRunning => _engine is not null;
    private bool CanRun => _host.IsActive || _host.Preview;

    /// <summary>Startet, beendet oder ändert die Engine passend zu den Einstellungen.</summary>
    public void Refresh()
    {
        var animations = _host.Settings.Current.Animations;
        var s = animations.Windows;
        if (!CanRun || !Anim.Enabled || !(s.Open || s.Close || s.Minimize)) { Stop(); return; }
        _exclusions = [.. s.Excluded];
        _excluded.Clear();
        var accent = _host.Theme.Accent;
        var plan = new MotionPlan(s.Clone(), animations.Performance, (uint)(accent.R << 16 | accent.G << 8 | accent.B));
        if (_engine is { } running) { running.Configure(plan); return; }

        // Die Vorschau lässt fremde Fenster in Ruhe. Vorführen lässt sich die Bewegung dort am Einstellungsfenster.
        var only = _host.Preview ? new HashSet<uint>([(uint)Environment.ProcessId, .. _onlyProcesses ?? []]) : null;
        var engine = new WindowMotionEngine(null, only) { Locate = Locate, Excluded = IsExcluded };
        engine.Started += OnStarted;
        engine.Finished += OnFinished;
        engine.Start(plan);
        _engine = engine;
        _host.Windows.MinimizeTarget = Target;
        PublishSoon();
        Log.Info("Fensterbewegung aktiv.");
    }

    public void Stop()
    {
        if (_engine is not { } engine) return;
        _engine = null;
        _host.Windows.MinimizeTarget = null;
        engine.Dispose();
        _leaving.Clear();
        _homes.Clear();
        Log.Info("Fensterbewegung beendet.");
    }

    // ---------------------------------------------------------------- Aufrufe der Leiste

    public void Minimize(IntPtr hwnd) { if (_onlyProcesses is not null) Log.Info($"Leiste verkleinert {hwnd:X}"); if (_engine is { } e) e.Minimize(hwnd); else WindowActions.Minimize(hwnd); }

    public void Activate(IntPtr hwnd)
    {
        if (_onlyProcesses is not null) Log.Info($"Leiste aktiviert {hwnd:X}, vorn {Native.GetForegroundWindow():X}");
        if (_engine is { } e && Native.IsIconic(hwnd)) e.Restore(hwnd, () => _host.Dispatcher.BeginInvoke(DispatcherPriority.Send, () => WindowActions.Activate(hwnd)));
        else WindowActions.Activate(hwnd);
    }

    public void Close(IntPtr hwnd) { if (_engine is { } e) e.Close(hwnd, () => WindowActions.Close(hwnd)); else WindowActions.Close(hwnd); }

    /// <summary>Ein Programm wurde über die Leiste gestartet. Sein Fenster soll aus diesem Symbol kommen, auch wenn es sich nicht zuordnen lässt.</summary>
    public void Launching(string key) { _launched = key; _launchedAt = Environment.TickCount64; }

    /// <summary>Alt+F4: Das Bild des vordersten Fensters muss festgehalten sein, bevor das Programm reagiert.</summary>
    public void BeforeAltF4() => _engine?.ExpectClose(Native.GetForegroundWindow());

    public void Demo(IntPtr hwnd) => _engine?.Demo(hwnd);

    /// <summary>Symbole haben sich verschoben. Mehrere Änderungen kurz hintereinander ergeben eine neue Karte.</summary>
    public void PublishSoon() { if (_engine is null) return; _publish.Stop(); _publish.Start(); }

    /// <summary>Fenster, das gerade geschlossen wird. Sein Symbol bleibt stehen, bis es darin angekommen ist.</summary>
    public bool IsLeaving(IntPtr hwnd) => _leaving.TryGetValue(hwnd, out var until) && Environment.TickCount64 < until;

    // ---------------------------------------------------------------- Fragen der Engine (deren Thread)

    private MotionAnchor? Locate(IntPtr hwnd)
    {
        var maps = _maps;
        if (maps.Count == 0) return null;
        var monitor = Native.MonitorFromWindow(hwnd, 2);
        var map = maps.FirstOrDefault(m => m.Monitor == monitor) ?? maps.FirstOrDefault(m => m.IsPrimary) ?? maps[0];
        return new MotionAnchor(Find(map, hwnd)?.Rect ?? map.End, map.Bar, map.Side, map.Window);
    }

    private Spot? Find(BarMap map, IntPtr hwnd)
    {
        var spot = map.Spots.FirstOrDefault(s => s.Windows.Contains(hwnd)) ?? (_homes.TryGetValue(hwnd, out var home) ? map.Spots.FirstOrDefault(s => s.Key == home) : null);
        if (spot is null && WindowTracker.Identify(hwnd) is { } window)
        {
            spot = map.Spots.FirstOrDefault(s => s.PinId is { } id && AppCatalog.Matches(id, window)) ?? map.Spots.FirstOrDefault(s => s.Key == window.GroupKey);
            // Startprogramme öffnen oft ein Fenster unter anderem Namen. Kurz nach dem Klick gehört es trotzdem zu diesem Symbol.
            if (spot is null && _launched is { } key && Environment.TickCount64 - _launchedAt < 15_000) spot = map.Spots.FirstOrDefault(s => s.Key == key);
        }
        if (spot is not null) _homes[hwnd] = spot.Key;
        return spot;
    }

    private bool IsExcluded(IntPtr hwnd)
    {
        if (_exclusions.Length == 0) return false;
        return _excluded.GetOrAdd(hwnd, h => WindowTracker.Identify(h) is { } w && _exclusions.Any(e => e.Key.Equals(w.AppId, StringComparison.OrdinalIgnoreCase) || e.Key.Equals(w.ExePath, StringComparison.OrdinalIgnoreCase) || AppCatalog.Matches(e.Key, w)));
    }

    /// <summary>Windows fragt vor seiner eigenen Animation, wohin ein Fenster verkleinert wird.</summary>
    private RECT? Target(IntPtr hwnd) => _host.Settings.Current.Animations.Windows.Minimize && !IsExcluded(hwnd) ? Locate(hwnd)?.Icon : null;

    private void OnStarted(IntPtr hwnd, bool opening)
    {
        if (!opening) _leaving[hwnd] = Environment.TickCount64 + 2500;
        else if (_homes.TryGetValue(hwnd, out var key)) _host.Ui(() => _host.Bars.Pulse(key, true));
    }

    private void OnFinished(IntPtr hwnd, bool opening)
    {
        if (opening) { _host.Windows.Poke(); return; } // App-Designs haben gewartet, solange das Fenster unsichtbar war.
        _homes.TryGetValue(hwnd, out var key);
        if (!Native.IsWindow(hwnd)) { _homes.TryRemove(hwnd, out _); _excluded.TryRemove(hwnd, out _); }
        _host.Ui(async () =>
        {
            if (key is not null) _host.Bars.Pulse(key, false);
            await Task.Delay(260);
            if (_leaving.TryRemove(hwnd, out _) && !Native.IsWindowVisible(hwnd)) _host.Windows.Poke();
        });
    }
}

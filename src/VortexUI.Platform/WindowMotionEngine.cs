using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using VortexUI.Core;
using Windows.UI.Composition;

namespace VortexUI.Platform;

/// <summary>Symbol eines Fensters in der Leiste und die Leiste selbst, alles in Bildschirmpunkten.</summary>
public readonly record struct MotionAnchor(RECT Icon, RECT Bar, MotionSide Side, IntPtr BarWindow);

/// <param name="Accent">Farbe der Leuchtkante als 0xRRGGBB.</param>
/// <param name="Reduced">Performance-Modus: ein einziges Bild, keine Leuchtkante, kürzer.</param>
public sealed record MotionPlan(WindowMotionSettings Settings, bool Reduced, uint Accent);

/// <summary>
/// Lässt Fenster aus der VortexUI-Leiste heraus aufgehen und in sie zurückkehren.
/// Fliegt immer das Livebild des echten Fensters, das unsichtbar schon an seinem Platz steht und Eingaben annimmt.
/// Nur beim Schließen gibt es kein lebendes Fenster mehr, dort fliegt sein letztes Bild.
/// Alles läuft in einem eigenen Thread. Ohne Bewegung wartet er auf Meldungen von Windows und braucht keine Rechenzeit.
/// Was hier nicht zuverlässig geht, überlässt die Engine der Animation von Windows, deren Ziel dann das Symbol in der Leiste ist.
/// </summary>
public sealed class WindowMotionEngine : IDisposable
{
    private const uint EvCapture = 8, EvRelease = 9, EvMoveStart = 0xA, EvMinimizeStart = 0x16, EvMinimizeEnd = 0x17, EvCreate = 0x8000, EvDestroy = 0x8001, EvShow = 0x8002, EvHide = 0x8003, EvUncloaked = 0x8018;
    private const uint WmRun = Native.WM_APP + 78;
    private const int MaxFlights = 4;

    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT point);
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
    [DllImport("gdi32.dll")] private static extern int GetDeviceCaps(IntPtr dc, int index);

    private sealed class Flight
    {
        public required IntPtr Hwnd { get; init; }
        public required MotionStage Stage { get; init; }
        public required MotionSlice[] Slices { get; init; }
        public required MotionAnchor Anchor { get; set; }
        public required MotionRect Origin { get; set; }
        public WindowPicture? Picture;
        public MotionRect Window;
        public bool Opening;
        /// <summary>Beginn in Sekunden. NaN: Das erste Bild wurde noch nicht gezeigt.</summary>
        public double Start = double.NaN;
        public double Duration;
        public double Opacity = 1;
        /// <summary>Zeitpunkt der Landung, danach wird das echte Fenster eingeblendet.</summary>
        public double Landed = double.NaN;
        /// <summary>Das Bild steht bereit, bis das Programm sein Fenster wirklich verkleinert oder wiederhergestellt hat.</summary>
        public bool Waiting;
        public double Deadline;
        public int Settling;
        public int Frames;
        public double Work, Peak, Slowest, Last, Created; public int SlowAt, Lost;
    }

    /// <summary>
    /// Vorbereiteter Abflug. Das Bild liegt schon deckungsgleich unter dem Fenster, solange die Maustaste auf einem Titelleistenknopf gedrückt ist.
    /// Verschwindet das Fenster, ist sein Bild also bereits da.
    /// </summary>
    private sealed class Armed { public required Flight Ready; public required bool Close, Covered; public double Until, RaisedUntil; }

    private readonly Thread _thread;
    private readonly ConcurrentQueue<Action> _queue = new();
    private readonly ManualResetEventSlim _ready = new();
    private readonly Native.WinEventProc _eventProc;
    private readonly List<IntPtr> _hooks = [];
    private readonly List<Flight> _flights = [];
    private readonly List<MotionStage> _stages = [];
    private readonly HashSet<IntPtr> _known = [], _expected = [];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly System.Threading.Timer _tidy;
    private readonly HashSet<IntPtr>? _only;
    private readonly HashSet<uint>? _onlyProcesses;
    private Compositor? _compositor;
    private bool _composed;
    private uint _threadId;
    private Armed? _armed;
    private MotionPlan _plan = new(new(), false, 0xA63BFF);
    /// <summary>Mehr Streifen zeichnen die Kontur feiner, kosten aber Bildrate: gemessen 10 ms je Bild bei 48, 12 ms bei 80.</summary>
    private const int FewestSlices = 36, MostSlices = 52;
    private int _maxSlices = MostSlices;
    private bool _forcedSlices;
    private volatile bool _stopping;

    /// <summary>Wohin ein Fenster gehört. Wird im Thread der Engine gefragt und muss sofort antworten.</summary>
    public required Func<IntPtr, MotionAnchor?> Locate { get; init; }
    /// <summary>Vom Nutzer ausgenommene Programme.</summary>
    public required Func<IntPtr, bool> Excluded { get; init; }
    /// <summary>Kommen im Thread der Engine. Wahr: Das Fenster geht auf.</summary>
    public event Action<IntPtr, bool>? Started, Finished;

    /// <param name="only">Nur für Tests: beschränkt die Engine auf diese Fenster und Prozesse.</param>
    public WindowMotionEngine(HashSet<IntPtr>? only = null, HashSet<uint>? onlyProcesses = null)
    {
        (_only, _onlyProcesses) = (only, onlyProcesses);
        _eventProc = OnEvent;
        if (_onlyProcesses is not null && int.TryParse(Environment.GetEnvironmentVariable("VORTEXUI_STREIFEN"), out var forced)) (_maxSlices, _forcedSlices) = (forced, true);
        _tidy = new System.Threading.Timer(_ => Post(Tidy));
        _thread = new Thread(Loop) { Name = "VortexUI Fensterbewegung", IsBackground = true, Priority = ThreadPriority.AboveNormal };
        _thread.SetApartmentState(ApartmentState.STA);
    }

    public void Start(MotionPlan plan)
    {
        _plan = plan;
        _thread.Start();
        _ready.Wait();
    }

    private void Post(Action action)
    {
        if (_stopping) return;
        _queue.Enqueue(action);
        Native.PostThreadMessage(_threadId, WmRun, 0, 0);
    }

    // ---------------------------------------------------------------- Aufrufe aus der Oberfläche

    public void Configure(MotionPlan plan) => Post(() =>
    {
        // Der Performance-Modus arbeitet ohne Leuchtkante, die Ebenen dafür sind andere.
        if (plan.Reduced != _plan.Reduced) { Disarm(); foreach (var stage in _stages.Where(s => !s.InUse).ToList()) { stage.Dispose(); _stages.Remove(stage); } }
        _plan = plan;
        _tidy.Change(300, Timeout.Infinite);
    });

    /// <summary>Verkleinert ein Fenster in sein Symbol.</summary>
    public void Minimize(IntPtr hwnd) => Post(() =>
    {
        Trace($"Verkleinern {hwnd:X}, klein: {Native.IsIconic(hwnd)}");
        if (_flights.Find(f => f.Hwnd == hwnd) is { Opening: true, Picture: null } running) { Turn(running, false); Native.ShowWindowAsync(hwnd, Native.SW_MINIMIZE); return; }
        if (_plan.Settings.Minimize && !Native.IsIconic(hwnd) && Allowed(hwnd))
        {
            SetTransitions(hwnd, false);
            // Das Bild steht, bevor das Fenster verschwindet. So fehlt es in keinem einzigen Moment.
            if (Begin(hwnd, hwnd, WindowStyler.VisibleBounds(hwnd), false, null) is { } flight)
            {
                (flight.Waiting, flight.Deadline) = (true, Now + 0.6);
                Draw(flight, 1);
                DwmFlush();
            }
            else SetTransitions(hwnd, true);
        }
        Native.ShowWindowAsync(hwnd, Native.SW_MINIMIZE);
    });

    /// <summary>Holt ein verkleinertes Fenster zurück.</summary>
    /// <param name="activate">Holt das Fenster wirklich nach vorn. Wird immer genau einmal aufgerufen.</param>
    public void Restore(IntPtr hwnd, Action activate) => Post(() =>
    {
        Trace($"Wiederherstellen {hwnd:X}, klein: {Native.IsIconic(hwnd)}");
        try
        {
            if (_flights.Find(f => f.Hwnd == hwnd) is { Opening: false, Picture: null } running)
            {
                if (Native.IsIconic(hwnd) && WindowVeil.Hide(hwnd)) Turn(running, true); else Drop(running);
                return;
            }
            if (!_plan.Settings.Minimize || !Native.IsIconic(hwnd) || !Allowed(hwnd) || !WindowVeil.CanHide(hwnd)) return;
            SetTransitions(hwnd, false);
            if (!WindowVeil.Hide(hwnd)) { SetTransitions(hwnd, true); return; }
            _expected.Add(hwnd);
            _tidy.Change(900, Timeout.Infinite);
        }
        finally { activate(); }
    });

    /// <summary>Schließt ein Fenster. Hält vorher sein letztes Bild fest, weil danach keines mehr da ist.</summary>
    public void Close(IntPtr hwnd, Action close) => Post(() =>
    {
        try { if (_plan.Settings.Close && !Native.IsIconic(hwnd) && Allowed(hwnd)) ArmAndRaise(hwnd); }
        finally { close(); }
    });

    /// <summary>Hält ein Fenster bereit, das gleich durch eine Taste geschlossen wird (Alt+F4).</summary>
    public void ExpectClose(IntPtr hwnd) => Post(() => { if (_known.Contains(hwnd) && _plan.Settings.Close && !Native.IsIconic(hwnd) && Allowed(hwnd)) ArmAndRaise(hwnd); });
    private void ArmAndRaise(IntPtr hwnd) { if (Arm(hwnd, true) is { } armed) Raise(armed); }

    /// <summary>Führt die Bewegung an einem eigenen Fenster vor: einmal in die Leiste und wieder zurück.</summary>
    public void Demo(IntPtr hwnd) => Post(() =>
    {
        if (_flights.Exists(f => f.Hwnd == hwnd) || Native.IsIconic(hwnd) || !WindowVeil.Hide(hwnd)) return;
        if (Begin(hwnd, hwnd, WindowStyler.VisibleBounds(hwnd), false, null) is not { } flight) { WindowVeil.Reveal(hwnd); return; }
        _demo.Add(flight);
    });
    private readonly HashSet<Flight> _demo = [];

    public void Dispose()
    {
        if (_stopping) return;
        Post(() =>
        {
            foreach (var flight in _flights.ToList()) Drop(flight);
            Disarm();
            foreach (var hwnd in _expected) SetTransitions(hwnd, true);
            foreach (var hook in _hooks) Native.UnhookWinEvent(hook);
            foreach (var stage in _stages) stage.Dispose();
            _compositor?.Dispose();
        });
        _stopping = true;
        Native.PostThreadMessage(_threadId, Native.WM_QUIT, 0, 0);
        _thread.Join(2000);
        _tidy.Dispose();
        WindowVeil.RevealAll();
    }

    // ---------------------------------------------------------------- Schleife

    private double Now => _clock.Elapsed.TotalSeconds;

    private void Loop()
    {
        _threadId = Native.GetCurrentThreadId();
        Native.PeekMessage(out _, 0, 0, 0, 0);
        foreach (var (from, to) in new[] { (EvCapture, EvMoveStart), (EvMinimizeStart, EvMinimizeEnd), (EvCreate, EvHide), (EvUncloaked, EvUncloaked) })
            _hooks.Add(Native.SetWinEventHook(from, to, 0, _eventProc, 0, 0, 0 /* OUTOFCONTEXT: kein Code in fremden Prozessen */));
        foreach (var window in WindowTracker.Snapshot()) _known.Add(window.Handle);
        _ready.Set();
        _tidy.Change(1200, Timeout.Infinite);

        while (true)
        {
            // Ohne Bewegung schläft der Thread hier.
            if (_flights.Count == 0) { if (Native.GetMessage(out var message, 0, 0, 0) <= 0) break; Handle(message); }
            var quit = false;
            while (Native.PeekMessage(out var message, 0, 0, 0, 1))
            {
                if (message.Message == Native.WM_QUIT) { quit = true; break; }
                Handle(message);
            }
            if (quit) break;
            if (_flights.Count == 0) continue;
            try
            {
                if (DwmFlush() != 0) Thread.Sleep(4);
                Frame();
            }
            catch (Exception ex)
            {
                Log.Error("Fensterbewegung", ex);
                foreach (var flight in _flights.ToList()) Drop(flight);
            }
        }
        while (_queue.TryDequeue(out var action)) Run(action);
    }

    private void Handle(MSG message)
    {
        if (message.Hwnd == 0 && message.Message == WmRun) { while (_queue.TryDequeue(out var action)) Run(action); return; }
        Native.TranslateMessage(ref message);
        Native.DispatchMessage(ref message);
    }

    /// <summary>Ablaufprotokoll, nur im Testbetrieb.</summary>
    private void Trace(string text) { if (_onlyProcesses is not null) Log.Info($"[{Now * 1000:0.0}] {text}"); }

    private static void Run(Action action)
    {
        try { action(); } catch (Exception ex) { Log.Error("Fensterbewegung", ex); }
    }

    // ---------------------------------------------------------------- Meldungen von Windows

    private void OnEvent(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != 0 || idChild != 0 || hwnd == 0) return;
        if (_onlyProcesses is not null && _known.Contains(hwnd) | _expected.Contains(hwnd)) Trace($"Meldung {evt:X} {hwnd:X}");
        try
        {
            var late = unchecked((uint)Environment.TickCount - time);
            switch (evt)
            {
                case EvCreate: if (IsFrame(hwnd) && !Native.IsWindowVisible(hwnd) && _plan.Settings.Open && WindowVeil.CanHide(hwnd) && MayTouch(hwnd)) Expect(hwnd); break;
                case EvShow or EvUncloaked: Appeared(hwnd, late); break;
                case EvHide: if (_known.Contains(hwnd)) Vanished(hwnd); break;
                case EvDestroy: if (_known.Contains(hwnd)) Vanished(hwnd); _expected.Remove(hwnd); break;
                case EvMinimizeStart: Minimized(hwnd); break;
                case EvMinimizeEnd: Restored(hwnd); break;
                case EvCapture: Pressed(hwnd); break;
                case EvMoveStart: if (_armed?.Ready.Hwnd == hwnd) Disarm(); break; // Das Fenster wird gezogen, sein Bild darf nicht liegen bleiben.
                case EvRelease: if (_armed is { } armed && GetAncestor(hwnd, 2 /* ROOT */) == armed.Ready.Hwnd) Raise(armed); break;
            }
        }
        catch (Exception ex) { Log.Error("Fensterbewegung", ex); }
    }

    /// <summary>Eigenständiges Programmfenster mit Rahmen, kein Dialog, Menü oder Hilfsfenster.</summary>
    private static bool IsFrame(IntPtr hwnd)
    {
        var style = Native.GetWindowLongPtr(hwnd, Native.GWL_STYLE).ToInt64();
        if ((style & 0x40000000 /* CHILD */) != 0) return false;
        var framed = (style & 0xC00000) == 0xC00000 /* CAPTION */ || (style & 0x40000 /* THICKFRAME */) != 0 && (style & 0x20000 /* MINIMIZEBOX */) != 0;
        if (!framed) return false;
        var ex = Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64();
        if ((ex & Native.WS_EX_APPWINDOW) != 0) return true;
        return (ex & (Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE)) == 0 && Native.GetWindow(hwnd, 4 /* OWNER */) == 0;
    }

    /// <summary>Programme, die grundsätzlich unberührt bleiben: Spiele, Windows-Oberfläche, Programme mit höheren Rechten, vom Nutzer ausgenommene.</summary>
    private bool MayTouch(IntPtr hwnd)
    {
        Native.GetWindowThreadProcessId(hwnd, out var pid);
        if (_only is not null || _onlyProcesses is not null)
            if (_only?.Contains(hwnd) != true && _onlyProcesses?.Contains(pid) != true) return false;
        var own = pid == Environment.ProcessId;
        if (!own && AppSupport.Blocked(Native.ProcessPath(pid), Native.ClassName(hwnd)) is not null) return false;
        return (own || WindowStyler.HasAccess(pid)) && !Excluded(hwnd);
    }

    private bool Allowed(IntPtr hwnd)
    {
        if (_flights.Count >= MaxFlights || !IsFrame(hwnd) || !MayTouch(hwnd) || Native.IsHungAppWindow(hwnd) || WindowVeil.OwnOpacity(hwnd) is null) return false;
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        if (!Native.GetMonitorInfo(Native.MonitorFromWindow(hwnd, 2), ref info)) return false;
        // Über einem Spiel oder Vollbildvideo hat keine Bewegung etwas zu suchen.
        return !WindowActions.IsFullscreen(hwnd, info.rcMonitor) && !WindowActions.IsFullscreen(Native.GetForegroundWindow(), info.rcMonitor);
    }

    private static void SetTransitions(IntPtr hwnd, bool on)
    {
        var off = on ? 0 : 1;
        Native.DwmSetWindowAttribute(hwnd, 3 /* TRANSITIONS_FORCEDISABLED */, ref off, 4);
    }

    /// <summary>Windows entscheidet schon vor dem Erscheinen, ob es selbst animiert. Deshalb muss das vorher abgeschaltet sein.</summary>
    private void Expect(IntPtr hwnd)
    {
        if (_expected.Count > 300) _expected.RemoveWhere(h => !Native.IsWindow(h));
        _expected.Add(hwnd);
        SetTransitions(hwnd, false);
    }

    private void Appeared(IntPtr hwnd, uint late)
    {
        var expected = _expected.Contains(hwnd);
        if (!expected && (_known.Contains(hwnd) || !IsFrame(hwnd))) return;
        if (!Native.IsWindowVisible(hwnd) || Native.IsCloaked(hwnd)) return; // Store-Apps erscheinen erst verdeckt, die Meldung kommt noch einmal.
        _expected.Remove(hwnd);
        _known.Add(hwnd);
        // Windows animiert dieses Fenster selbst, das Symbol antwortet trotzdem.
        if (!expected && _plan.Settings.Open && late < 500 && !WindowVeil.CanHide(hwnd) && MayTouch(hwnd)) Started?.Invoke(hwnd, true);
        if (!expected || _flights.Exists(f => f.Hwnd == hwnd)) return;
        var rect = WindowStyler.VisibleBounds(hwnd);
        if (Native.IsIconic(hwnd) || late > 90 || !_plan.Settings.Open || rect.Width < 160 || rect.Height < 100 || !Allowed(hwnd) || !WindowVeil.Hide(hwnd))
        {
            SetTransitions(hwnd, true);
            Started?.Invoke(hwnd, true);
            return;
        }
        if (Begin(hwnd, hwnd, rect, true, null) is null) { WindowVeil.Reveal(hwnd); SetTransitions(hwnd, true); }
    }

    private void Minimized(IntPtr hwnd)
    {
        if (_flights.Find(f => f.Hwnd == hwnd) is { } flight)
        {
            if (flight.Waiting && !flight.Opening) flight.Waiting = false;
            else if (flight.Opening) Turn(flight, false);
            return;
        }
        if (_armed is { Close: false } armed && armed.Ready.Hwnd == hwnd) { Depart(armed); return; }
        // Windows animiert selbst, das Ziel ist das Symbol in der Leiste.
        if (_known.Contains(hwnd)) Finished?.Invoke(hwnd, false);
    }

    private void Restored(IntPtr hwnd)
    {
        if (_flights.Find(f => f.Hwnd == hwnd) is { } flight)
        {
            if (flight.Opening) flight.Waiting = false;
            else if (flight.Picture is null) Drop(flight);
            return;
        }
        if (!_expected.Remove(hwnd))
        {
            if (_known.Contains(hwnd)) Started?.Invoke(hwnd, true);
            return;
        }
        if (Begin(hwnd, hwnd, WindowStyler.VisibleBounds(hwnd), true, null) is null) { WindowVeil.Reveal(hwnd); SetTransitions(hwnd, true); }
    }

    /// <summary>
    /// Eine Maustaste wurde gedrückt. Liegt sie auf „Minimieren“ oder „Schließen“, wird die Bewegung schon jetzt vorbereitet:
    /// Beim Loslassen ist es dafür zu spät, weil Windows dann bereits seine eigene Animation beginnt.
    /// </summary>
    private void Pressed(IntPtr hwnd)
    {
        var root = GetAncestor(hwnd, 2 /* ROOT */);
        if (root == 0 || !_known.Contains(root) || _flights.Exists(f => f.Hwnd == root) || !Native.GetCursorPos(out var p)) return;
        var rect = WindowStyler.VisibleBounds(root);
        var scale = WindowStyler.Scale(root);
        var fromRight = (rect.Right - p.X) / scale;
        if (p.Y < rect.Top || p.Y > rect.Top + 52 * scale || fromRight < 0 || fromRight > 260) return;
        var point = (IntPtr)(((p.Y & 0xFFFF) << 16) | (p.X & 0xFFFF));
        if (Native.SendMessageTimeout(root, 0x84 /* NCHITTEST */, 0, point, 2, 40, out var hit) == 0) return;
        Trace($"Titelleiste {root:X}: Treffer {hit}, {fromRight:0} vom Rand, Minimieren: {_plan.Settings.Minimize}, erlaubt: {Allowed(root)}");
        // Programme mit selbst gezeichneter Titelleiste melden nur „Inhalt“, und auch Windows nennt den Minimieren-Knopf oft nur „Titelleiste“.
        // Dann zählt der übliche Platz der Knöpfe. War es keiner, wird die Vorbereitung einfach wieder verworfen.
        var minimize = hit == 8 || hit is 1 or 2 && fromRight is > 92 and < 150;
        var close = hit == 20 || hit == 1 && fromRight < 52;
        minimize &= _plan.Settings.Minimize;
        close &= _plan.Settings.Close;
        if ((minimize || close) && Allowed(root)) Arm(root, close);
    }

    private Armed? Arm(IntPtr hwnd, bool close)
    {
        Disarm();
        var rect = WindowStyler.VisibleBounds(hwnd);
        var covered = WindowPicture.IsCovered(hwnd, rect);
        WindowPicture? picture = null;
        if (close && (picture = WindowPicture.Take(hwnd, rect, covered)) is null) return null;
        if (Begin(hwnd, picture?.Hwnd ?? hwnd, picture?.Rect ?? rect, false, picture, hwnd) is not { } ready) { picture?.Dispose(); return null; }
        _armed = new Armed { Ready = ready, Close = close, Covered = covered, Until = Now + 3 };
        SetTransitions(hwnd, false);
        _tidy.Change(3100, Timeout.Infinite);
        return _armed;
    }

    /// <summary>
    /// Gleich verschwindet das Fenster. Sein Bild kommt dafür kurz davor, damit kein anderes Fenster dazwischengerät.
    /// Bleibt das Fenster doch stehen, etwa weil das Programm nachfragt, geht das Bild sofort wieder dahinter.
    /// </summary>
    private void Raise(Armed armed)
    {
        (armed.RaisedUntil, armed.Until) = (Now + 0.15, Now + 1.4);
        if (!armed.Covered) armed.Ready.Stage.Place(armed.Ready.Anchor.BarWindow);
        Draw(armed.Ready, 1);
        _tidy.Change(155, Timeout.Infinite);
    }

    /// <summary>Das Fenster ist weg, sein Bild fliegt los. War es verdeckt, bleibt auch das Bild hinter den anderen Fenstern.</summary>
    private void Depart(Armed armed)
    {
        _armed = null;
        var flight = armed.Ready;
        if (!armed.Covered) flight.Stage.Place(flight.Anchor.BarWindow);
        _flights.Add(flight);
        flight.Created = Now;
        Draw(flight, 1);
        Started?.Invoke(flight.Hwnd, false);
    }

    private void Disarm()
    {
        if (_armed is not { } armed) return;
        _armed = null;
        armed.Ready.Stage.End();
        armed.Ready.Picture?.Dispose();
        SetTransitions(armed.Ready.Hwnd, true);
    }

    private void Vanished(IntPtr hwnd)
    {
        _known.Remove(hwnd);
        var alive = Native.IsWindow(hwnd);
        if (_flights.Find(f => f.Hwnd == hwnd) is { } running) Drop(running);
        var close = _plan.Settings.Close && !(alive && Native.IsIconic(hwnd));
        var prepared = _armed is { } armed && armed.Ready.Hwnd == hwnd ? armed : null;
        if (prepared is not null && !(close && prepared.Close)) { Disarm(); prepared = null; }
        // Programme wie Discord verstecken ihr Fenster nur. Beim nächsten Erscheinen fliegt es wieder heraus.
        if (alive) { if (_plan.Settings.Open && WindowVeil.CanHide(hwnd) && MayTouch(hwnd)) Expect(hwnd); else SetTransitions(hwnd, true); }
        if (!close) return;

        // Ohne Vorwarnung geschlossen, etwa über ein Menü im Programm: Das Fenster ist schon weg, ein Bild davon gibt es nicht mehr.
        // Dann blendet Windows es selbst aus, und nur das Symbol antwortet.
        if (prepared is null) Finished?.Invoke(hwnd, false); else Depart(prepared);
    }

    /// <summary>Räumt auf, was vorbereitet, aber nicht gebraucht wurde.</summary>
    private void Tidy()
    {
        // Ebene und Grafikverbindung entstehen kurz nach dem Start in Ruhe, damit schon die erste Bewegung ohne Verzögerung beginnt.
        if (_stages.Count == 0) Warm();
        if (_armed is { RaisedUntil: > 0 } raised && Now >= raised.RaisedUntil)
        {
            raised.RaisedUntil = 0;
            Conceal(raised.Ready);
            raised.Ready.Stage.Place(raised.Ready.Hwnd);
        }
        if (_armed is { } armed && Now >= armed.Until) Disarm();
        foreach (var hwnd in _expected.Where(WindowVeil.IsVeiled).ToList())
        {
            // Wiederherstellen wurde angefordert, das Programm hat aber nichts gezeigt.
            _expected.Remove(hwnd);
            WindowVeil.Reveal(hwnd);
            SetTransitions(hwnd, true);
        }
        if (_armed is not null) _tidy.Change(400, Timeout.Infinite);
    }

    // ---------------------------------------------------------------- Flug

    /// <param name="behind">Nur vorbereiten: Das Bild wartet deckungsgleich hinter diesem Fenster.</param>
    private Flight? Begin(IntPtr hwnd, IntPtr source, RECT window, bool opening, WindowPicture? picture, IntPtr behind = 0)
    {
        if (window.Width < 40 || window.Height < 40) return null;
        var settings = _plan.Settings;
        var anchor = Locate(hwnd) ?? Edge(hwnd);
        var origin = Origin(opening ? settings.From : settings.To, anchor, window);
        var sliced = !_plan.Reduced && MotionShape.IsSliced(settings.Style);
        // Je weiter das Fenster seitlich ausholt, desto feiner die Streifen, sonst wären an schrägen Kanten Stufen zu sehen.
        var upright = anchor.Side is MotionSide.Bottom or MotionSide.Top;
        var length = upright ? Math.Max(window.Height, Math.Abs((window.Left + window.Right) / 2.0 - origin.CenterX) + window.Width / 2.0)
            : Math.Max(window.Width, Math.Abs((window.Top + window.Bottom) / 2.0 - origin.CenterY) + window.Height / 2.0);
        var slices = new MotionSlice[sliced ? Math.Clamp((int)(length / 3.2), Math.Min(FewestSlices, _maxSlices), _maxSlices) : 1];

        var stage = _stages.Find(s => !s.InUse);
        stage ??= NewStage();
        var target = ToRect(window);
        if (!stage.Begin(source, Area(target, origin), anchor.Side, slices.Length, behind != 0 ? behind : anchor.BarWindow, _plan.Accent)) return null;
        var flight = new Flight
        {
            Hwnd = hwnd, Stage = stage, Slices = slices, Anchor = anchor, Origin = origin, Window = target, Opening = opening, Picture = picture,
            Duration = Duration(opening), Opacity = picture is null ? (WindowVeil.IsVeiled(hwnd) ? 255 : WindowVeil.OwnOpacity(hwnd) ?? 255) / 255.0 : 1,
        };
        if (behind != 0) { Conceal(flight); return flight; }
        _flights.Add(flight);
        flight.Created = Now;
        Draw(flight, opening ? 0 : 1);
        Started?.Invoke(hwnd, opening);
        return flight;
    }

    /// <summary>
    /// Ein Durchlauf weit außerhalb des Bildschirms. Danach ist alles übersetzt und mit der Grafikkarte verbunden,
    /// sonst zögerte die erste Bewegung nach dem Start spürbar.
    /// </summary>
    private void Warm()
    {
        var stage = NewStage();
        if (Locate(0)?.BarWindow is not { } bar || bar == 0) return;
        var area = new RECT(-32000, -32000, -31800, -31850);
        var slices = new MotionSlice[40];
        if (!stage.Begin(bar, area, MotionSide.Bottom, slices.Length, 0, _plan.Accent)) return;
        foreach (var openness in new[] { 0, 0.5, 1 })
        {
            MotionShape.Compute(new WindowMotionSettings { Style = _plan.Settings.Style }, openness, ToRect(area), new MotionRect(-31900, -31860, -31890, -31850), MotionSide.Bottom, slices);
            stage.Draw(slices, 0.5, 0.5);
            DwmFlush();
        }
        stage.End();
    }

    private MotionStage NewStage()
    {
        if (!_plan.Reduced && !_composed) { _composed = true; _compositor = MotionGlow.CreateCompositor(); }
        var stage = new MotionStage(_compositor);
        _stages.Add(stage);
        return stage;
    }

    /// <summary>Hinter einem durchscheinenden Fenster wäre das wartende Bild zu sehen.</summary>
    private void Conceal(Flight f) { if (f.Opacity > 0.99 || f.Picture is not null && WindowVeil.OwnOpacity(f.Hwnd) is null or 255) Draw(f, 1); else f.Stage.Draw(Shape(f, 1), 0, 0); }

    private double Duration(bool opening)
    {
        var ms = _plan.Settings.Duration * MotionShape.Pace(_plan.Settings.Style) * (opening ? 1 : 0.88);
        return (_plan.Reduced ? Math.Min(ms, 200) : ms) / 1000;
    }

    private static MotionRect ToRect(RECT r) => new(r.Left, r.Top, r.Right, r.Bottom);

    private static RECT Area(MotionRect a, MotionRect b)
    {
        // Etwas Luft für Leuchtkante und seitliche Schwünge.
        double sway = Math.Max(48, a.Width * 0.16), rise = Math.Max(48, a.Height * 0.06);
        return new RECT((int)(Math.Min(a.Left, b.Left) - sway), (int)(Math.Min(a.Top, b.Top) - rise), (int)(Math.Max(a.Right, b.Right) + sway), (int)(Math.Max(a.Bottom, b.Bottom) + rise));
    }

    /// <summary>Ohne Leiste führt die Bewegung zur Unterkante des Monitors.</summary>
    private static MotionAnchor Edge(IntPtr hwnd)
    {
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        Native.GetMonitorInfo(Native.MonitorFromWindow(hwnd, 2), ref info);
        var m = info.rcMonitor;
        int x = (m.Left + m.Right) / 2, y = m.Bottom;
        return new MotionAnchor(new RECT(x - 24, y - 24, x + 24, y + 24), new RECT(m.Left, y - 48, m.Right, y), MotionSide.Bottom, 0);
    }

    private static MotionRect Origin(MotionOrigin origin, MotionAnchor anchor, RECT window)
    {
        double half = Math.Max(16, Math.Min(anchor.Icon.Width, anchor.Icon.Height) / 2.0);
        MotionRect At(double x, double y) => new(x - half, y - half, x + half, y + half);
        switch (origin)
        {
            case MotionOrigin.BarCenter: return At((anchor.Bar.Left + anchor.Bar.Right) / 2.0, (anchor.Bar.Top + anchor.Bar.Bottom) / 2.0);
            case MotionOrigin.Mouse when Native.GetCursorPos(out var p): return At(p.X, p.Y);
            case MotionOrigin.WindowCenter: return At((window.Left + window.Right) / 2.0, (window.Top + window.Bottom) / 2.0);
            default: return ToRect(anchor.Icon);
        }
    }

    private MotionSlice[] Shape(Flight f, double openness)
    {
        var settings = _plan.Settings;
        // Im Performance-Modus und nach einem Stilwechsel mitten im Flug passt die Zahl der Streifen nicht zum Stil. Dann gilt der einfache Weg.
        if (f.Slices.Length == 1 && MotionShape.IsSliced(settings.Style)) { settings = settings.Clone(); settings.Style = WindowMotionStyle.SmoothZoom; }
        MotionShape.Compute(settings, openness, f.Window, f.Origin, f.Anchor.Side, f.Slices);
        return f.Slices;
    }

    private bool Draw(Flight f, double openness)
    {
        var settings = _plan.Settings;
        var glow = _plan.Reduced || settings.Style == WindowMotionStyle.MinimalMotion ? 0 : Math.Pow(4 * openness * (1 - openness), 0.7) * 0.85 * (settings.Style == WindowMotionStyle.FadeScale ? 0.4 : 1);
        var opacity = _plan.Reduced && MotionShape.IsSliced(settings.Style) ? MotionShape.Smooth(openness / 0.35) : MotionShape.Opacity(settings, openness);
        return f.Stage.Draw(Shape(f, openness), opacity * f.Opacity, glow * Math.Min(1, opacity * 1.2), f.Opening);
    }

    private double Openness(Flight f) => double.IsNaN(f.Start) ? (f.Opening ? 0 : 1) : MotionShape.Openness((Now - f.Start) / f.Duration, f.Opening);

    /// <summary>Kehrt eine laufende Bewegung um, ohne dass sie springt.</summary>
    private void Turn(Flight f, bool opening)
    {
        if (f.Opening == opening) return;
        var at = Openness(f);
        f.Opening = opening;
        f.Duration = Duration(opening);
        f.Landed = double.NaN;
        double low = 0, high = 1;
        for (var i = 0; i < 24; i++)
        {
            var middle = (low + high) / 2;
            if (MotionShape.Openness(middle, opening) < at == opening) low = middle; else high = middle;
        }
        f.Start = Now - low * f.Duration;
        f.Waiting = false;
        if (!opening) WindowVeil.Reveal(f.Hwnd); // Das Fenster selbst wird gleich verkleinert, zu sehen ist nur noch sein Bild.
        Started?.Invoke(f.Hwnd, opening);
    }

    private void Frame()
    {
        var began = Now;
        foreach (var f in _flights.ToArray())
        {
            if (f.Last > 0 && began - f.Last > f.Slowest) (f.Slowest, f.SlowAt) = (began - f.Last, f.Frames);
            if (f.Last > 0 && began - f.Last > 0.011) f.Lost++;
            (f.Last, f.Frames) = (began, f.Frames + 1);
            if (f.Waiting)
            {
                if (Now > f.Deadline) Drop(f);
                continue;
            }
            if (!double.IsNaN(f.Landed)) { Land(f); continue; }
            if (double.IsNaN(f.Start)) { f.Start = Now; Trace($"Erstes Bild nach {(Now - f.Created) * 1000:0.0} ms"); }
            if (f.Opening && !Follow(f)) { Drop(f); continue; }
            var t = (Now - f.Start) / f.Duration;
            if (!Draw(f, MotionShape.Openness(t, f.Opening))) { Drop(f); continue; }
            if (t < 1) continue;
            if (f.Opening)
            {
                if (f.Settling > 0) continue; // Das Programm hat sein Fenster eben noch verschoben.
                f.Landed = Now;
                Land(f);
            }
            else if (_demo.Remove(f)) { Turn(f, true); }
            else Finish(f);
        }
        var work = Now - began;
        foreach (var f in _flights) (f.Work, f.Peak) = (f.Work + work, Math.Max(f.Peak, work));
    }

    /// <summary>Manche Programme setzen ihre Lage erst nach dem Erscheinen. Das Bild gleitet dann mit, statt zu springen.</summary>
    private static bool Follow(Flight f)
    {
        if (!Native.IsWindow(f.Hwnd) || !Native.IsWindowVisible(f.Hwnd) || Native.IsIconic(f.Hwnd)) return false;
        var now = ToRect(WindowStyler.VisibleBounds(f.Hwnd));
        if (now == f.Window) { f.Settling = 0; return true; }
        double Glide(double from, double to) => Math.Abs(to - from) < 1 ? to : from + (to - from) * 0.35;
        f.Window = new MotionRect(Glide(f.Window.Left, now.Left), Glide(f.Window.Top, now.Top), Glide(f.Window.Right, now.Right), Glide(f.Window.Bottom, now.Bottom));
        f.Settling = f.Window == now ? 0 : 1;
        var area = Area(now, f.Origin);
        if (!f.Stage.Covers(area)) f.Stage.Resize(Area(now, new MotionRect(Math.Min(f.Origin.Left, f.Window.Left), Math.Min(f.Origin.Top, f.Window.Top), Math.Max(f.Origin.Right, f.Window.Right), Math.Max(f.Origin.Bottom, f.Window.Bottom))));
        f.Stage.Refresh();
        return true;
    }

    /// <summary>Blendet das echte Fenster samt Schatten unter seinem deckungsgleichen Bild ein und nimmt das Bild erst danach weg.</summary>
    private void Land(Flight f)
    {
        var since = Now - f.Landed;
        if (since < 0.045) { WindowVeil.Fade(f.Hwnd, 0.25 + since / 0.045 * 0.75); return; }
        if (WindowVeil.IsVeiled(f.Hwnd)) { WindowVeil.Reveal(f.Hwnd); return; }
        if (since > 0.075) Finish(f);
    }

    /// <summary>Misst die erreichte Bildrate. War ein Flug nicht flüssig, bekommt der nächste weniger Streifen, sonst langsam wieder mehr.</summary>
    private void Tune(Flight f)
    {
        if (_forcedSlices || f.Slices.Length < FewestSlices || f.Frames < 10 || double.IsNaN(f.Start)) return;
        var screen = Native.GetDC(0);
        var hz = GetDeviceCaps(screen, 116 /* VREFRESH */);
        Native.ReleaseDC(0, screen);
        var goal = Math.Max(0.010, hz > 1 ? 1.0 / hz : 0);
        var reached = (f.Last - f.Start) / f.Frames;
        if (reached > goal * 1.25) _maxSlices = Math.Max(FewestSlices, _maxSlices * 4 / 5);
        else if (reached < goal * 1.05) _maxSlices = Math.Min(MostSlices, _maxSlices + 6);
    }

    private void Finish(Flight f)
    {
        Tune(f);
        _flights.Remove(f);
        _demo.Remove(f);
        if (_onlyProcesses is not null && f.Frames > 0) Log.Info($"Flug: {(f.Opening ? "auf" : "zu")}, {f.Slices.Length} Streifen, {f.Frames} Bilder in {(f.Last - f.Start) * 1000:0} ms, Rechenzeit je Bild {f.Work / f.Frames * 1000:0.00} ms (höchstens {f.Peak * 1000:0.0}), längster Abstand {f.Slowest * 1000:0.0} ms bei Bild {f.SlowAt}, {f.Lost} über 11 ms.");
        WindowVeil.Reveal(f.Hwnd);
        f.Stage.End();
        f.Picture?.Dispose();
        if (!_expected.Contains(f.Hwnd)) SetTransitions(f.Hwnd, true);
        Finished?.Invoke(f.Hwnd, f.Opening);
    }

    /// <summary>Bricht ab und zeigt sofort das echte Fenster.</summary>
    private void Drop(Flight f) => Finish(f);
}

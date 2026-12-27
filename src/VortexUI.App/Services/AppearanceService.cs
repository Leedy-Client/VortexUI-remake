using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace VortexUI.App;

/// <summary>
/// VortexUI App Appearance Engine: gibt fremden Fenstern ein eigenes Aussehen, solange VortexUI aktiv ist.
/// Drei Wege, alle von außen: dokumentierte DWM-Attribute, die Fensterdurchsicht von Windows und eigene VortexUI-Fenster
/// direkt unter und über dem Ziel. Angefasst werden nur Programme, für die es ein Profil gibt.
/// Läuft in einem eigenen Thread, damit ein hängendes Programm die Oberfläche nicht aufhält.
/// </summary>
public sealed class AppearanceService
{
    private sealed record Plan(IReadOnlyList<AppProfile> Profiles, string Accent);

    private sealed class Skin(AppWindow window, AppTraits traits, StyledWindow original)
    {
        public AppWindow Window { get; set; } = window;
        public AppTraits Traits { get; set; } = traits;
        public StyledWindow Original { get; } = original;
        public AppDesign Design { get; set; } = new();
        public SkinLook Look { get; set; } = null!;
        public NativeLook Native { get; set; } = NativeLook.Unchanged;
        public SkinWindow? Blur, Under, Over;
        /// <summary>Im Vollbild ruht das Design.</summary>
        public bool Suspended;
        public bool Shown;
        public long ShowAfter;
        public IntPtr Handle => Window.Handle;
        public IEnumerable<SkinWindow> Layers => new[] { Over, Under, Blur }.OfType<SkinWindow>();
    }

    private const uint EventForeground = 3, EventMinimizeStart = 0x16, EventMinimizeEnd = 0x17, EventDestroy = 0x8001, EventHide = 0x8003, EventLocation = 0x800B, EventCloaked = 0x8017, EventUncloaked = 0x8018;

    private readonly VortexHost _host;
    private readonly Dictionary<IntPtr, Skin> _skins = [];
    private readonly Dictionary<uint, List<IntPtr>> _hooks = [];
    private readonly HashSet<IntPtr> _moved = [];
    private readonly Native.WinEventProc _eventProc;
    /// <summary>Nur für Tests: beschränkt die Engine auf bestimmte Fenster.</summary>
    private readonly HashSet<IntPtr>? _only;
    private Dispatcher? _engine;
    private DispatcherTimer? _appear, _keep;
    private IntPtr _foregroundHook;
    private Plan _plan = new([], "#A63BFF");
    private string _journal = "";
    private volatile IReadOnlyDictionary<IntPtr, AppTraits> _status = new Dictionary<IntPtr, AppTraits>();
    private bool _tracking;

    /// <summary>Die Vorschau lässt fremde Fenster in Ruhe, außer es wurde beim Start ausdrücklich verlangt.</summary>
    public bool AllowInPreview { get; set; }
    public bool IsRunning => _engine is not null;
    /// <summary>Ob Designs gerade wirken könnten, also VortexUI aktiv ist.</summary>
    public bool CanRun => _host.IsActive || _host.Preview && AllowInPreview;
    /// <summary>Kommt im UI-Thread, wenn sich gestaltete Fenster oder ihre Fähigkeiten geändert haben.</summary>
    public event Action? Changed;

    public AppearanceService(VortexHost host)
    {
        _host = host;
        _eventProc = OnEvent;
        if (Environment.GetEnvironmentVariable("VORTEXUI_FENSTER") is { Length: > 0 } list) _only = [.. list.Split(',').Select(h => (IntPtr)long.Parse(h))];
    }

    // ---------------------------------------------------------------- UI-Thread

    /// <summary>Übernimmt geänderte Profile oder Farben. Startet und beendet die Engine nach Bedarf.</summary>
    public void Refresh()
    {
        var settings = _host.Settings.Current.Appearance;
        var profiles = settings.Enabled && CanRun ? settings.Profiles.Where(p => p.Enabled).ToList() : [];
        if (profiles.Count == 0) { Stop(); return; }
        if (!_tracking) { _tracking = true; _host.Windows.Changed += Sync; }
        // Kopie, weil die Engine in einem anderen Thread liest, während in den Einstellungen Regler gezogen werden.
        var plan = new Plan([.. profiles.Select(p => new AppProfile { Key = p.Key, Name = p.Name, Design = p.Design.Clone() })], Hex(_host.Theme.Accent));
        Ensure().BeginInvoke(() => { _plan = plan; SyncNow(); });
    }

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private Dispatcher Ensure()
    {
        if (_engine is not null) return _engine;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            _engine = Dispatcher.CurrentDispatcher;
            _engine.UnhandledException += (_, e) => { Log.Error("App-Designs", e.Exception); e.Handled = true; };
            _appear = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(40) };
            _appear.Tick += (_, _) => Appear();
            // Manche Programme ändern ihre Ebene ohne Meldung (z. B. „immer im Vordergrund“). Ein ruhiger Takt zieht das nach.
            _keep = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
            _keep.Tick += (_, _) => { foreach (var skin in _skins.Values) Order(skin); };
            _foregroundHook = Native.SetWinEventHook(EventForeground, EventForeground, 0, _eventProc, 0, 0, 0);
            ready.Set();
            Dispatcher.Run();
        }) { Name = "VortexUI App-Designs", IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        Log.Info("App-Designs aktiv.");
        return _engine!;
    }

    /// <summary>Setzt alle Fenster zurück und wartet darauf. Hängt ein Programm, bleibt es in der Merkliste und der Wächter holt es nach.</summary>
    public void Stop()
    {
        if (_tracking) { _tracking = false; _host.Windows.Changed -= Sync; }
        if (_engine is not { } engine) return;
        _engine = null;
        var done = engine.InvokeAsync(() =>
        {
            foreach (var skin in _skins.Values.ToList()) Detach(skin);
            foreach (var pid in _hooks.Keys.ToList()) Unhook(pid);
            Native.UnhookWinEvent(_foregroundHook);
            _appear!.Stop();
            _keep!.Stop();
            SaveJournal();
            Publish();
            engine.BeginInvokeShutdown(DispatcherPriority.Background);
        });
        if (done.Wait(TimeSpan.FromSeconds(3)) != DispatcherOperationStatus.Completed) Log.Warn("App-Designs: Ein Programm reagiert nicht, das Zurücksetzen dauert länger.");
        else Log.Info("App-Designs zurückgenommen.");
    }

    /// <summary>Fähigkeiten eines offenen Fensters. Für gestaltete Fenster gilt der Stand vor der Änderung.</summary>
    public AppTraits TraitsOf(AppWindow window) => _status.TryGetValue(window.Handle, out var traits) ? traits : WindowStyler.Inspect(window.Handle, window.ProcessId);
    public int StyledCount(Func<IntPtr, bool>? filter = null) => filter is null ? _status.Count : _status.Keys.Count(filter);

    // ---------------------------------------------------------------- Engine-Thread

    private void Sync() => _engine?.BeginInvoke(DispatcherPriority.Normal, SyncNow);

    private AppProfile? Match(AppWindow window)
    {
        if (_only is not null && !_only.Contains(window.Handle)) return null;
        if (AppSupport.Blocked(window.ExePath, Native.ClassName(window.Handle)) is not null || window.ProcessId == Environment.ProcessId) return null;
        return _plan.Profiles.FirstOrDefault(p => p.Key.Equals(window.AppId, StringComparison.OrdinalIgnoreCase) || p.Key.Equals(window.ExePath, StringComparison.OrdinalIgnoreCase))
            ?? _plan.Profiles.FirstOrDefault(p => AppCatalog.Matches(p.Key, window));
    }

    private void SyncNow()
    {
        if (_engine is null) return;
        var windows = _host.Windows.Windows;
        var changed = false;
        foreach (var window in windows)
        {
            if (WindowVeil.IsVeiled(window.Handle)) continue; // Fliegt gerade aus der Leiste. Nach der Landung kommt die Fensterliste noch einmal.
            var known = _skins.TryGetValue(window.Handle, out var skin);
            if (known && !WindowStyler.IsSame(skin!.Original)) { Detach(skin); (known, changed) = (false, true); }
            if (Match(window) is not { } profile)
            {
                if (known) { Detach(skin!); changed = true; }
                continue;
            }
            if (!known)
            {
                if (Native.IsHungAppWindow(window.Handle)) continue; // Die nächste Änderung der Fensterliste versucht es erneut.
                skin = new Skin(window, WindowStyler.Inspect(window.Handle, window.ProcessId), WindowStyler.Remember(window.Handle, window.ProcessId));
                _skins[window.Handle] = skin;
                changed = true;
                if (!skin.Traits.NoAccess) Hook(window.ProcessId);
            }
            skin!.Window = window;
            changed |= Style(skin, profile.Design);
        }
        // Nicht mehr gelistet heißt geschlossen oder auf einem anderen virtuellen Desktop. Nur Geschlossenes wird vergessen.
        foreach (var skin in _skins.Values.Where(s => windows.All(w => w.Handle != s.Handle)).ToList())
        {
            if (!WindowStyler.IsSame(skin.Original)) { Detach(skin); changed = true; }
            else Place(skin);
        }
        SaveJournal();
        _keep!.IsEnabled = _skins.Values.Any(s => s.Layers.Any());
        if (changed) Publish();
    }

    private bool Style(Skin skin, AppDesign design)
    {
        if (skin.Traits.NoAccess) return false;
        var look = SkinLook.From(design, _plan.Accent);
        var native = design.ToNative(_plan.Accent);
        var rejected = skin.Traits.Rejected;
        if (native != skin.Native)
        {
            skin.Native = native;
            // Vor der Änderung notieren, was gleich verändert wird: Ein Absturz genau dazwischen bliebe sonst ohne Spur.
            SaveJournal(skin);
            if (!skin.Suspended)
            {
                rejected = WindowStyler.Apply(skin.Original, native) is { Count: > 0 } r ? r : null;
                foreach (var feature in rejected ?? []) Log.Warn($"App-Designs: {skin.Window.Title} erlaubt „{AppSupport.NameOf(feature)}“ nicht.");
            }
        }
        (skin.Design, skin.Look) = (design, look);
        var layered = !skin.Traits.Layered;
        Need(ref skin.Under, design.HasFrame || design.HasTint && layered, () => new SkinWindow(SkinPart.Under));
        Need(ref skin.Over, design.HasGloss, () => new SkinWindow(SkinPart.Over));
        Need(ref skin.Blur, design.HasBlur && layered, () => new SkinWindow(null));
        Place(skin);
        if (skin.Traits.Rejected is null && rejected is null || skin.Traits.Rejected?.SequenceEqual(rejected ?? []) == true) return false;
        skin.Traits = skin.Traits with { Rejected = rejected };
        return true;
    }

    private static void Need(ref SkinWindow? layer, bool wanted, Func<SkinWindow> create)
    {
        if (wanted && layer is null) layer = create();
        else if (!wanted && layer is not null) { layer.CloseForGood(); layer = null; }
    }

    private void Detach(Skin skin)
    {
        foreach (var layer in skin.Layers) layer.CloseForGood();
        _skins.Remove(skin.Handle);
        if (!WindowStyler.Restore(skin.Original)) _unfinished.Add(skin.Original);
        if (_skins.Values.All(s => s.Window.ProcessId != skin.Window.ProcessId)) Unhook(skin.Window.ProcessId);
    }

    /// <summary>Fenster, deren Programm beim Zurücksetzen nicht reagiert hat.</summary>
    private readonly List<StyledWindow> _unfinished = [];

    private void SaveJournal(Skin? next = null)
    {
        _unfinished.RemoveAll(WindowStyler.Restore);
        var list = _skins.Values.Where(s => s != next).Select(s => s.Original).Concat(_unfinished).Where(w => w.AddedLayer || w.Touched.Count > 0).ToList();
        if (next is not null) list.Add(WindowStyler.Expect(next.Original, next.Native));
        var key = string.Join('|', list.Select(w => $"{w.Handle}:{w.ProcessId}:{w.AddedLayer}:{string.Join(',', w.Touched.Order())}"));
        if (key == _journal) return;
        _journal = key;
        WindowStyler.SaveJournal(list);
    }

    private void Publish()
    {
        _status = _skins.ToDictionary(p => p.Key, p => p.Value.Traits);
        _host.Ui(() => Changed?.Invoke());
    }

    // ---------------------------------------------------------------- Fenster verfolgen

    private void Hook(uint pid)
    {
        if (_hooks.ContainsKey(pid)) return;
        _hooks[pid] = [.. new[] { (EventMinimizeStart, EventMinimizeEnd), (EventDestroy, EventHide), (EventLocation, EventLocation), (EventCloaked, EventUncloaked) }
            .Select(r => Native.SetWinEventHook(r.Item1, r.Item2, 0, _eventProc, pid, 0, 0 /* OUTOFCONTEXT: kein Code im fremden Prozess */))];
    }

    private void Unhook(uint pid)
    {
        if (_hooks.Remove(pid, out var hooks)) foreach (var hook in hooks) Native.UnhookWinEvent(hook);
    }

    private void OnEvent(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != 0 || idChild != 0) return;
        if (evt == EventForeground)
        {
            foreach (var skin in _skins.Values) Order(skin);
            return;
        }
        if (!_skins.TryGetValue(hwnd, out var moved)) return;
        if (evt is EventMinimizeStart or EventDestroy or EventHide or EventCloaked) { HideLayers(moved); if (evt == EventDestroy) Sync(); return; }
        // Beim Ziehen kommen sehr viele Meldungen. Gezeichnet wird einmal je Durchlauf mit der neuesten Position.
        if (!_moved.Add(hwnd) || _moved.Count > 1) return;
        _engine?.BeginInvoke(DispatcherPriority.Render, () =>
        {
            var list = _moved.ToList();
            _moved.Clear();
            foreach (var handle in list) if (_skins.TryGetValue(handle, out var skin)) Place(skin);
        });
    }

    private static void HideLayers(Skin skin)
    {
        skin.Shown = false;
        foreach (var layer in skin.Layers) layer.HideNow();
    }

    private void Place(Skin skin)
    {
        var hwnd = skin.Handle;
        var visible = Native.IsWindowVisible(hwnd) && !Native.IsIconic(hwnd) && !Native.IsCloaked(hwnd) && !WindowVeil.IsVeiled(hwnd);
        var screen = new RECT(int.MinValue, int.MinValue, int.MaxValue, int.MaxValue);
        if (visible)
        {
            var info = new MONITORINFOEX { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFOEX>() };
            var known = Native.GetMonitorInfo(Native.MonitorFromWindow(hwnd, 2), ref info);
            if (known) screen = info.rcMonitor;
            Suspend(skin, known && WindowActions.IsFullscreen(hwnd, screen));
        }
        if (!visible || skin.Suspended) { HideLayers(skin); return; }
        if (!skin.Shown)
        {
            // Windows blendet Fenster beim Öffnen und Wiederherstellen ein. Die eigenen Flächen warten das ab, sonst stünden sie kurz allein da.
            (skin.Shown, skin.ShowAfter) = (true, Environment.TickCount64 + 220);
            _appear!.Start();
            return;
        }
        if (Environment.TickCount64 < skin.ShowAfter) return;

        var bounds = WindowStyler.VisibleBounds(hwnd);
        var zoomed = Native.IsZoomed(hwnd);
        // Maximierte Fenster ragen ein paar Pixel über den Monitor hinaus. Windows schneidet das ab, eigene Flächen lägen sonst auf dem Nachbarmonitor.
        if (zoomed) bounds = new RECT(Math.Max(bounds.Left, screen.Left), Math.Max(bounds.Top, screen.Top), Math.Min(bounds.Right, screen.Right), Math.Min(bounds.Bottom, screen.Bottom));
        var scale = WindowStyler.Scale(hwnd);
        var radius = zoomed ? 0 : skin.Native.Corners switch { 1 => 0, 3 => 4, 2 => 8, _ => skin.Original.Corners switch { 1 => 0, 3 => 4, _ => 8 } };
        if (skin.Under is { } under)
        {
            // Maximiert ist rundherum kein Platz: Umrandung und Schatten entfallen, die Tönung bleibt.
            var look = zoomed ? skin.Look with { OutlineWidth = 0, Shadow = 0, Glow = 0 } : skin.Look;
            var pad = zoomed ? 0 : (int)Math.Ceiling(look.Padding * scale);
            under.Visual!.Set(look, radius, new Thickness(pad / scale));
            under.Place(new RECT(bounds.Left - pad, bounds.Top - pad, bounds.Right + pad, bounds.Bottom + pad));
        }
        if (skin.Over is { } over)
        {
            over.Visual!.Set(skin.Look, radius, new Thickness(0));
            over.Place(bounds);
        }
        if (skin.Blur is { } blur)
        {
            blur.SetAcrylic(skin.Look.Tint, radius);
            blur.Place(bounds);
        }
        Order(skin);
    }

    /// <summary>Zeigt Flächen, deren Wartezeit vorbei ist.</summary>
    private void Appear()
    {
        var waiting = _skins.Values.Where(s => s.Shown && s.Layers.Any(l => !l.IsPlaced)).ToList();
        foreach (var skin in waiting.Where(s => Environment.TickCount64 >= s.ShowAfter)) Place(skin);
        if (waiting.Count == 0) _appear!.Stop();
    }

    /// <summary>Hält die eigenen Flächen genau an ihrem Fenster: Glanz direkt darüber, Rahmen und Unschärfe direkt darunter.</summary>
    private static void Order(Skin skin)
    {
        if (!skin.Shown) return;
        var after = skin.Handle;
        foreach (var layer in new[] { skin.Under, skin.Blur })
        {
            if (layer is not { IsPlaced: true }) continue;
            if (Neighbor(after, 2 /* NEXT */) != layer.Handle || IsTopmost(layer.Handle) != IsTopmost(after)) layer.MoveBelow(after);
            after = layer.Handle;
        }
        if (skin.Over is not { IsPlaced: true } over) return;
        var above = Neighbor(skin.Handle, 3 /* PREV */);
        var topmost = IsTopmost(skin.Handle);
        if (above == over.Handle && IsTopmost(above) == topmost) return;
        if (above == over.Handle) above = Neighbor(above, 3);
        over.MoveBelow(above != 0 && IsTopmost(above) == topmost ? above : topmost ? Native.HWND_TOPMOST : IsTopmost(over.Handle) ? Native.HWND_NOTOPMOST : Native.HWND_TOP);
    }

    private static bool IsTopmost(IntPtr hwnd) => (Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64() & Native.WS_EX_TOPMOST) != 0;

    /// <summary>
    /// Nächstes sichtbares Fenster in der Reihenfolge. Direkt über einem Fenster liegen oft unsichtbare Hilfsfenster von ihm selbst, etwa für die Tastatureingabe.
    /// Eine Fläche dazwischen zu schieben, brächte Windows bei „immer im Vordergrund“ durcheinander.
    /// </summary>
    private static IntPtr Neighbor(IntPtr hwnd, uint direction)
    {
        for (var i = 0; i < 400; i++)
        {
            hwnd = Native.GetWindow(hwnd, direction);
            if (hwnd == 0 || Native.IsWindowVisible(hwnd)) return hwnd;
        }
        return 0;
    }

    /// <summary>Im Vollbild (Video, Präsentation) sollen weder Durchsicht noch Rahmen stören.</summary>
    private void Suspend(Skin skin, bool on)
    {
        if (skin.Suspended == on) return;
        skin.Suspended = on;
        WindowStyler.Apply(skin.Original, on ? skin.Native with { Alpha = null, Border = null } : skin.Native);
        SaveJournal();
    }

    // ---------------------------------------------------------------- Eigene Flächen

    /// <summary>Eigenes Fenster hinter oder über dem Ziel. Nimmt nie den Fokus, lässt jeden Klick durch und erscheint in keiner Fensterliste.</summary>
    private sealed class SkinWindow : Window
    {
        private readonly HwndSource _source;
        private RECT _rect;
        private (Color, double) _acrylic;
        private bool _closing;

        public IntPtr Handle { get; }
        public SkinVisual? Visual { get; }
        public bool IsPlaced { get; private set; }

        /// <param name="part">Null: Fläche mit der Windows-Unschärfe „Acryl“.</param>
        public SkinWindow(SkinPart? part)
        {
            Title = "VortexUI App-Design";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = ShowActivated = Focusable = IsHitTestVisible = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            (Left, Top, Width, Height) = (-32000, -32000, 10, 10);
            Background = Brushes.Transparent;
            if (part is { } p) { AllowsTransparency = true; Content = Visual = new SkinVisual(p); }
            Handle = new WindowInteropHelper(this).EnsureHandle();
            _source = HwndSource.FromHwnd(Handle)!;
            Native.AddExStyle(Handle, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT, Native.WS_EX_APPWINDOW);
            var on = 1;
            Native.DwmSetWindowAttribute(Handle, 3 /* TRANSITIONS_FORCEDISABLED */, ref on, 4);
            Native.DwmSetWindowAttribute(Handle, 12 /* EXCLUDED_FROM_PEEK */, ref on, 4);
            if (part is not null) return;

            _source.CompositionTarget!.BackgroundColor = Colors.Transparent;
            _source.AddHook(AcrylicFrame);
            // Acryl zeichnet Windows nur in Fenstern mit Titelleiste, sonst bleibt eine graue Fläche. Sichtbar ist die Leiste nicht, siehe AcrylicFrame.
            const long caption = 0xC00000, buttons = 0x80000 | 0x20000 | 0x10000;
            Native.SetWindowLongPtr(Handle, Native.GWL_STYLE, (IntPtr)(Native.GetWindowLongPtr(Handle, Native.GWL_STYLE).ToInt64() & ~buttons | caption));
            Native.SetWindowPos(Handle, 0, 0, 0, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOZORDER | Native.SWP_NOOWNERZORDER | Native.SWP_NOMOVE | Native.SWP_NOSIZE | 0x20 /* FRAMECHANGED */);
            var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            DwmExtendFrameIntoClientArea(Handle, ref margins);
            int acrylic = 3, none = unchecked((int)0xFFFFFFFE);
            Native.DwmSetWindowAttribute(Handle, 38 /* SYSTEMBACKDROP_TYPE */, ref acrylic, 4);
            Native.DwmSetWindowAttribute(Handle, 34 /* BORDER_COLOR */, ref none, 4);
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct MARGINS { public int Left, Right, Top, Bottom; }
        [System.Runtime.InteropServices.DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);

        /// <summary>Die Fläche reicht über die Titelleiste, und der Rahmen gilt immer als aktiv: Nur dann zeichnet Windows Acryl, obwohl dieses Fenster nie den Fokus hat.</summary>
        private IntPtr AcrylicFrame(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == 0x83 /* WM_NCCALCSIZE */ && wParam != 0) { handled = true; return 0; }
            if (msg != 0x86 /* WM_NCACTIVATE */) return 0;
            handled = true;
            return Native.DefWindowProc(hwnd, 0x86, 1, -1);
        }

        public void SetAcrylic(Color tint, double radius)
        {
            if (_acrylic == (tint, radius)) return;
            _acrylic = (tint, radius);
            int dark = 0.299 * tint.R + 0.587 * tint.G + 0.114 * tint.B < 128 ? 1 : 0, corners = radius switch { 0 => 1, < 6 => 3, _ => 2 };
            Native.DwmSetWindowAttribute(Handle, 20 /* IMMERSIVE_DARK_MODE */, ref dark, 4);
            Native.DwmSetWindowAttribute(Handle, 33 /* CORNER_PREFERENCE */, ref corners, 4);
        }

        public void Place(RECT rect)
        {
            if (IsPlaced && rect.Left == _rect.Left && rect.Top == _rect.Top && rect.Right == _rect.Right && rect.Bottom == _rect.Bottom) return;
            _rect = rect;
            const uint flags = Native.SWP_NOACTIVATE | Native.SWP_NOZORDER | Native.SWP_NOOWNERZORDER;
            Native.SetWindowPos(Handle, 0, rect.Left, rect.Top, rect.Width, rect.Height, flags);
            if (IsPlaced) return;
            IsPlaced = true;
            Show();
            Native.SetWindowPos(Handle, 0, rect.Left, rect.Top, rect.Width, rect.Height, flags);
            if (Visual is not null) Visual.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
            else Native.SendMessage(Handle, 0x86, 1, 0);
        }

        public void MoveBelow(IntPtr other) =>
            Native.SetWindowPos(Handle, other, 0, 0, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOOWNERZORDER);

        public void HideNow() { if (!IsPlaced) return; IsPlaced = false; Hide(); }
        public void CloseForGood() { if (_closing) return; _closing = true; IsPlaced = false; Close(); }
    }
}

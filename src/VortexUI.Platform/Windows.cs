using System.Runtime.InteropServices;
using VortexUI.Core;

namespace VortexUI.Platform;

public sealed record AppWindow(IntPtr Handle, string Title, uint ProcessId, string? ExePath, string? AppId, bool IsMinimized)
{
    /// <summary>Fenster mit gleichem Schlüssel gehören zur selben Schaltfläche.</summary>
    public string GroupKey => AppId ?? ExePath?.ToLowerInvariant() ?? $"pid:{ProcessId}";
}

/// <summary>Verfolgt offene Programmfenster ereignisgesteuert (WinEvents und Shell-Hook) statt durch ständiges Abfragen.</summary>
public sealed class WindowTracker : IDisposable
{
    private const uint EventForeground = 3, EventMinimizeStart = 0x16, EventMinimizeEnd = 0x17,
        EventCreate = 0x8000, EventHide = 0x8003, EventLocation = 0x800B, EventNameChange = 0x800C, EventCloaked = 0x8017, EventUncloaked = 0x8018;

    private readonly MessageThread _thread = new("VortexUI Fenster");
    private readonly Native.WinEventProc _eventProc;
    private readonly Native.WndProc _wndProc;
    private readonly List<IntPtr> _hooks = [];
    private readonly Timer _refresh;
    private readonly HashSet<IntPtr> _flashing = [];
    private readonly Lock _gate = new();
    private readonly uint _shellHookMessage = Native.RegisterWindowMessage("SHELLHOOK"), _taskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");
    private IntPtr _hwnd;
    private int _pending;

    public IReadOnlyList<AppWindow> Windows { get; private set; } = [];
    public IntPtr Foreground { get; private set; }

    /// <summary>Wohin Windows ein Fenster beim Verkleinern fliegen lässt. Wird sofort und in einem Hintergrundthread gefragt.</summary>
    public Func<IntPtr, RECT?>? MinimizeTarget { get; set; }

    /// <summary>Kommt aus einem Hintergrundthread.</summary>
    public event Action? Changed;
    public event Action<IntPtr>? ForegroundChanged;
    /// <summary>Explorer hat eine Taskleiste wieder eingeblendet (z. B. nach einem Neustart).</summary>
    public event Action? TaskbarShown;

    public WindowTracker()
    {
        _eventProc = OnEvent;
        _wndProc = WndProc;
        _refresh = new Timer(_ => Refresh());
        _thread.Invoke(() =>
        {
            Hook(EventForeground, EventForeground);
            Hook(EventMinimizeStart, EventMinimizeEnd);
            Hook(EventCreate, EventHide);
            Hook(EventNameChange, EventNameChange);
            Hook(EventCloaked, EventUncloaked);

            var cls = new WNDCLASSEX
            {
                cbSize = Marshal.SizeOf<WNDCLASSEX>(), lpszClassName = "VortexUI.ShellHook",
                hInstance = Native.GetModuleHandle(null), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            };
            Native.RegisterClassEx(ref cls);
            _hwnd = Native.CreateWindowEx(0, cls.lpszClassName, null, 0, 0, 0, 0, 0, 0, 0, cls.hInstance, 0);
            Native.RegisterShellHookWindow(_hwnd);
        });
        Foreground = Native.GetForegroundWindow();
        Schedule();
    }

    private void Hook(uint min, uint max) => _hooks.Add(Native.SetWinEventHook(min, max, 0, _eventProc, 0, 0, 0 /* OUTOFCONTEXT */));

    private void OnEvent(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != 0 || idChild != 0 || hwnd == 0) return; // Nur Fenster selbst, keine Steuerelemente darin.
        if (evt == EventForeground)
        {
            Foreground = hwnd;
            lock (_gate) _flashing.Remove(hwnd);
            ForegroundChanged?.Invoke(hwnd);
        }
        if (evt == 0x8002 /* SHOW */ && Native.ClassName(hwnd) is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") TaskbarShown?.Invoke();
        Schedule();
    }

    private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == _shellHookMessage && (wParam.ToInt64() & 0x7FFF) == 5 && MinimizeTarget is { } target) // HSHELL_GETMINRECT
        {
            try
            {
                if (target(Marshal.ReadIntPtr(lParam)) is { } r)
                {
                    // SHELLHOOKINFO: Fenster, danach ein Rechteck aus vier kurzen Zahlen.
                    var i = IntPtr.Size;
                    foreach (var value in new[] { r.Left, r.Top, r.Right, r.Bottom }) { Marshal.WriteInt16(lParam, i, (short)value); i += 2; }
                    return 1;
                }
            }
            catch (Exception ex) { Log.Error("Ziel beim Verkleinern", ex); }
        }
        if (msg == _taskbarCreated && msg != 0) Native.RegisterShellHookWindow(hwnd); // Mit dem Explorer geht die Anmeldung verloren.
        if (msg == _shellHookMessage && (wParam.ToInt64() & 0xFFFF) == 0x8006) // HSHELL_FLASH
        {
            lock (_gate) if (lParam != Foreground) _flashing.Add(lParam);
            Schedule();
            return 0;
        }
        return Native.DefWindowProc(hwnd, msg, wParam, lParam);
    }

    public bool IsFlashing(IntPtr hwnd) { lock (_gate) return _flashing.Contains(hwnd); }

    /// <summary>Liest die Fensterliste neu, obwohl Windows nichts gemeldet hat.</summary>
    public void Poke() => Schedule();

    /// <summary>Fasst Ereignissalven (z. B. beim Start eines Browsers) zu einer Abfrage zusammen.</summary>
    private void Schedule()
    {
        if (Interlocked.Exchange(ref _pending, 1) == 0) _refresh.Change(70, Timeout.Infinite);
    }

    private void Refresh()
    {
        Interlocked.Exchange(ref _pending, 0);
        try
        {
            var list = new List<AppWindow>();
            Native.EnumWindows((hwnd, _) => { if (Describe(hwnd) is { } w) list.Add(w); return true; }, 0);
            // EnumWindows liefert Z-Reihenfolge. Für eine ruhige Leiste zählt die bisherige Reihenfolge.
            var order = Windows.Select((w, i) => (w.Handle, i)).ToDictionary(p => p.Handle, p => p.i);
            var sorted = list.OrderBy(w => order.GetValueOrDefault(w.Handle, int.MaxValue)).ToList();
            lock (_gate) _flashing.RemoveWhere(h => !Native.IsWindow(h));
            Windows = sorted;
            Changed?.Invoke();
        }
        catch (Exception ex) { Log.Error("Fensterliste", ex); }
    }

    /// <summary>Einmalige Liste, wenn die laufende Verfolgung nicht gestartet ist.</summary>
    public static List<AppWindow> Snapshot()
    {
        var list = new List<AppWindow>();
        Native.EnumWindows((hwnd, _) => { if (Describe(hwnd) is { } w) list.Add(w); return true; }, 0);
        return list;
    }

    public static AppWindow? Describe(IntPtr hwnd)
    {
        if (!Native.IsWindowVisible(hwnd)) return null;
        var ex = Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64();
        var appWindow = (ex & Native.WS_EX_APPWINDOW) != 0;
        if (!appWindow && ((ex & (Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE)) != 0 || Native.GetWindow(hwnd, 4 /* OWNER */) != 0)) return null;
        if (Native.IsCloaked(hwnd) && !WindowVeil.IsVeiled(hwnd)) return null; // Angehaltene Store-Apps und andere virtuelle Desktops.
        var title = Native.WindowTitle(hwnd);
        if (title.Length == 0) return null;
        var kind = Native.ClassName(hwnd);
        if (kind is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow") return null;
        return Identify(hwnd, title);
    }

    /// <summary>Zu welchem Programm ein Fenster gehört, auch wenn es noch keinen Titel hat. Null, wenn es nicht mehr existiert.</summary>
    public static AppWindow? Identify(IntPtr hwnd, string? title = null)
    {
        if (Native.GetWindowThreadProcessId(hwnd, out var pid) == 0) return null;
        var kind = Native.ClassName(hwnd);
        // Ordnerfenster nennen ihre Kennung nicht selbst, im App-Verzeichnis stehen sie als eigenes Programm.
        var id = AppIdOf(hwnd) ?? Native.ProcessAppId(pid) ?? (kind == "CabinetWClass" ? "Microsoft.Windows.Explorer" : null);
        return new AppWindow(hwnd, title ?? "", pid, Native.ProcessPath(pid), id, Native.IsIconic(hwnd));
    }

    private static string? AppIdOf(IntPtr hwnd)
    {
        var iid = typeof(IPropertyStore).GUID;
        if (Native.SHGetPropertyStoreForWindow(hwnd, ref iid, out var store) != 0) return null;
        try
        {
            var key = PROPERTYKEY.AppUserModelId;
            if (store.GetValue(ref key, out var value) != 0) return null;
            try { return value.vt == 31 ? Marshal.PtrToStringUni(value.ptr) is { Length: > 0 } s ? s : null : null; }
            finally { Native.PropVariantClear(ref value); }
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    public void Dispose()
    {
        _thread.Invoke(() =>
        {
            foreach (var hook in _hooks) Native.UnhookWinEvent(hook);
            Native.DeregisterShellHookWindow(_hwnd);
            Native.DestroyWindow(_hwnd);
            Native.UnregisterClass("VortexUI.ShellHook", Native.GetModuleHandle(null));
        });
        _thread.Dispose();
        _refresh.Dispose();
    }
}

public static class WindowActions
{
    public static void Activate(IntPtr hwnd)
    {
        if (Native.IsIconic(hwnd)) Native.ShowWindowAsync(hwnd, Native.SW_RESTORE);
        ForceForeground(hwnd);
    }

    public static void Minimize(IntPtr hwnd) => Native.ShowWindowAsync(hwnd, Native.SW_MINIMIZE);
    public static void ToggleMaximize(IntPtr hwnd) => Native.ShowWindowAsync(hwnd, Native.IsZoomed(hwnd) ? Native.SW_RESTORE : Native.SW_MAXIMIZE);
    public static void Close(IntPtr hwnd) => Native.PostMessage(hwnd, Native.WM_SYSCOMMAND, 0xF060 /* SC_CLOSE */, 0);

    public static bool IsTopmost(IntPtr hwnd) => (Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE) & 0x8 /* WS_EX_TOPMOST */) != 0;
    public static void SetTopmost(IntPtr hwnd, bool on) =>
        Native.SetWindowPos(hwnd, on ? Native.HWND_TOPMOST : Native.HWND_NOTOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_ASYNCWINDOWPOS);

    /// <summary>Legt ein Fenster auf eine Hälfte seines Monitors. Im Hintergrund, weil das Wiederherstellen auf das fremde Programm wartet.</summary>
    public static void Snap(IntPtr hwnd, bool left) => Task.Run(() =>
    {
        if (Native.IsHungAppWindow(hwnd)) return;
        if (Native.IsZoomed(hwnd)) Native.ShowWindow(hwnd, Native.SW_RESTORE);
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        if (!Native.GetMonitorInfo(Native.MonitorFromWindow(hwnd, 2), ref info) || !Native.GetWindowRect(hwnd, out var outer)) return;
        // Fenster haben links, rechts und unten einen unsichtbaren Rand. Er darf über die Hälfte hinausragen.
        if (Native.DwmGetWindowAttribute(hwnd, 9 /* EXTENDED_FRAME_BOUNDS */, out RECT seen, Marshal.SizeOf<RECT>()) != 0) seen = outer;
        var work = info.rcWork;
        int half = (work.Right - work.Left) / 2, x = left ? work.Left : work.Left + half, width = left ? half : work.Right - x;
        Native.SetWindowPos(hwnd, 0, x - (seen.Left - outer.Left), work.Top - (seen.Top - outer.Top), width + outer.Width - seen.Width, work.Bottom - work.Top + outer.Height - seen.Height,
            Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_ASYNCWINDOWPOS);
    });

    /// <summary>Windows verweigert Hintergrundprozessen den Vordergrund. Reicht der direkte Weg nicht, wird die Eingabe kurz gekoppelt.</summary>
    public static bool ForceForeground(IntPtr hwnd)
    {
        if (Native.SetForegroundWindow(hwnd) && Native.GetForegroundWindow() == hwnd) return true;
        var current = Native.GetForegroundWindow();
        var target = Native.GetWindowThreadProcessId(current, out _);
        var self = Native.GetCurrentThreadId();
        if (current != 0 && target != self && !Native.IsHungAppWindow(current))
        {
            Native.AttachThreadInput(self, target, true);
            try { Native.BringWindowToTop(hwnd); Native.SetForegroundWindow(hwnd); }
            finally { Native.AttachThreadInput(self, target, false); }
        }
        if (Native.GetForegroundWindow() != hwnd) Native.SwitchToThisWindow(hwnd, true);
        return Native.GetForegroundWindow() == hwnd;
    }

    /// <summary>Bedeckt das Fenster seinen Monitor vollständig (Spiel, Video)?</summary>
    public static bool IsFullscreen(IntPtr hwnd, RECT monitor)
    {
        if (hwnd == 0 || !Native.IsWindowVisible(hwnd) || Native.IsIconic(hwnd) || Native.IsCloaked(hwnd)) return false;
        if (Native.ClassName(hwnd) is "Progman" or "WorkerW" or "XamlExplorerHostIslandWindow" or "MultitaskingViewFrame" or "ForegroundStaging" or "Windows.UI.Core.CoreWindow") return false;
        if (!Native.GetWindowRect(hwnd, out var r)) return false;
        // Maximierte Fenster füllen den Schirm auch, wenn keine Leiste Platz reserviert. Das ist kein Vollbild. Dort legen Programme ihren Rahmen ab.
        if (Native.IsZoomed(hwnd) && (r.Left < monitor.Left && r.Top < monitor.Top || (Native.GetWindowLongPtr(hwnd, Native.GWL_STYLE).ToInt64() & 0x40000 /* WS_THICKFRAME */) != 0)) return false;
        return r.Left <= monitor.Left && r.Top <= monitor.Top && r.Right >= monitor.Right && r.Bottom >= monitor.Bottom;
    }
}

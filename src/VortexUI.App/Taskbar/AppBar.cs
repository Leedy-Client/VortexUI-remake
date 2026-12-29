using System.Runtime.InteropServices;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace VortexUI.App;

/// <summary>Was Taskleiste, obere Leiste und Dock gemeinsam haben.</summary>
public interface IBar
{
    void Present();
    void CloseForGood();
    void Rebuild();
    void UpdateItems();
    void UpdateStates();
    WindowMotionService.BarMap? CreateMap();
    void UpdateTray() { }
    void RefreshMotion() { }
    void Pulse(string key, bool opening) { }
    /// <summary>Ein Programm wird über die Leiste gestartet.</summary>
    void Launching(string key) { }
}

/// <summary>Meldet eine Leiste bei Windows an. Dadurch lassen maximierte Fenster den Platz frei, genau wie bei der originalen Leiste.</summary>
public sealed class AppBar(IntPtr handle, MonitorDevice monitor, Action moved, Action<bool> fullscreen)
{
    private const int Message = 0x400 + 211;
    private static readonly (DockEdge, double, double) Nowhere = (DockEdge.Free, -1, 0);

    private (DockEdge Edge, double Thickness, double Top) _place = Nowhere;
    private bool _registered;
    private long _moved;

    /// <param name="area">Bildschirmfläche unter der oberen Leiste.</param>
    public void Reserve(DockEdge edge, double thickness, Box area)
    {
        if (!_registered)
        {
            var add = Data();
            add.uCallbackMessage = Message;
            _registered = Native.SHAppBarMessage(Native.ABM_NEW, ref add) != 0;
            if (!_registered) { Log.Warn("AppBar-Anmeldung wurde abgelehnt."); return; }
        }
        if (Math.Abs(thickness - _place.Thickness) < 0.1 && edge == _place.Edge && area.Y == _place.Top) return;
        if (_place.Thickness > 0 && thickness <= 0)
        {
            Remove(); // Reservierung aufheben und nur für Vollbild-Meldungen neu anmelden.
            Reserve(edge, thickness, area);
            return;
        }
        _place = (edge, thickness, area.Y);
        if (thickness <= 0) return;
        var m = monitor.Bounds;
        int px = (int)Math.Round(thickness * monitor.Scale), top = m.Top + (int)Math.Round(area.Y * monitor.Scale);
        var data = Data();
        data.uEdge = edge switch { DockEdge.Left => 0u, DockEdge.Top => 1u, DockEdge.Right => 2u, _ => 3u };
        data.rc = edge switch
        {
            DockEdge.Left => new RECT(m.Left, top, m.Left + px, m.Bottom),
            DockEdge.Top => new RECT(m.Left, top, m.Right, top + px),
            DockEdge.Right => new RECT(m.Right - px, top, m.Right, m.Bottom),
            _ => new RECT(m.Left, m.Bottom - px, m.Right, m.Bottom),
        };
        Native.SHAppBarMessage(Native.ABM_SETPOS, ref data);
    }

    private APPBARDATA Data() => new() { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = handle };

    public void Remove()
    {
        if (!_registered) return;
        var data = Data();
        Native.SHAppBarMessage(Native.ABM_REMOVE, ref data);
        (_registered, _place) = (false, Nowhere);
    }

    /// <summary>Nachricht an das Fenster der Leiste.</summary>
    public void Receive(int message, IntPtr wParam, IntPtr lParam)
    {
        if (message != Message || !_registered) return;
        // ABN_POSCHANGED. Gedrosselt, damit sich mehrere Leisten nicht gegenseitig endlos anstoßen.
        if (wParam == 1 && _place.Thickness > 0 && Environment.TickCount64 - _moved > 2000)
        {
            (_moved, _place) = (Environment.TickCount64, Nowhere);
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, moved);
        }
        if (wParam == 2) fullscreen(lParam != 0); // ABN_FULLSCREENAPP
    }

    /// <summary>Läuft jede Sekunde: Bedeckt vorn ein fremdes Fenster den ganzen Bildschirm, und hält Windows den Platz der Leiste noch frei?</summary>
    public void Check()
    {
        var hwnd = Native.GetForegroundWindow();
        Native.GetWindowThreadProcessId(hwnd, out var pid);
        fullscreen(pid != Environment.ProcessId && Native.MonitorFromWindow(hwnd, 2) == monitor.Handle && WindowActions.IsFullscreen(hwnd, monitor.Bounds));
        // Nach dem Umschalten der Leisten verliert Windows die Reservierung manchmal wieder. Noch einmal angemeldet, hält sie.
        if (_place.Thickness <= 0 || Environment.TickCount64 - _moved < 2000 || IsFree()) return;
        (_moved, _place) = (Environment.TickCount64, Nowhere);
        moved();
    }

    private bool IsFree()
    {
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        if (!Native.GetMonitorInfo(monitor.Handle, ref info)) return true;
        var (m, work, px) = (monitor.Bounds, info.rcWork, (int)Math.Round(_place.Thickness * monitor.Scale));
        return _place.Edge switch
        {
            DockEdge.Left => work.Left >= m.Left + px, DockEdge.Top => work.Top >= m.Top + px,
            DockEdge.Right => work.Right <= m.Right - px, _ => work.Bottom <= m.Bottom - px,
        };
    }

    /// <summary>Liegt ein Programmfenster dort, wo die Leiste steht?</summary>
    public static bool IsCovered(IEnumerable<AppWindow> windows, RECT bar) => windows.Any(w => !w.IsMinimized && WindowStyler.VisibleBounds(w.Handle) is var seen
        && seen.Left < bar.Right && seen.Right > bar.Left && seen.Top < bar.Bottom && seen.Bottom > bar.Top);

    public void OpenMenu(ContextMenu menu, FrameworkElement owner, PlacementMode mode = PlacementMode.MousePoint)
    {
        // Für die Dauer des Menüs aktivierbar machen, sonst schließt es bei Klicks in andere Fenster nicht.
        Native.AddExStyle(handle, 0, Native.WS_EX_NOACTIVATE);
        menu.Closed += (_, _) => Native.AddExStyle(handle, Native.WS_EX_NOACTIVATE);
        Ui.OpenMenu(menu, owner, mode);
    }
}

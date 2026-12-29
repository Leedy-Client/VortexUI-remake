using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace VortexUI.App;

public static class WindowPlacer
{
    /// <summary>Setzt ein Fenster in physischen Pixeln. Zweimal, weil der erste Schritt auf einen Monitor mit anderer Skalierung wechseln kann.</summary>
    public static void Place(IntPtr hwnd, RECT r, IntPtr? after = null)
    {
        var flags = Native.SWP_NOACTIVATE | (after is null ? Native.SWP_NOZORDER : 0);
        for (var i = 0; i < 2; i++) Native.SetWindowPos(hwnd, after ?? 0, r.Left, r.Top, r.Width, r.Height, flags);
    }

    public static RECT ToPixels(MonitorDevice m, Box dip) => new(
        m.Bounds.Left + (int)Math.Round(dip.X * m.Scale), m.Bounds.Top + (int)Math.Round(dip.Y * m.Scale),
        m.Bounds.Left + (int)Math.Round(dip.Right * m.Scale), m.Bounds.Top + (int)Math.Round(dip.Bottom * m.Scale));
}

/// <summary>Einordnung unter alle Fenster. Gegenstück für den Mac: VortexUI.Mac/App/DesktopLayer.cs.</summary>
public sealed partial class DesktopWindow
{
    private bool _raising;

    private void Attach()
    {
        HwndSource.FromHwnd(Handle)!.AddHook(Hook);
        Native.AddExStyle(Handle, Native.WS_EX_TOOLWINDOW, Native.WS_EX_APPWINDOW);
        // Sonst hielte Windows den Desktop für eine Vollbild-App und schaltete Benachrichtigungen stumm.
        Native.SetProp(Handle, "NonRudeHWND", 1);
        var on = 1;
        Native.DwmSetWindowAttribute(Handle, 3 /* TRANSITIONS_FORCEDISABLED */, ref on, 4);
        Native.DwmSetWindowAttribute(Handle, 12 /* EXCLUDED_FROM_PEEK */, ref on, 4);
        Settle();
    }

    private void Settle() => WindowPlacer.Place(Handle, Monitor.Bounds, Native.HWND_BOTTOM);

    private void Lift(bool on) => Native.SetWindowPos(Handle, on ? Native.HWND_TOP : Native.HWND_BOTTOM, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);

    private void Detach() => Native.RemoveProp(Handle, "NonRudeHWND");

    /// <summary>Gehört das Fenster zur Desktop-Ebene von Windows?</summary>
    public static bool IsShell(IntPtr hwnd) => Native.ClassName(hwnd) is "Progman" or "WorkerW";

    public static bool CoveredBy(IReadOnlyList<AppWindow> windows, MonitorDevice monitor) => windows.Any(w => !w.IsMinimized && Native.MonitorFromWindow(w.Handle, 2) == monitor.Handle
        && (Native.IsZoomed(w.Handle) || WindowActions.IsFullscreen(w.Handle, monitor.Bounds)));

    /// <summary>Füllt das vorderste fremde Fenster einen ganzen Monitor?</summary>
    public static bool FullscreenInFront()
    {
        var front = Native.GetForegroundWindow();
        Native.GetWindowThreadProcessId(front, out var pid);
        return pid != Environment.ProcessId && Monitors.GetAll().Any(m => WindowActions.IsFullscreen(front, m.Bounds));
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch ((uint)msg)
        {
            case Native.WM_WINDOWPOSCHANGING when !_raising && !_editing:
                var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
                if ((pos.flags & Native.SWP_NOZORDER) == 0)
                {
                    pos.hwndInsertAfter = Native.HWND_BOTTOM; // Auch beim Aktivieren nie über andere Fenster steigen.
                    Marshal.StructureToPtr(pos, lParam, false);
                }
                break;
            case Native.WM_DISPLAYCHANGE:
                _host.ScheduleDisplayRefresh();
                break;
            case Native.WM_SYSCOMMAND when ((long)wParam & 0xFFF0) is 0xF020 or 0xF060: // Minimieren, Alt+F4
                handled = true;
                break;
        }
        if (msg == TaskbarCreated && Monitor.IsPrimary && DateTime.UtcNow - TrayHost.LastSelfBroadcastUtc > TimeSpan.FromSeconds(3)) _host.OnExplorerRestarted();
        return 0;
    }

    private static readonly int TaskbarCreated = (int)Native.RegisterWindowMessage("TaskbarCreated");

    private bool ShellIsAbove()
    {
        for (var h = Native.GetWindow(Handle, 3 /* HWNDPREV */); h != 0; h = Native.GetWindow(h, 3))
            if (Native.IsWindowVisible(h) && Native.ClassName(h) is "Progman" or "WorkerW") return true;
        return false;
    }

    /// <summary>Greift nur ein, wenn Windows seine eigene Desktop-Ebene wirklich über VortexUI gehoben hat.</summary>
    public void RaiseAboveShell()
    {
        if (!ShellIsAbove()) return;
        _raising = true;
        Native.SetWindowPos(Handle, Native.HWND_TOP, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        _raising = false;
        // Offene Fenster müssen darüber bleiben: vom untersten zum obersten neu einreihen.
        foreach (var w in Enumerable.Reverse(ZOrder()))
            Native.SetWindowPos(w, Native.HWND_TOP, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_ASYNCWINDOWPOS);
    }

    private static List<IntPtr> ZOrder()
    {
        var list = new List<IntPtr>();
        Native.EnumWindows((h, _) => { if (WindowTracker.Describe(h) is { IsMinimized: false }) list.Add(h); return true; }, 0);
        return list;
    }
}

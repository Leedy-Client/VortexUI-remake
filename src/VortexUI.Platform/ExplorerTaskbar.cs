using System.Diagnostics;
using System.Runtime.InteropServices;
using VortexUI.Core;

namespace VortexUI.Platform;

/// <summary>
/// Blendet die originale Taskleiste aus und wieder ein. Explorer selbst wird nie beendet oder verändert.
/// Wird von der App und vom Wächterprozess gemeinsam benutzt, damit beide exakt gleich wiederherstellen.
/// </summary>
public static class ExplorerTaskbar
{
    private static readonly string[] Classes = ["Shell_TrayWnd", "Shell_SecondaryTrayWnd"];

    /// <summary>Alle echten Taskleistenfenster. VortexUI besitzt selbst ein verstecktes Shell_TrayWnd, daher der Prozessfilter.</summary>
    public static List<IntPtr> FindAll()
    {
        var result = new List<IntPtr>();
        foreach (var cls in Classes)
        {
            var hwnd = IntPtr.Zero;
            while ((hwnd = Native.FindWindowEx(0, hwnd, cls, null)) != 0)
                if (IsExplorer(hwnd)) result.Add(hwnd);
        }
        return result;
    }

    public static IntPtr FindPrimary()
    {
        var hwnd = IntPtr.Zero;
        while ((hwnd = Native.FindWindowEx(0, hwnd, Classes[0], null)) != 0)
            if (IsExplorer(hwnd)) return hwnd;
        return 0;
    }

    private static bool IsExplorer(IntPtr hwnd)
    {
        Native.GetWindowThreadProcessId(hwnd, out var pid);
        return Path.GetFileName(Native.ProcessPath(pid) ?? "").Equals("explorer.exe", StringComparison.OrdinalIgnoreCase);
    }

    public static bool AnyVisible() => FindAll().Any(Native.IsWindowVisible);

    public static uint GetState()
    {
        var data = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>() };
        return (uint)Native.SHAppBarMessage(Native.ABM_GETSTATE, ref data).ToInt64();
    }

    private static void SetState(uint state)
    {
        var data = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = FindPrimary(), lParam = (IntPtr)state };
        if (data.hWnd != 0) Native.SHAppBarMessage(Native.ABM_SETSTATE, ref data);
    }

    /// <summary>
    /// "Automatisch ausblenden" gibt den reservierten Bildschirmrand frei, erst danach wird das Fenster versteckt.
    /// Der vorherige Zustand muss vorher über <see cref="SessionState.Begin"/> gesichert worden sein.
    /// </summary>
    public static void Hide()
    {
        if ((GetState() & Native.ABS_AUTOHIDE) == 0) SetState(GetState() | Native.ABS_AUTOHIDE);
        HideWindowsOnly();
    }

    public static void HideWindowsOnly()
    {
        foreach (var hwnd in FindAll())
            if (Native.IsWindowVisible(hwnd)) Native.ShowWindowAsync(hwnd, Native.SW_HIDE);
    }

    /// <summary>Kommt ohne Antwort eines anderen Prozesses aus und wirkt deshalb auch, wenn VortexUI eingefroren ist.</summary>
    public static void ShowWindowsOnly()
    {
        foreach (var hwnd in FindAll()) Native.ShowWindowAsync(hwnd, Native.SW_SHOWNA);
    }

    public static void Show(uint originalState)
    {
        ShowWindowsOnly();
        if (GetState() != originalState) SetState(originalState);
    }

    /// <summary>
    /// Vollständige Wiederherstellung anhand der gespeicherten Sitzung. Mehrfacher Aufruf ist unschädlich.
    /// </summary>
    public static bool Restore()
    {
        var session = SessionState.Load();
        var wasActive = session.Active;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (FindPrimary() == 0) { Thread.Sleep(300); continue; } // Explorer startet gerade neu.
            if (wasActive) Show(session.OriginalTaskbarState);
            else ShowWindowsOnly();
            Thread.Sleep(80);
            if (FindAll().All(Native.IsWindowVisible)) break;
        }
        RefreshWorkArea();
        // Explorer ordnet sich danach neu und kann die Leiste kurz selbst verstecken.
        var ok = false;
        for (var attempt = 0; attempt < 12 && !ok; attempt++)
        {
            Thread.Sleep(100);
            ok = FindPrimary() != 0 && FindAll().All(Native.IsWindowVisible);
            if (!ok) ShowWindowsOnly();
        }
        if (ok)
        {
            try { SessionState.End(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Sitzungsdatei", ex); }
        }
        Log.Info(ok ? "Windows-Taskleiste wiederhergestellt." : "Windows-Taskleiste noch nicht sichtbar (Explorer nicht bereit).");
        return ok;
    }

    /// <summary>
    /// Nach einem Absturz kann der von VortexUI reservierte Rand übrig bleiben. Eine kurz an- und abgemeldete
    /// Leiste bringt Explorer dazu, verwaiste Einträge zu verwerfen und den Arbeitsbereich neu zu berechnen.
    /// </summary>
    public static void RefreshWorkArea()
    {
        var hwnd = Native.CreateWindowEx(0x80, "Static", null, 0x80000000, 0, 0, 1, 1, 0, 0, Native.GetModuleHandle(null), 0);
        if (hwnd == 0) return;
        try
        {
            var data = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = hwnd, uCallbackMessage = Native.WM_USER + 1, uEdge = 3, rc = new RECT(0, 0, 1, 1) };
            Native.SHAppBarMessage(Native.ABM_NEW, ref data);
            Native.SHAppBarMessage(Native.ABM_SETPOS, ref data);
            Native.SHAppBarMessage(Native.ABM_REMOVE, ref data);
        }
        finally { Native.DestroyWindow(hwnd); }
    }

    /// <summary>
    /// Direkt nach dem Anmelden baut der Explorer Desktop und Taskleiste erst auf. Vorher ließe sich weder ihr Zustand sichern noch etwas ersetzen.
    /// Zeigt der Explorer seine Leiste nicht, genügt nach zehn Sekunden die Shell allein.
    /// </summary>
    public static bool WaitForShell(int timeoutMs = 90_000)
    {
        var clock = Stopwatch.StartNew();
        long since = -1;
        while (clock.ElapsedMilliseconds < timeoutMs)
        {
            if (!ExplorerIsShell()) since = -1;
            else
            {
                if (since < 0) since = clock.ElapsedMilliseconds;
                if (FindPrimary() is not 0 and var bar && Native.IsWindowVisible(bar) || clock.ElapsedMilliseconds - since > 10_000)
                {
                    Log.Info($"Explorer bereit nach {clock.ElapsedMilliseconds} ms.");
                    return true;
                }
            }
            Thread.Sleep(50);
        }
        return false;
    }

    public static bool ExplorerIsShell()
    {
        var shell = Native.GetShellWindow();
        if (shell == 0) return false;
        Native.GetWindowThreadProcessId(shell, out var pid);
        try { return Process.GetProcessById((int)pid).ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase); }
        catch (ArgumentException) { return false; }
    }
}

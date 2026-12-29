using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace VortexUI.App;

/// <summary>Aktive Ecken: Bleibt die Maus kurz in einer Bildschirmecke stehen, läuft die dort hinterlegte Aktion einmal.</summary>
public sealed class HotCorners
{
    private const int Hold = 220;
    private readonly VortexHost _host;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(60) };
    private CornerAction _corner;
    private long _since;
    private bool _done;

    public HotCorners(VortexHost host)
    {
        _host = host;
        _timer.Tick += (_, _) => Look();
    }

    public void Refresh() => _timer.IsEnabled = _host.IsActive && _host.Settings.Current.Corners.Any;

    private void Look()
    {
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        if (!Native.GetCursorPos(out var p) || !Native.GetMonitorInfo(Native.MonitorFromPoint(p, 2), ref info)) return;
        var area = info.rcMonitor;
        var corner = _host.Settings.Current.Corners.At(p.X, p.Y, area.Left, area.Top, area.Right, area.Bottom);
        if (corner != _corner) (_corner, _since, _done) = (corner, Environment.TickCount64, false);
        if (_corner == CornerAction.None || _done || Environment.TickCount64 - _since < Hold) return;
        _done = true;
        // Beim Ziehen und in Spielen landet die Maus aus anderen Gründen in der Ecke.
        if ((Native.GetAsyncKeyState(1) & 0x8000) != 0 || (Native.GetAsyncKeyState(2) & 0x8000) != 0 || WindowActions.IsFullscreen(Native.GetForegroundWindow(), area)) return;
        Run(_corner);
    }

    private void Run(CornerAction action)
    {
        switch (action)
        {
            case CornerAction.StartMenu: _host.ToggleMenu(); break;
            case CornerAction.TaskView: KeyboardHook.SendWinCombo((char)0x09); break;
            case CornerAction.ShowDesktop: _host.ToggleShowDesktop(); break;
            case CornerAction.Lock: Power.Lock(); break;
            case CornerAction.Settings: _host.ShowSettings(); break;
            case CornerAction.EditMode: _host.Desktop.SetEditMode(!_host.Desktop.EditMode); break;
            case CornerAction.NextWallpaper: _host.Wallpaper.Next(); break;
        }
    }
}

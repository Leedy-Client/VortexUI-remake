using System.Windows.Interop;

namespace VortexUI.App;

/// <summary>Einbindung des Docks in Windows. Klicks auf durchsichtige Stellen des Fensters reicht Windows von selbst weiter.</summary>
public sealed partial class DockWindow : IBar
{
    private AppBar _appBar = null!;

    private void Attach()
    {
        _appBar = new AppBar(Handle, Monitor, ApplyPosition, SetFullscreen);
        HwndSource.FromHwnd(Handle)!.AddHook(Hook);
        Native.AddExStyle(Handle, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE, Native.WS_EX_APPWINDOW);
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == (int)Native.WM_MOUSEACTIVATE) { handled = true; return 3; } // MA_NOACTIVATE: das aktive Fenster behält den Fokus.
        if (!_closing) _appBar.Receive(msg, wParam, lParam);
        return 0;
    }

    private void Detach() => _appBar.Remove();
    private void Reserve() => _appBar.Reserve(Config.Edge, Placement.ReservedThickness(Config), _host.AreaOf(Monitor));
    private void CheckFullscreen() => _appBar.CheckFullscreen();
    private bool WantsAttention(BarItem item) => !IsFront(item) && item.Windows.Any(w => _host.Windows.IsFlashing(w.Handle));

    private void OpenMenu(ContextMenu menu, FrameworkElement owner)
    {
        _menuOpen = true;
        menu.Closed += (_, _) => _menuOpen = false;
        _appBar.OpenMenu(menu, owner);
    }

    public void Launching(string key) => Bounce(key);

    partial void OnMoved() => _host.Motion.PublishSoon();

    /// <summary>Lage aller Symbole in Bildschirmpunkten. Dorthin fliegen verkleinerte Fenster. Null, solange das Dock im Vollbild verborgen ist.</summary>
    public WindowMotionService.BarMap? CreateMap()
    {
        if (_closing || !IsVisible || _outer.Width <= 0) return null;
        RECT Pixels(Rect r)
        {
            double x = Monitor.Bounds.Left + (_outer.X + r.X) * Monitor.Scale, y = Monitor.Bounds.Top + (_outer.Y + r.Y) * Monitor.Scale;
            return new RECT((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(x + r.Width * Monitor.Scale), (int)Math.Round(y + r.Height * Monitor.Scale));
        }
        Rect At(double centre, double size)
        {
            double half = size / 2, foot = Config.Margin - _away * (Config.Margin + Config.Size + 6) + Pad;
            return Config.Edge switch
            {
                DockEdge.Top => new(centre - half, foot, size, size), DockEdge.Left => new(foot, centre - half, size, size),
                DockEdge.Right => new(_outer.Width - foot - size, centre - half, size, size), _ => new(centre - half, _outer.Height - foot - size, size, size),
            };
        }
        var room = _glass.Room;
        var spots = _tiles.Where(t => t.Item is not null).Select(t => new WindowMotionService.Spot(t.Key, t.Item!.Pin?.Id, [.. t.Item.Windows.Select(w => w.Handle)], Pixels(At(t.Centre, _icon * t.Scale)))).ToList();
        // Ein noch unbekanntes Programm erscheint hinter dem letzten.
        var end = _tiles.LastOrDefault(t => t.Part is Part.App or Part.Start);
        var side = Config.Edge switch { DockEdge.Top => MotionSide.Top, DockEdge.Left => MotionSide.Left, DockEdge.Right => MotionSide.Right, _ => MotionSide.Bottom };
        return new(Monitor.Handle, Monitor.IsPrimary, Topmost ? Handle : 0, Pixels(new Rect(room.Left, room.Top, Math.Max(0, _outer.Width - room.Left - room.Right), Math.Max(0, _outer.Height - room.Top - room.Bottom))),
            side, spots, Pixels(At((end?.Centre ?? _outer.Width / 2) + _icon * 0.58, _icon)));
    }
}

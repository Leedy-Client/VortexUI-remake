using System.Runtime.InteropServices;
using VortexUI.Core;

namespace VortexUI.Platform;

/// <summary>
/// Letztes Bild eines Fensters, das gleich geschlossen wird. Liegt nur im Arbeitsspeicher, in einem unsichtbaren eigenen Fenster,
/// und verschwindet mit dem Ende der Bewegung. So nutzt das Schließen denselben Weg über die Grafikkarte wie alles andere.
/// </summary>
internal sealed class WindowPicture : IDisposable
{
    private const string Class = "VortexUI.Fensterbild";
    private const uint Copy = 0x00CC0020, WithLayers = 0x40000000;

    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr to, int x, int y, int w, int h, IntPtr from, int fx, int fy, uint mode);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr item);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr dc, int x, int y);

    private static readonly Native.WndProc Proc = (hwnd, msg, wParam, lParam) => msg switch { 0x14 /* ERASEBKGND */ => 1, 0x84 => -1, _ => Native.DefWindowProc(hwnd, msg, wParam, lParam) };
    private static bool _registered;

    public IntPtr Hwnd { get; private set; }
    public RECT Rect { get; }

    private WindowPicture(RECT rect)
    {
        Rect = rect;
        if (!_registered)
        {
            _registered = true;
            var cls = new WNDCLASSEX { cbSize = Marshal.SizeOf<WNDCLASSEX>(), lpszClassName = Class, hInstance = Native.GetModuleHandle(null), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(Proc) };
            Native.RegisterClassEx(ref cls);
        }
        const uint ex = 0x20 /* TRANSPARENT */ | 0x80 /* TOOLWINDOW */ | 0x80000 /* LAYERED */ | 0x08000000 /* NOACTIVATE */;
        Hwnd = Native.CreateWindowEx(ex, Class, "VortexUI Fensterbild", 0x80000000, rect.Left, rect.Top, rect.Width, rect.Height, 0, 0, Native.GetModuleHandle(null), 0);
        // Selbst unsichtbar. Das Bild für die Bewegung liefert der Fenstermanager trotzdem voll deckend.
        SetLayeredWindowAttributes(Hwnd, 0, 0, 2);
        int on = 1, round = 2;
        Native.DwmSetWindowAttribute(Hwnd, 3, ref on, 4);
        Native.DwmSetWindowAttribute(Hwnd, 12, ref on, 4);
        Native.DwmSetWindowAttribute(Hwnd, 33 /* CORNER_PREFERENCE */, ref round, 4);
        Native.SetWindowPos(Hwnd, Native.HWND_BOTTOM, 0, 0, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_SHOWWINDOW | Native.SWP_NOOWNERZORDER);
    }

    /// <summary>Solange das Fenster noch steht: vom Bildschirm, wenn es ganz zu sehen ist, sonst direkt vom Fenster.</summary>
    public static WindowPicture? Take(IntPtr hwnd, RECT visible, bool covered) => covered ? FromWindow(hwnd, visible) : FromScreen(visible);

    private static WindowPicture? FromScreen(RECT visible)
    {
        // Teile außerhalb aller Monitore gibt es auf dem Bildschirm nicht.
        int x = GetSystemMetrics(76), y = GetSystemMetrics(77), w = GetSystemMetrics(78), h = GetSystemMetrics(79);
        var rect = new RECT(Math.Max(visible.Left, x), Math.Max(visible.Top, y), Math.Min(visible.Right, x + w), Math.Min(visible.Bottom, y + h));
        if (rect.Width < 80 || rect.Height < 60) return null;
        var screen = Native.GetDC(0);
        try { return Paint(rect, screen, rect.Left, rect.Top, Copy | WithLayers); }
        finally { ReleaseDC(0, screen); }
    }

    /// <summary>Verdeckte Fenster zeichnet Windows auf Wunsch in ein Bild, ohne dass fremde Fenster davor mit hineingeraten.</summary>
    private static WindowPicture? FromWindow(IntPtr hwnd, RECT visible)
    {
        if (!Native.GetWindowRect(hwnd, out var full) || full.Width < 80 || full.Height < 60 || !WindowVeil.Responds(hwnd, 30)) return null;
        var screen = Native.GetDC(0);
        var memory = CreateCompatibleDC(screen);
        var bitmap = CreateCompatibleBitmap(screen, full.Width, full.Height);
        var old = SelectObject(memory, bitmap);
        try { return PrintWindow(hwnd, memory, 2 /* RENDERFULLCONTENT */) ? Paint(visible, memory, visible.Left - full.Left, visible.Top - full.Top, Copy) : null; }
        finally
        {
            SelectObject(memory, old);
            DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(0, screen);
        }
    }

    private static WindowPicture? Paint(RECT rect, IntPtr from, int x, int y, uint mode)
    {
        var picture = new WindowPicture(rect);
        var dc = Native.GetDC(picture.Hwnd);
        try
        {
            if (BitBlt(dc, 0, 0, rect.Width, rect.Height, from, x, y, mode) && !IsBlack(dc, rect)) return picture;
        }
        finally { ReleaseDC(picture.Hwnd, dc); }
        picture.Dispose();
        return null;
    }

    /// <summary>Geschützte Inhalte liefert Windows schwarz. Dann lieber kein Bild.</summary>
    private static bool IsBlack(IntPtr dc, RECT rect)
    {
        for (var i = 1; i < 6; i++)
            for (var j = 1; j < 6; j++)
                if (GetPixel(dc, rect.Width * i / 6, rect.Height * j / 6) != 0) return false;
        return true;
    }

    /// <summary>Liegt ein fremdes Fenster davor? Geprüft an einem Raster von Punkten.</summary>
    public static bool IsCovered(IntPtr hwnd, RECT r)
    {
        for (var i = 0; i < 9; i++)
            for (var j = 0; j < 7; j++)
            {
                var top = WindowFromPoint(new POINT { X = r.Left + 10 + (r.Width - 20) * i / 8, Y = r.Top + 10 + (r.Height - 20) * j / 6 });
                if (top != 0 && GetAncestor(top, 2 /* ROOT */) != hwnd && GetAncestor(top, 3 /* ROOTOWNER */) != hwnd) return true;
            }
        return false;
    }

    public void Dispose()
    {
        if (Hwnd != 0) Native.DestroyWindow(Hwnd);
        Hwnd = 0;
    }
}

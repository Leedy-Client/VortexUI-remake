using System.Runtime.InteropServices;

namespace VortexUI.Platform;

public sealed record MonitorDevice(IntPtr Handle, string DeviceName, string Key, string FriendlyName, RECT Bounds, RECT WorkArea, bool IsPrimary, double Scale)
{
    public double WidthDip => Bounds.Width / Scale;
    public double HeightDip => Bounds.Height / Scale;
    /// <summary>Mausposition in denselben Einheiten, gemessen von der linken oberen Ecke dieses Monitors. Null, wenn das System sie nicht nennt.</summary>
    public (double X, double Y)? Cursor() => Native.GetCursorPos(out var p) ? ((p.X - Bounds.Left) / Scale, (p.Y - Bounds.Top) / Scale) : null;
}

public static class Monitors
{
    public static List<MonitorDevice> GetAll()
    {
        var list = new List<MonitorDevice>();
        Native.EnumDisplayMonitors(0, 0, (IntPtr handle, IntPtr _, ref RECT _, IntPtr _) =>
        {
            var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (!Native.GetMonitorInfo(handle, ref info)) return true;
            var scale = Native.GetDpiForMonitor(handle, 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1;
            var device = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
            // Flag 1 liefert die Geräteschnittstelle: bleibt gleich, auch wenn Windows \\.\DISPLAYn neu nummeriert.
            var hasDevice = Native.EnumDisplayDevices(info.szDevice, 0, ref device, 1);
            var key = hasDevice && !string.IsNullOrEmpty(device.DeviceID) ? device.DeviceID : info.szDevice;
            list.Add(new MonitorDevice(handle, info.szDevice, key, hasDevice ? device.DeviceString : info.szDevice,
                info.rcMonitor, info.rcWork, (info.dwFlags & 1) != 0, scale));
            return true;
        }, 0);
        return [.. list.OrderByDescending(m => m.IsPrimary).ThenBy(m => m.Bounds.Left).ThenBy(m => m.Bounds.Top)];
    }

    /// <summary>Bildwiederholrate des Monitors, auf dem ein Fenster liegt. 60, wenn Windows keine nennt.</summary>
    public static int RefreshRate(IntPtr window)
    {
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        if (!Native.GetMonitorInfo(Native.MonitorFromWindow(window, 2), ref info)) return 60;
        var mode = new byte[220]; // DEVMODEW: dmSize bei 68, dmDisplayFrequency bei 184
        BitConverter.TryWriteBytes(mode.AsSpan(68), (ushort)mode.Length);
        var rate = Native.EnumDisplaySettings(info.szDevice, -1, mode) ? BitConverter.ToInt32(mode, 184) : 0;
        return rate > 1 ? rate : 60;
    }

    public static IntPtr UnderCursor() => Native.GetCursorPos(out var p) ? Native.MonitorFromPoint(p, 1) : 0;
}

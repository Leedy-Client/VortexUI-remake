using System.Runtime.InteropServices;
using System.Text;
using VortexUI.Core;

namespace VortexUI.Platform;

public sealed class TrayIcon
{
    public required IntPtr Hwnd { get; init; }
    public required uint Id { get; init; }
    public Guid Guid { get; set; }
    public uint CallbackMessage { get; set; }
    public uint Version { get; set; }
    public string Tip { get; set; } = "";
    public bool Hidden { get; set; }
    /// <summary>Eigene Kopie des Symbols; wird mit <see cref="IconSerial"/> neu gelesen.</summary>
    public IntPtr Icon { get; set; }
    public int IconSerial { get; set; }
    /// <summary>Position in der VortexUI-Leiste (physische Pixel), damit Programme ihre Menüs richtig platzieren.</summary>
    public RECT ScreenRect { get; set; }
}

/// <summary>
/// Zeigt die Infobereich-Symbole anderer Programme. Programme melden Symbole an das erste Fenster der Klasse
/// "Shell_TrayWnd". VortexUI stellt ein unsichtbares Fenster dieser Klasse davor, liest mit und reicht jede
/// Nachricht an Explorer weiter. Endet VortexUI, ist Explorer dadurch weiterhin auf dem aktuellen Stand.
/// </summary>
public sealed class TrayHost : IDisposable
{
    private const string TrayClass = "Shell_TrayWnd";
    private readonly MessageThread _thread = new("VortexUI Infobereich");
    private readonly Native.WndProc _wndProc;
    private readonly List<TrayIcon> _icons = [];
    private readonly Lock _gate = new();
    private IntPtr _hwnd;

    public event Action? Changed;
    public static DateTime LastSelfBroadcastUtc { get; private set; }

    public TrayHost() => _wndProc = WndProc;

    public void Start() => _thread.Invoke(() =>
    {
        var cls = new WNDCLASSEX
        {
            cbSize = Marshal.SizeOf<WNDCLASSEX>(), lpszClassName = TrayClass,
            hInstance = Native.GetModuleHandle(null), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
        };
        if (Native.RegisterClassEx(ref cls) == 0) { Log.Warn("Infobereich: Fensterklasse nicht verfügbar."); return; }
        _hwnd = Native.CreateWindowEx((uint)(Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST), TrayClass, null, 0x80000000, 0, 0, 0, 0, 0, 0, cls.hInstance, 0);
        if (_hwnd == 0) { Log.Warn("Infobereich: Fenster konnte nicht erstellt werden."); return; }
        StayInFront();
        Native.SetTimer(_hwnd, 1, 500, 0);
        // Fordert laufende Programme auf, ihre Symbole erneut anzumelden.
        LastSelfBroadcastUtc = DateTime.UtcNow;
        Native.SendNotifyMessage(Native.HWND_BROADCAST, Native.RegisterWindowMessage("TaskbarCreated"), 0, 0);
    });

    private void StayInFront()
    {
        if (Native.FindWindow(TrayClass, null) != _hwnd)
            Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    public List<TrayIcon> Snapshot()
    {
        lock (_gate) return [.. _icons.Where(i => !i.Hidden && i.Icon != 0)];
    }

    private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            switch (msg)
            {
                case Native.WM_TIMER:
                    StayInFront();
                    RemoveDead();
                    return 0;
                case Native.WM_COPYDATA:
                    return OnCopyData(wParam, lParam);
            }
            if (msg == Native.WM_COMMAND || msg >= Native.WM_USER)
            {
                var real = ExplorerTaskbar.FindPrimary();
                if (real != 0 && msg < 0xC000) Native.PostMessage(real, msg, wParam, lParam);
            }
        }
        catch (Exception ex) { Log.Error("Infobereich", ex); }
        return Native.DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private IntPtr OnCopyData(IntPtr sender, IntPtr lParam)
    {
        var copy = Marshal.PtrToStructure<COPYDATASTRUCT>(lParam);
        var handled = false;
        if (copy.dwData == 1 && copy.lpData != 0) handled = OnNotifyIcon(copy);
        else if (copy.dwData == 3 && copy.lpData != 0 && TryGetIconRect(copy, out var packed)) return packed;

        var real = ExplorerTaskbar.FindPrimary();
        IntPtr result = 0;
        if (real != 0) Native.SendMessageTimeout(real, Native.WM_COPYDATA, sender, lParam, 2 /* ABORTIFHUNG */, 3000, out result);
        return handled ? 1 : result;
    }

    /// <summary>SHELLTRAYDATA: Magie, Befehl, danach NOTIFYICONDATA im 32-Bit-Layout (auch unter 64-Bit-Windows).</summary>
    private bool OnNotifyIcon(COPYDATASTRUCT copy)
    {
        const int nid = 8;
        if (copy.cbData < nid + 24) return false;
        var p = copy.lpData;
        int I32(int offset) => nid + offset + 4 <= copy.cbData ? Marshal.ReadInt32(p, nid + offset) : 0;
        string Str(int offset, int chars)
        {
            if (nid + offset + chars * 2 > copy.cbData) return "";
            var bytes = new byte[chars * 2];
            Marshal.Copy(p + nid + offset, bytes, 0, bytes.Length);
            var text = Encoding.Unicode.GetString(bytes);
            var end = text.IndexOf('\0');
            return end >= 0 ? text[..end] : text;
        }

        var command = Marshal.ReadInt32(p, 4);
        var hwnd = (IntPtr)(long)(uint)I32(4);
        var id = (uint)I32(8);
        var flags = (uint)I32(12);
        var guid = Guid.Empty;
        if ((flags & 0x20) != 0 && nid + 936 + 16 <= copy.cbData)
        {
            var bytes = new byte[16];
            Marshal.Copy(p + nid + 936, bytes, 0, 16);
            guid = new Guid(bytes);
        }
        // Lautstärke, Netzwerk, Akku usw. von Explorer: dafür hat VortexUI eigene Anzeigen.
        if (guid.ToString().StartsWith("7820ae7", StringComparison.OrdinalIgnoreCase)) return false;

        lock (_gate)
        {
            var icon = _icons.Find(i => guid != Guid.Empty ? i.Guid == guid : i.Hwnd == hwnd && i.Id == id);
            switch (command)
            {
                case 0 or 1: // NIM_ADD / NIM_MODIFY
                    if (icon is null)
                    {
                        if (!Native.IsWindow(hwnd)) return false;
                        // MODIFY für ein nie gesehenes Symbol: das Programm hat "TaskbarCreated" ignoriert, trotzdem anzeigen.
                        icon = new TrayIcon { Hwnd = hwnd, Id = id, Guid = guid };
                        _icons.Add(icon);
                    }
                    if ((flags & 1) != 0) icon.CallbackMessage = (uint)I32(16);
                    if ((flags & 2) != 0)
                    {
                        var copyOf = Native.CopyIcon((IntPtr)(long)(uint)I32(20));
                        if (copyOf != 0)
                        {
                            var old = icon.Icon;
                            icon.Icon = copyOf;
                            icon.IconSerial++;
                            if (old != 0) RetireIcon(old);
                        }
                    }
                    if ((flags & 4) != 0) icon.Tip = Str(24, 128);
                    if ((flags & 8) != 0 && (I32(284) & 1) != 0) icon.Hidden = (I32(280) & 1) != 0;
                    break;
                case 2: // NIM_DELETE
                    if (icon is null) return false;
                    _icons.Remove(icon);
                    if (icon.Icon != 0) RetireIcon(icon.Icon);
                    break;
                case 4: // NIM_SETVERSION
                    if (icon is null) return false;
                    icon.Version = (uint)I32(800);
                    break;
                default:
                    return false;
            }
        }
        Changed?.Invoke();
        return true;
    }

    private readonly Queue<IntPtr> _retired = new();

    /// <summary>Die Oberfläche könnte das alte Symbol gerade noch lesen, deshalb verzögert freigeben.</summary>
    private void RetireIcon(IntPtr icon)
    {
        _retired.Enqueue(icon);
        while (_retired.Count > 64) Native.DestroyIcon(_retired.Dequeue());
    }

    /// <summary>Beantwortet Shell_NotifyIconGetRect mit der Position in der VortexUI-Leiste.</summary>
    private bool TryGetIconRect(COPYDATASTRUCT copy, out IntPtr packed)
    {
        packed = 0;
        // WINNOTIFYICONIDENTIFIER: Magie, Befehl (1 = links/oben, 2 = rechts/unten), Größe, Hwnd, Id, Guid
        if (copy.cbData < 24) return false;
        var command = Marshal.ReadInt32(copy.lpData, 4);
        var hwnd = (IntPtr)(long)(uint)Marshal.ReadInt32(copy.lpData, 16);
        var id = (uint)Marshal.ReadInt32(copy.lpData, 20);
        lock (_gate)
        {
            var icon = _icons.Find(i => i.Hwnd == hwnd && i.Id == id);
            if (icon is null || icon.ScreenRect.Width <= 0) return false;
            var r = icon.ScreenRect;
            packed = command == 1 ? Pack(r.Left, r.Top) : Pack(r.Right, r.Bottom);
            return true;
        }
    }

    private void RemoveDead()
    {
        int removed;
        lock (_gate) removed = _icons.RemoveAll(i => !Native.IsWindow(i.Hwnd));
        if (removed > 0) Changed?.Invoke();
    }

    private static IntPtr Pack(int low, int high) => (IntPtr)(int)((uint)(ushort)(short)low | (uint)(ushort)(short)high << 16);

    /// <summary>Übergibt Mausaktionen genau so, wie Explorer es je nach Protokollversion des Symbols tut.</summary>
    public static void SendMouse(TrayIcon icon, uint message, int x, int y)
    {
        if (icon.CallbackMessage == 0) return;
        Native.GetWindowThreadProcessId(icon.Hwnd, out var pid);
        Native.AllowSetForegroundWindow(pid);

        void Post(uint m)
        {
            if (icon.Version >= 4) Native.PostMessage(icon.Hwnd, icon.CallbackMessage, Pack(x, y), Pack((int)m, (int)icon.Id));
            else Native.PostMessage(icon.Hwnd, icon.CallbackMessage, (IntPtr)(long)icon.Id, (IntPtr)(long)m);
        }

        Post(message);
        if (icon.Version < 3) return;
        if (message == Native.WM_LBUTTONUP) Post(Native.WM_USER); // NIN_SELECT
        if (message == Native.WM_RBUTTONUP) Post(Native.WM_CONTEXTMENU);
    }

    public void Dispose()
    {
        _thread.Invoke(() =>
        {
            if (_hwnd != 0) Native.DestroyWindow(_hwnd);
            _hwnd = 0;
            Native.UnregisterClass(TrayClass, Native.GetModuleHandle(null));
        });
        _thread.Dispose();
        lock (_gate)
        {
            foreach (var icon in _icons.Where(i => i.Icon != 0)) Native.DestroyIcon(icon.Icon);
            while (_retired.Count > 0) Native.DestroyIcon(_retired.Dequeue());
            _icons.Clear();
        }
    }
}

using System.ComponentModel;
using System.Runtime.InteropServices;
using VortexUI.Core;

namespace VortexUI.Platform;

/// <summary>
/// Globaler Tastatur-Hook (WH_KEYBOARD_LL). Fängt nur die einzeln gedrückte Windows-Taste und die konfigurierten
/// Kombinationen ab. Win+E, Win+L, Win+V, Win+Tab usw. laufen unverändert an Windows weiter.
/// </summary>
public sealed class KeyboardHook : IDisposable
{
    private const int VkLWin = 0x5B, VkRWin = 0x5C, VkEscape = 0x1B;
    private const ushort VkMask = 0xE8; // Von Windows nicht belegt, daher ohne Nebenwirkung.
    private static readonly UIntPtr Tag = 0x56585549; // "VXUI": eigene, eingespeiste Tasten.

    private readonly MessageThread _thread = new("VortexUI Tastatur", ThreadPriority.Highest);
    private readonly Native.HookProc _proc;
    private volatile Binding[] _bindings = [];
    private readonly HashSet<uint> _swallowed = [];
    private IntPtr _hook;
    private bool _winDown, _winUsed, _winSwallowedCombo;

    private readonly record struct Binding(Hotkey Hotkey, Action Action);

    /// <summary>Alle Ereignisse kommen im Hook-Thread an und müssen sofort zurückkehren.</summary>
    public Action? WinTapped { get; set; }
    public Func<int, bool>? WinDigit { get; set; }
    public Action? ShowDesktop { get; set; }
    public bool InterceptWin { get; set; }
    /// <summary>Alt+F4 wurde gedrückt. Die Taste geht unverändert an das Programm weiter.</summary>
    public Action? AltF4 { get; set; }

    public KeyboardHook()
    {
        _proc = Callback;
        _thread.Invoke(() =>
        {
            _hook = Native.SetWindowsHookEx(13, _proc, Native.GetModuleHandle(null), 0);
            if (_hook == 0) throw new Win32Exception(Marshal.GetLastWin32Error(), "Tastatur-Hook konnte nicht installiert werden.");
        });
    }

    public void SetBindings(IEnumerable<(Hotkey Hotkey, Action Action)> bindings) =>
        _bindings = bindings.Select(b => new Binding(b.Hotkey, b.Action)).ToArray();

    private static bool IsDown(int vk) => (Native.GetAsyncKeyState(vk) & 0x8000) != 0;

    private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code == 0)
        {
            var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            if (info.dwExtraInfo != Tag)
            {
                try
                {
                    var down = (uint)wParam is Native.WM_KEYDOWN or Native.WM_SYSKEYDOWN;
                    if (Handle((int)info.vkCode, down)) return 1;
                }
                catch (Exception ex) { Log.Error("Tastatur-Hook", ex); }
            }
        }
        return Native.CallNextHookEx(_hook, code, wParam, lParam);
    }

    private bool Handle(int vk, bool down)
    {
        if (vk is VkLWin or VkRWin) return HandleWin(vk, down);

        // Nach Win+L oder einem UAC-Dialog kommt das Loslassen der Windows-Taste nie an.
        if (_winDown && !IsDown(VkLWin) && !IsDown(VkRWin)) _winDown = false;

        if (!down) return _swallowed.Remove((uint)vk);

        if (_winDown) _winUsed = true;
        bool ctrl = IsDown(0x11), alt = IsDown(0x12), shift = IsDown(0x10);

        foreach (var b in _bindings)
        {
            var h = b.Hotkey;
            if (h.VirtualKey != vk || h.Ctrl != ctrl || h.Alt != alt || h.Shift != shift || h.Win != _winDown) continue;
            return Swallow(vk, b.Action);
        }

        if (vk == 0x73 /* F4 */ && alt && !ctrl && !_winDown) AltF4?.Invoke();

        if (!InterceptWin) return false;
        if (vk == VkEscape && ctrl && !shift && !alt && !_winDown && WinTapped is { } open) return Swallow(vk, open); // Strg+Esc
        if (_winDown && !ctrl && !alt && !shift)
        {
            if (vk == 'D' && ShowDesktop is { } show) return Swallow(vk, show);
            if (vk is >= '1' and <= '9' && WinDigit is { } digit)
            {
                if (_swallowed.Contains((uint)vk)) return true;
                if (digit(vk - '0')) return Swallow(vk, null);
            }
        }
        return false;
    }

    private bool Swallow(int vk, Action? action)
    {
        if (_winDown) _winSwallowedCombo = true;
        if (_swallowed.Add((uint)vk)) action?.Invoke(); // Nur beim ersten Anschlag, nicht bei Tastenwiederholung.
        return true;
    }

    private bool HandleWin(int vk, bool down)
    {
        if (down)
        {
            if (!_winDown) { _winDown = true; _winUsed = false; _winSwallowedCombo = false; }
            return false;
        }
        var tapped = _winDown && !_winUsed;
        var needsMask = InterceptWin && (tapped && WinTapped is not null || _winSwallowedCombo);
        _winDown = false;
        if (!needsMask) return false;

        // Windows öffnet das Startmenü, wenn zwischen Win-gedrückt und Win-losgelassen nichts passiert.
        // Deshalb: Loslassen zurückhalten, unbelegte Taste einschieben, Loslassen selbst nachreichen.
        Send((VkMask, false), (VkMask, true), ((ushort)vk, true));
        if (tapped) WinTapped?.Invoke();
        return true;
    }

    private static void Send(params (ushort Vk, bool Up)[] keys)
    {
        var inputs = keys.Select(k => new INPUT
        {
            type = 1,
            u = { ki = new KEYBDINPUT { wVk = k.Vk, dwFlags = (k.Up ? 2u : 0u) | (k.Vk is VkLWin or VkRWin ? 1u : 0u), dwExtraInfo = Tag } },
        }).ToArray();
        Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    /// <summary>Drückt eine Windows-Kombination am eigenen Hook vorbei, z. B. für das originale Startmenü oder Win+N.</summary>
    public static void SendWinCombo(char? key = null)
    {
        if (key is { } k) Send((VkLWin, false), (k, false), (k, true), (VkLWin, true));
        else Send((VkLWin, false), (VkLWin, true));
    }

    public void Dispose()
    {
        InterceptWin = false;
        _thread.Invoke(() => { if (_hook != 0) Native.UnhookWindowsHookEx(_hook); _hook = 0; });
        _thread.Dispose();
    }
}

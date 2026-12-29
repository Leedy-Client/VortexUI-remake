using System.Runtime.InteropServices;
using VortexUI.Core;

namespace VortexUI.Platform;

/// <summary>Tastenkürzel, die überall gelten. Der Weg über Carbon braucht als einziger keine Freigabe für die Bedienungshilfen.</summary>
public sealed class Hotkeys : IDisposable
{
    private const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";
    private const uint Signature = 0x56585549 /* VXUI */, KeyboardClass = 0x6B657962 /* keyb */, DirectObject = 0x2D2D2D2D /* ---- */, HotKeyType = 0x686B6964 /* hkid */;

    [StructLayout(LayoutKind.Sequential)] private struct EventType { public uint Class, Kind; }
    [StructLayout(LayoutKind.Sequential)] private struct HotKeyId { public uint Signature, Id; }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Handler(IntPtr call, IntPtr e, IntPtr data);
    [DllImport(Carbon)] private static extern IntPtr GetApplicationEventTarget();
    [DllImport(Carbon)] private static extern int InstallEventHandler(IntPtr target, Handler handler, nint count, in EventType types, IntPtr data, out IntPtr reference);
    [DllImport(Carbon)] private static extern int RemoveEventHandler(IntPtr reference);
    [DllImport(Carbon)] private static extern int RegisterEventHotKey(uint key, uint modifiers, HotKeyId id, IntPtr target, uint options, out IntPtr reference);
    [DllImport(Carbon)] private static extern int UnregisterEventHotKey(IntPtr reference);
    [DllImport(Carbon)] private static extern int GetEventParameter(IntPtr e, uint name, uint type, IntPtr actualType, nint size, IntPtr actualSize, out HotKeyId id);

    private readonly Handler _handler; // Als Feld, damit die Speicherbereinigung ihn nicht abräumt.
    private readonly List<(IntPtr Reference, Action Action)> _keys = [];
    private readonly IntPtr _installed;

    public Hotkeys()
    {
        _handler = OnKey;
        if (ObjC.Available) InstallEventHandler(GetApplicationEventTarget(), _handler, 1, new EventType { Class = KeyboardClass, Kind = 5 /* gedrückt */ }, 0, out _installed);
    }

    private int OnKey(IntPtr call, IntPtr e, IntPtr data)
    {
        if (GetEventParameter(e, DirectObject, HotKeyType, 0, 8, 0, out var id) != 0 || id.Signature != Signature || id.Id >= _keys.Count) return -9874; // nicht zuständig
        try { _keys[(int)id.Id].Action(); } catch (Exception ex) { Log.Error("Tastenkürzel", ex); }
        return 0;
    }

    /// <returns>Kombinationen, die schon ein anderes Programm belegt.</returns>
    public List<Hotkey> SetBindings(IEnumerable<(Hotkey Hotkey, Action Action)> bindings)
    {
        Clear();
        var taken = new List<Hotkey>();
        if (!ObjC.Available) return taken;
        foreach (var (key, action) in bindings)
        {
            if (!Codes.TryGetValue(key.VirtualKey, out var code)) continue;
            var modifiers = (key.Win ? 0x100u : 0) | (key.Shift ? 0x200u : 0) | (key.Alt ? 0x800u : 0) | (key.Ctrl ? 0x1000u : 0);
            if (RegisterEventHotKey(code, modifiers, new HotKeyId { Signature = Signature, Id = (uint)_keys.Count }, GetApplicationEventTarget(), 0, out var reference) == 0) _keys.Add((reference, action));
            else taken.Add(key);
        }
        return taken;
    }

    private void Clear() { foreach (var (reference, _) in _keys) UnregisterEventHotKey(reference); _keys.Clear(); }

    /// <summary>Tastennummern: gespeichert wird die von Windows, macOS zählt nach der Lage auf der Tastatur.</summary>
    private static readonly Dictionary<int, uint> Codes = Build();

    private static Dictionary<int, uint> Build()
    {
        var codes = new Dictionary<int, uint>
        {
            [0x20] = 49, [0x09] = 48, [0x0D] = 36, [0x1B] = 53, [0x08] = 51, [0x2E] = 117, [0x24] = 115, [0x23] = 119, [0x21] = 116, [0x22] = 121,
            [0x25] = 123, [0x27] = 124, [0x28] = 125, [0x26] = 126,
        };
        void Row(string letters, params uint[] numbers) { for (var i = 0; i < letters.Length; i++) codes[letters[i]] = numbers[i]; }
        // shortcut: Lage wie auf der deutschen Tastatur (Y und Z getauscht), für andere Belegungen über UCKeyTranslate auflösen.
        Row("ASDFHGYXCVBQWERZT", 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 11, 12, 13, 14, 15, 16, 17);
        Row("1234657908OUIPLJKNM", 18, 19, 20, 21, 22, 23, 26, 25, 29, 28, 31, 32, 34, 35, 37, 38, 40, 45, 46);
        uint[] functions = [122, 120, 99, 118, 96, 97, 98, 100, 101, 109, 103, 111, 105, 107, 113, 106, 64, 79, 80, 90];
        for (var i = 0; i < functions.Length; i++) codes[0x70 + i] = functions[i];
        return codes;
    }

    public void Dispose() { if (!ObjC.Available) return; Clear(); if (_installed != 0) RemoveEventHandler(_installed); }
}

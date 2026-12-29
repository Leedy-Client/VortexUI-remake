namespace VortexUI.Core;

/// <summary>Tastenkombination, gespeichert als "Ctrl+Alt+Shift+F12", angezeigt als "Strg+Alt+Umschalt+F12".</summary>
public readonly record struct Hotkey(bool Ctrl, bool Alt, bool Shift, bool Win, int VirtualKey)
{
    private static readonly Dictionary<string, int> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Space"] = 0x20, ["Tab"] = 0x09, ["Enter"] = 0x0D, ["Escape"] = 0x1B, ["Backspace"] = 0x08,
        ["Insert"] = 0x2D, ["Delete"] = 0x2E, ["Home"] = 0x24, ["End"] = 0x23, ["PageUp"] = 0x21, ["PageDown"] = 0x22,
        ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28, ["Pause"] = 0x13,
    };

    private static readonly Dictionary<string, string> German = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Space"] = "Leertaste", ["Enter"] = "Eingabe", ["Escape"] = "Esc", ["Backspace"] = "Rücktaste", ["Insert"] = "Einfg",
        ["Delete"] = "Entf", ["Home"] = "Pos1", ["End"] = "Ende", ["PageUp"] = "Bild auf", ["PageDown"] = "Bild ab",
        ["Left"] = "Links", ["Up"] = "Hoch", ["Right"] = "Rechts", ["Down"] = "Runter",
    };

    public int ModifierCount => (Ctrl ? 1 : 0) + (Alt ? 1 : 0) + (Shift ? 1 : 0) + (Win ? 1 : 0);

    /// <summary>Global nur zulassen, was beim normalen Tippen nicht versehentlich ausgelöst wird.</summary>
    public bool IsSafeGlobal
    {
        get
        {
            var isFunctionKey = VirtualKey is >= 0x70 and <= 0x87;
            if (ModifierCount == 0 || VirtualKey == 0) return false;
            if (this is { Ctrl: true, Alt: true, VirtualKey: 0x2E }) return false; // Strg+Alt+Entf gehört Windows.
            if (this is { Ctrl: true, Shift: true, Alt: false, VirtualKey: 0x1B }) return false; // Strg+Umschalt+Esc bleibt der Task-Manager.
            if (ModifierCount == 1 && Shift) return false;
            if (ModifierCount == 1) return isFunctionKey && !(Alt && VirtualKey == 0x73); // Alt+F4 frei lassen.
            // Strg+Alt ohne Umschalt entspricht AltGr und würde Sonderzeichen blockieren.
            return !(Ctrl && Alt && ModifierCount == 2) || isFunctionKey;
        }
    }

    public static bool TryParse(string? text, out Hotkey hotkey)
    {
        hotkey = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        bool ctrl = false, alt = false, shift = false, win = false;
        var key = 0;
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl" or "strg": ctrl = true; continue;
                case "alt": alt = true; continue;
                case "shift" or "umschalt": shift = true; continue;
                case "win": win = true; continue;
            }
            if (key != 0) return false;
            key = ParseKey(part);
            if (key == 0) return false;
        }
        if (key == 0) return false;
        hotkey = new Hotkey(ctrl, alt, shift, win, key);
        return true;
    }

    private static int ParseKey(string part)
    {
        if (part.Length == 1 && char.ToUpperInvariant(part[0]) is >= 'A' and <= 'Z' or >= '0' and <= '9' && part.Length == 1)
            return char.ToUpperInvariant(part[0]);
        if (part[0] is 'F' or 'f' && int.TryParse(part.AsSpan(1), out var n) && n is >= 1 and <= 24) return 0x6F + n;
        return Named.GetValueOrDefault(part);
    }

    public static string? KeyName(int vk) => vk switch
    {
        >= 'A' and <= 'Z' or >= '0' and <= '9' => ((char)vk).ToString(),
        >= 0x70 and <= 0x87 => $"F{vk - 0x6F}",
        _ => Named.FirstOrDefault(p => p.Value == vk).Key,
    };

    public override string ToString() => Join("Ctrl", "Alt", "Shift", "Win", KeyName(VirtualKey) ?? "?");

    public string ToDisplayString()
    {
        var name = KeyName(VirtualKey) ?? "?";
        name = German.GetValueOrDefault(name, name);
        return OperatingSystem.IsMacOS() ? Join("Ctrl", "Option", "Umschalt", "Cmd", name) : Join("Strg", "Alt", "Umschalt", "Win", name);
    }

    private string Join(string ctrl, string alt, string shift, string win, string key)
    {
        var parts = new List<string>(5);
        if (Ctrl) parts.Add(ctrl);
        if (Alt) parts.Add(alt);
        if (Shift) parts.Add(shift);
        if (Win) parts.Add(win);
        parts.Add(key);
        return string.Join("+", parts);
    }
}

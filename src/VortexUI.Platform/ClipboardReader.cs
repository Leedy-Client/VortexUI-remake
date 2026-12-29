using System.Runtime.InteropServices;

namespace VortexUI.Platform;

/// <summary>Liest Text aus der Zwischenablage und achtet auf die Kennzeichen, mit denen Passwortverwaltungen sich das verbitten.</summary>
public static class ClipboardReader
{
    private const uint UnicodeText = 13;
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormatW(string name);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr memory);

    private static readonly uint Excluded = RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing"), Ignored = RegisterClipboardFormatW("Clipboard Viewer Ignore"), History = RegisterClipboardFormatW("CanIncludeInClipboardHistory");

    /// <summary>Zählt bei jeder Änderung weiter.</summary>
    public static long Version => GetClipboardSequenceNumber();

    /// <summary>Text, oder null bei anderem oder geschütztem Inhalt und solange ein anderes Programm die Zwischenablage offen hält.</summary>
    public static string? Text()
    {
        if (!IsClipboardFormatAvailable(UnicodeText) || IsClipboardFormatAvailable(Excluded) || IsClipboardFormatAvailable(Ignored) || !OpenClipboard(0)) return null;
        try
        {
            if (IsClipboardFormatAvailable(History) && Read(History, Marshal.ReadInt32) == 0) return null;
            return Read(UnicodeText, Marshal.PtrToStringUni);
        }
        finally { CloseClipboard(); }
    }

    private static T? Read<T>(uint format, Func<IntPtr, T> read)
    {
        var memory = GetClipboardData(format);
        var data = memory == 0 ? 0 : GlobalLock(memory);
        if (data == 0) return default;
        try { return read(data); } finally { GlobalUnlock(memory); }
    }
}

using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace VortexUI.Platform;

/// <summary>Meldet geänderte Werte eines Schlüssels unter HKEY_CURRENT_USER, ohne ihn abzufragen.</summary>
public sealed partial class RegistryWatch : IDisposable
{
    [LibraryImport("advapi32.dll")]
    private static partial int RegNotifyChangeKeyValue(SafeRegistryHandle key, [MarshalAs(UnmanagedType.Bool)] bool subtree, int filter, SafeWaitHandle handle, [MarshalAs(UnmanagedType.Bool)] bool asynchronous);

    private readonly RegistryKey _key;
    private readonly AutoResetEvent _event = new(false);
    private readonly RegisteredWaitHandle _wait;

    private RegistryWatch(RegistryKey key, Action changed)
    {
        _key = key;
        // Erst neu anmelden, dann lesen lassen: So geht keine Änderung dazwischen verloren.
        _wait = ThreadPool.RegisterWaitForSingleObject(_event, (_, _) => { Arm(); changed(); }, null, -1, false);
        Arm();
    }

    // 4 = Werte, 0x10000000 = unabhängig vom aufrufenden Thread.
    private void Arm()
    {
        try { _ = RegNotifyChangeKeyValue(_key.Handle, false, 4 | 0x10000000, _event.SafeWaitHandle, true); }
        catch (ObjectDisposedException) { }
    }

    /// <summary><paramref name="changed"/> kommt aus einem Hintergrundthread.</summary>
    public static RegistryWatch? TryCreate(string path, Action changed) => Registry.CurrentUser.OpenSubKey(path) is { } key ? new(key, changed) : null;

    public void Dispose() { _wait.Unregister(null); _key.Dispose(); _event.Dispose(); }
}

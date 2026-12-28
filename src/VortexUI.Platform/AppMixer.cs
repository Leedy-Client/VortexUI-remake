using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using VortexUI.Core;

namespace VortexUI.Platform;

[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceCollection
{
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int Item(uint index, out IMMDevice device);
}

[ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionManager2
{
    [PreserveSig] int GetAudioSessionControl(IntPtr session, uint flags, out IntPtr control);
    [PreserveSig] int GetSimpleAudioVolume(IntPtr session, uint flags, out IntPtr volume);
    [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
}

[ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionEnumerator
{
    [PreserveSig] int GetCount(out int count);
    [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
}

[ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionControl2
{
    [PreserveSig] int GetState(out int state);
    [PreserveSig] int GetDisplayName(out IntPtr name);
    [PreserveSig] int SetDisplayName(IntPtr name, IntPtr context);
    [PreserveSig] int GetIconPath(out IntPtr path);
    [PreserveSig] int SetIconPath(IntPtr path, IntPtr context);
    [PreserveSig] int GetGroupingParam(out Guid group);
    [PreserveSig] int SetGroupingParam(ref Guid group, IntPtr context);
    [PreserveSig] int RegisterAudioSessionNotification(IntPtr client);
    [PreserveSig] int UnregisterAudioSessionNotification(IntPtr client);
    [PreserveSig] int GetSessionIdentifier(out IntPtr id);
    [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
    [PreserveSig] int GetProcessId(out uint pid);
    [PreserveSig] int IsSystemSoundsSession();
}

[ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISimpleAudioVolume
{
    [PreserveSig] int SetMasterVolume(float level, ref Guid context);
    [PreserveSig] int GetMasterVolume(out float level);
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
    [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
}

[ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioMeterInformation
{
    [PreserveSig] int GetPeakValue(out float peak);
}

/// <summary>Eine App mit Ton. Mehrere Tonspuren desselben Programms (zum Beispiel Browser-Tabs) sind zusammengefasst.</summary>
public sealed record AppVolume(string Key, string Name, string? ExePath, string? AppId, bool SystemSounds, double Level, bool Muted, bool Playing);

/// <summary>
/// Lautstärke je App, wie im Windows-Lautstärkemixer, über alle Ausgabegeräte hinweg.
/// Arbeitet nur zwischen <see cref="Start"/> und <see cref="Dispose"/> und nur in Hintergrundthreads: Die Tonschnittstellen dürfen nicht zwischen Oberfläche und Hintergrund wandern.
/// </summary>
public sealed class AppMixer : IDisposable
{
    private sealed class Entry(AppVolume info)
    {
        public AppVolume Info = info;
        public readonly List<object> Sessions = [];
        public double Peak;
    }

    private const int Active = 1, Expired = 2;
    private static readonly ConcurrentDictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);

    private readonly bool _capture;
    private readonly Func<string, bool>? _only;
    private readonly int _meterTicks;
    private readonly Lock _gate = new();
    private readonly Timer _timer;
    private Dictionary<string, Entry> _entries = [];
    private readonly ConcurrentDictionary<string, double> _levels = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, bool> _mutes = new(StringComparer.OrdinalIgnoreCase);
    private IMMDeviceEnumerator? _enumerator;
    private Guid _context = Guid.NewGuid();
    private IReadOnlyList<AppVolume> _apps = [];
    private int _tick, _busy;
    private bool _disposed, _known;

    /// <param name="capture">Mikrofonseite statt Wiedergabe.</param>
    /// <param name="only">Beschränkt die Liste auf Programme mit passendem Dateinamen.</param>
    /// <param name="meters">Liefert laufend Pegel für die Anzeige.</param>
    public AppMixer(bool capture = false, Func<string, bool>? only = null, bool meters = true)
    {
        (_capture, _only) = (capture, only);
        _meterTicks = meters ? 10 : 1;
        _timer = new Timer(_ => Tick());
    }

    /// <summary>Beide Ereignisse kommen aus einem Hintergrundthread.</summary>
    public event Action? Changed, PeaksChanged;

    public IReadOnlyList<AppVolume> Apps { get { lock (_gate) return _apps; } }

    public double Peak(string key) { lock (_gate) return _entries.TryGetValue(key, out var e) ? e.Peak : 0; }

    /// <summary>Liest sofort einmal und verfolgt danach Änderungen. Die erste Meldung kommt auch, wenn keine App Ton hat.</summary>
    /// <param name="wait">Kurz auf das erste Ergebnis warten, damit die Liste beim Öffnen schon vollständig ist.</param>
    public void Start(bool wait = true)
    {
        var first = Task.Run(Refresh);
        if (wait) first.Wait(700);
        var period = _meterTicks > 1 ? 55 : 1000;
        _timer.Change(period, period);
    }

    private void Tick()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            if (++_tick % _meterTicks == 0) Refresh();
            if (_meterTicks > 1) ReadPeaks();
        }
        finally { Volatile.Write(ref _busy, 0); }
    }

    private void ReadPeaks()
    {
        lock (_gate)
        {
            if (_disposed) return;
            foreach (var entry in _entries.Values)
            {
                var peak = 0f;
                if (!entry.Info.Muted)
                    foreach (var session in entry.Sessions)
                        if (session is IAudioMeterInformation meter && meter.GetPeakValue(out var value) == 0) peak = Math.Max(peak, value);
                entry.Peak = peak;
            }
        }
        PeaksChanged?.Invoke();
    }

    private void Refresh()
    {
        try
        {
            var found = Read();
            bool changed;
            lock (_gate)
            {
                if (_disposed) { Release(found); return; }
                foreach (var (key, entry) in found) if (_entries.TryGetValue(key, out var old)) entry.Peak = old.Peak;
                Release(_entries);
                _entries = found;
                // Bekannte Apps behalten ihren Platz, neue kommen dahinter, Systemsounds stehen immer am Ende.
                var order = _apps.Select((a, i) => (a.Key, i)).ToDictionary(p => p.Key, p => p.i);
                var apps = found.Values.Select(e => e.Info).OrderBy(a => a.SystemSounds).ThenBy(a => order.GetValueOrDefault(a.Key, int.MaxValue)).ThenByDescending(a => a.Playing).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                changed = !_known || !apps.SequenceEqual(_apps);
                _known = true;
                _apps = apps;
            }
            if (changed) Changed?.Invoke();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException) { Log.Warn("Lautstärke je App: " + ex.Message); }
    }

    private Dictionary<string, Entry> Read()
    {
        var result = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        var enumerator = _enumerator ??= (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"))!)!;
        object? devices = null;
        try
        {
            if (enumerator.EnumAudioEndpoints(_capture ? 1 : 0, 1 /* nur aktive */, out var raw) != 0 || raw == 0) return result;
            try { devices = Marshal.GetObjectForIUnknown(raw); } finally { Marshal.Release(raw); }
            var list = (IMMDeviceCollection)devices;
            if (list.GetCount(out var count) != 0) return result;
            for (uint i = 0; i < count; i++)
            {
                if (list.Item(i, out var device) != 0) continue;
                try { ReadDevice(device, result); } finally { Marshal.ReleaseComObject(device); }
            }
        }
        finally
        {
            if (devices is not null) Marshal.ReleaseComObject(devices);
        }
        return result;
    }

    private void ReadDevice(IMMDevice device, Dictionary<string, Entry> result)
    {
        var iid = typeof(IAudioSessionManager2).GUID;
        if (device.Activate(ref iid, 23, 0, out var raw) != 0) return;
        IAudioSessionEnumerator? sessions = null;
        try
        {
            if (((IAudioSessionManager2)raw).GetSessionEnumerator(out sessions) != 0 || sessions.GetCount(out var count) != 0) return;
            for (var i = 0; i < count; i++)
            {
                if (sessions.GetSession(i, out var session) != 0) continue;
                if (!Add(session, result)) Marshal.ReleaseComObject(session);
            }
        }
        finally
        {
            if (sessions is not null) Marshal.ReleaseComObject(sessions);
            Marshal.ReleaseComObject(raw);
        }
    }

    private bool Add(object session, Dictionary<string, Entry> result)
    {
        if (session is not IAudioSessionControl2 control || session is not ISimpleAudioVolume volume) return false;
        if (control.GetState(out var state) != 0 || state == Expired) return false;
        if (volume.GetMasterVolume(out var level) != 0 || volume.GetMute(out var muted) != 0) return false;
        var system = control.IsSystemSoundsSession() == 0;
        string? exe = null, app = null, name = null;
        if (!system)
        {
            // Bei Programmen mit mehreren Prozessen meldet Windows S_FALSE oder einen eigenen Code, die Nummer ist trotzdem brauchbar.
            if (control.GetProcessId(out var pid) < 0 || pid == 0) return false;
            pid = Processes.HostOf(pid);
            exe = Native.ProcessPath(pid);
            // Geschützte Programme verraten ihren Pfad nicht, ihren Namen schon.
            if ((name = exe is not null ? Path.GetFileNameWithoutExtension(exe) : NameOf(pid)) is null || _only is not null && !_only(name)) return false;
            app = Native.ProcessAppId(pid);
        }
        else if (_only is not null) return false;

        var key = system ? "system" : app ?? exe ?? name!;
        if (!result.TryGetValue(key, out var entry))
            result[key] = entry = new Entry(new AppVolume(key, system ? "Systemsounds" : exe is null ? name! : NameOf(exe, app), exe, app, system, Math.Round(level, 3), muted, state == Active));
        else
            entry.Info = entry.Info with { Level = Math.Max(entry.Info.Level, Math.Round(level, 3)), Muted = entry.Info.Muted && muted, Playing = entry.Info.Playing || state == Active };
        entry.Sessions.Add(session);
        return true;
    }

    private static string? NameOf(uint pid)
    {
        try { using var process = Process.GetProcessById((int)pid); return process.ProcessName; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return null; } // Inzwischen beendet.
    }

    private static string NameOf(string exe, string? appId)
    {
        if (appId is not null && AppCatalog.FindById(appId) is { Name.Length: > 0 } known) return known.Name;
        return Names.GetOrAdd(exe, static path =>
        {
            var file = Path.GetFileNameWithoutExtension(path);
            try
            {
                var info = FileVersionInfo.GetVersionInfo(path);
                var name = info.FileDescription?.Trim() is { Length: > 0 } d ? d : info.ProductName?.Trim();
                return string.IsNullOrEmpty(name) ? file : name;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return file; }
        });
    }

    // Beim Ziehen kommen viele Werte kurz hintereinander. Gesetzt wird immer der neueste, egal welcher Thread zuerst an der Reihe ist.
    public void SetLevel(string key, double level) { _levels[key] = Math.Clamp(level, 0, 1); Flush(key); }
    public void SetMuted(string key, bool muted) { _mutes[key] = muted; Flush(key); }

    private void Flush(string key) => ThreadPool.QueueUserWorkItem(_ =>
    {
        lock (_gate)
        {
            if (_disposed || !_entries.TryGetValue(key, out var entry)) return;
            double? level = _levels.TryRemove(key, out var l) ? l : null;
            bool? muted = _mutes.TryRemove(key, out var m) ? m : level > 0 && entry.Info.Muted ? false : null;
            if (level is null && muted is null) return;
            try
            {
                foreach (var session in entry.Sessions)
                {
                    var volume = (ISimpleAudioVolume)session;
                    if (level is { } value) volume.SetMasterVolume((float)value, ref _context);
                    if (muted is { } mute) volume.SetMute(mute, ref _context);
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException) { Log.Warn("Lautstärke je App: " + ex.Message); }
            entry.Info = entry.Info with { Level = level ?? entry.Info.Level, Muted = muted ?? entry.Info.Muted };
            _apps = _apps.Select(a => a.Key == key ? entry.Info : a).ToList();
        }
        Changed?.Invoke();
    });

    private static void Release(Dictionary<string, Entry> entries)
    {
        foreach (var session in entries.Values.SelectMany(e => e.Sessions)) Marshal.ReleaseComObject(session);
        entries.Clear();
    }

    public void Dispose()
    {
        _timer.Dispose();
        ThreadPool.QueueUserWorkItem(_ => { lock (_gate) { _disposed = true; Release(_entries); } });
    }
}

public static class Processes
{
    /// <summary>Alle laufenden VortexUI, auch unter dem Dateinamen eines Downloads.</summary>
    public static System.Diagnostics.Process[] VortexUi() => [.. System.Diagnostics.Process.GetProcesses().Where(p => Ipc.IsApp(p.ProcessName))];

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInformation { public IntPtr ExitStatus, Peb, Affinity, Priority, Id, Parent; }

    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(IntPtr process, int kind, out BasicInformation info, int size, out int read);

    public static uint ParentOf(uint pid)
    {
        var handle = Native.OpenProcess(0x1000 /* QUERY_LIMITED_INFORMATION */, false, pid);
        if (handle == 0) return 0;
        try { return NtQueryInformationProcess(handle, 0, out var info, Marshal.SizeOf<BasicInformation>(), out _) == 0 ? (uint)info.Parent : 0; }
        finally { Native.CloseHandle(handle); }
    }

    /// <summary>Viele Programme zeigen ihre Oberfläche in WebView2. Der Ton gehört dann zum Programm, nicht zu dessen Browserteil.</summary>
    public static uint HostOf(uint pid)
    {
        var current = pid;
        for (var i = 0; i < 6; i++)
        {
            if (Native.ProcessPath(current) is not { } path || !Path.GetFileName(path).Equals("msedgewebview2.exe", StringComparison.OrdinalIgnoreCase)) return current;
            var parent = ParentOf(current);
            if (parent == 0 || Native.ProcessPath(parent) is null) return pid;
            current = parent;
        }
        return pid;
    }
}

using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using VortexUI.Core;

namespace VortexUI.Platform;

public sealed record Metrics(double Cpu, double Ram, double? Gpu, ulong RamUsed, ulong RamTotal);

/// <summary>CPU-, RAM- und GPU-Auslastung. Misst nur, solange mindestens ein Widget zuhört und der Schreibtisch sichtbar ist.</summary>
public sealed class MetricsService : IDisposable
{
    private const string Sys = "/usr/lib/libSystem.dylib", IOKit = "/System/Library/Frameworks/IOKit.framework/IOKit";
    [DllImport(Sys)] private static extern uint mach_host_self();
    [DllImport(Sys)] private static extern int host_statistics(uint host, int flavor, uint[] info, ref int count);
    [DllImport(Sys)] private static extern int host_statistics64(uint host, int flavor, uint[] info, ref int count);
    [DllImport(Sys)] private static extern int host_page_size(uint host, out nuint size);
    [DllImport(IOKit)] private static extern IntPtr IOServiceMatching([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(IOKit)] private static extern int IOServiceGetMatchingServices(uint port, IntPtr matching, out uint iterator);
    [DllImport(IOKit)] private static extern uint IOIteratorNext(uint iterator);
    [DllImport(IOKit)] private static extern IntPtr IORegistryEntryCreateCFProperty(uint entry, IntPtr key, IntPtr allocator, uint options);
    [DllImport(IOKit)] private static extern int IOObjectRelease(uint value);

    private readonly Timer _timer;
    private readonly Lock _gate = new();
    private readonly uint _host = ObjC.Available ? mach_host_self() : 0;
    private uint[] _ticks = new uint[4];
    private bool _paused;
    private Action<Metrics>? _updated;

    public Metrics? Last { get; private set; }

    public event Action<Metrics> Updated
    {
        add { lock (_gate) { _updated += value; Schedule(); } }
        remove { lock (_gate) { _updated -= value; Schedule(); } }
    }

    public bool Paused
    {
        get => _paused;
        set { lock (_gate) { if (_paused == value) return; _paused = value; Schedule(); } }
    }

    public MetricsService() => _timer = new Timer(_ => Sample());

    private void Schedule() => _timer.Change(_updated is null || _paused ? Timeout.Infinite : 100, Timeout.Infinite);

    private void Sample()
    {
        Metrics metrics;
        lock (_gate)
        {
            if (_updated is null || _paused) return;
            var total = MachineInfo.TotalMemory;
            var used = UsedMemory();
            metrics = new Metrics(SampleCpu(), total == 0 ? 0 : 100.0 * used / total, SampleGpu(), used, total);
            Last = metrics;
        }
        try { _updated?.Invoke(metrics); } catch (Exception ex) { Log.Error("Messwerte", ex); }
        lock (_gate) if (_updated is not null && !_paused) _timer.Change(2000, Timeout.Infinite);
    }

    private double SampleCpu()
    {
        if (!ObjC.Available) return 24;
        var now = new uint[4]; // Programme, System, Leerlauf, niedrige Priorität
        var count = 4;
        if (host_statistics(_host, 3, now, ref count) != 0) return 0;
        var steps = now.Zip(_ticks, (a, b) => (double)unchecked(a - b)).ToArray();
        var first = _ticks[2] == 0;
        _ticks = now;
        var total = steps.Sum();
        return first || total <= 0 ? 0 : Math.Clamp(100 * (total - steps[2]) / total, 0, 100);
    }

    /// <summary>Rechnet wie die Aktivitätsanzeige: Programme, reservierter und komprimierter Speicher.</summary>
    private ulong UsedMemory()
    {
        if (!ObjC.Available) return 6UL << 30;
        var info = new uint[38];
        var count = info.Length;
        if (host_statistics64(_host, 4, info, ref count) != 0 || host_page_size(_host, out var page) != 0) return 0;
        ulong wired = info[3], purgeable = info[22], compressed = info[32], programs = info[35];
        return (programs - Math.Min(programs, purgeable) + wired + compressed) * page;
    }

    /// <summary>Auslastung der am stärksten beschäftigten Grafikkarte, wie sie der Treiber meldet.</summary>
    private static double? SampleGpu() => !ObjC.Available ? 11 : ObjC.Pool(() =>
    {
        double? result = null;
        if (IOServiceGetMatchingServices(0, IOServiceMatching("IOAccelerator"), out var iterator) != 0) return result;
        for (uint entry; (entry = IOIteratorNext(iterator)) != 0; IOObjectRelease(entry))
        {
            var statistics = IORegistryEntryCreateCFProperty(entry, ObjC.String("PerformanceStatistics"), 0, 0);
            if (statistics == 0) continue;
            var value = ObjC.Value(statistics, "Device Utilization %");
            if (value != 0) result = Math.Max(result ?? 0, Math.Clamp(ObjC.SendDouble(value, "doubleValue"), 0, 100));
            WindowTracker.CFRelease(statistics);
        }
        IOObjectRelease(iterator);
        return result;
    });

    public void Dispose() => _timer.Dispose();
}

public sealed record BatteryState(bool Present, int Percent, bool Charging, bool OnAc, TimeSpan? Remaining)
{
    private const string IOKit = "/System/Library/Frameworks/IOKit.framework/IOKit";
    [DllImport(IOKit)] private static extern IntPtr IOPSCopyPowerSourcesInfo();
    [DllImport(IOKit)] private static extern IntPtr IOPSCopyPowerSourcesList(IntPtr info);
    [DllImport(IOKit)] private static extern IntPtr IOPSGetPowerSourceDescription(IntPtr info, IntPtr source);

    private static readonly BatteryState None = new(false, 100, false, true, null);

    public static BatteryState Read()
    {
        if (!ObjC.Available) return new(true, 72, false, false, TimeSpan.FromMinutes(214));
        return ObjC.Pool(() =>
        {
            var info = IOPSCopyPowerSourcesInfo();
            var list = info == 0 ? 0 : IOPSCopyPowerSourcesList(info);
            var result = None;
            foreach (var source in ObjC.Items(list))
            {
                var d = IOPSGetPowerSourceDescription(info, source);
                if (ObjC.Text(ObjC.Value(d, "Type")) != "InternalBattery") continue;
                int Number(string key) => ObjC.SendInt(ObjC.Value(d, key), "intValue");
                var ac = ObjC.Text(ObjC.Value(d, "Power Source State")) == "AC Power";
                var minutes = Number("Time to Empty");
                result = new(true, Math.Clamp(100 * Number("Current Capacity") / Math.Max(1, Number("Max Capacity")), 0, 100), ObjC.SendBool(ObjC.Value(d, "Is Charging"), "boolValue"), ac, !ac && minutes > 0 ? TimeSpan.FromMinutes(minutes) : null);
            }
            if (list != 0) WindowTracker.CFRelease(list);
            if (info != 0) WindowTracker.CFRelease(info);
            return result;
        });
    }
}

public enum NetworkKind { None, Ethernet, Wifi, Mobile }

public sealed record NetworkState(NetworkKind Kind, string Name, bool Internet, int Bars, string? Address, long BytesReceived, long BytesSent)
{
    private static readonly bool HasWifi = ObjC.Available && NativeLibrary.TryLoad("/System/Library/Frameworks/CoreWLAN.framework/CoreWLAN", out _);

    public static NetworkState Read()
    {
        try
        {
            var adapter = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .Select(n => (Adapter: n, Ip: n.GetIPProperties()))
                .FirstOrDefault(n => n.Ip.GatewayAddresses.Any(g => g.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !g.Address.Equals(System.Net.IPAddress.Any)));
            if (adapter.Adapter is not { } active) return new(NetworkKind.None, "Nicht verbunden", false, 0, null, 0, 0);
            var stats = active.GetIPStatistics();
            var address = adapter.Ip.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)?.Address.ToString();
            var (wifi, name, bars) = Wifi();
            return wifi == active.Name
                ? new(NetworkKind.Wifi, name ?? "WLAN", true, bars, address, stats.BytesReceived, stats.BytesSent)
                : new(NetworkKind.Ethernet, "Ethernet", true, 0, address, stats.BytesReceived, stats.BytesSent);
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException or IOException)
        {
            Log.Warn("Netzwerkstatus: " + ex.Message);
            return new(NetworkKind.None, "Unbekannt", false, 0, null, 0, 0);
        }
    }

    /// <summary>Den Namen des WLANs nennt macOS nur Programmen mit Zugriff auf den Standort. VortexUI fragt danach nicht.</summary>
    private static (string? Adapter, string? Name, int Bars) Wifi() => !HasWifi ? (null, null, 0) : ObjC.Pool(() =>
    {
        var wifi = ObjC.Send(ObjC.Send(ObjC.Class("CWWiFiClient"), "sharedWiFiClient"), "interface");
        var rssi = (int)ObjC.Send(wifi, "rssiValue");
        return (ObjC.Text(ObjC.Send(wifi, "interfaceName")), ObjC.Text(ObjC.Send(wifi, "ssid")), rssi switch { 0 => 0, >= -55 => 5, >= -62 => 4, >= -69 => 3, >= -76 => 2, >= -84 => 1, _ => 0 });
    });
}

public sealed record MachineInfo(string ComputerName, string Windows, string Cpu, string Gpu, string Memory)
{
    [DllImport("/usr/lib/libSystem.dylib")] private static extern int sysctlbyname([MarshalAs(UnmanagedType.LPUTF8Str)] string name, byte[] value, ref nint size, IntPtr next, nint length);
    [DllImport("/System/Library/Frameworks/Metal.framework/Metal")] private static extern IntPtr MTLCreateSystemDefaultDevice();
    [DllImport("/System/Library/Frameworks/SystemConfiguration.framework/SystemConfiguration")] private static extern IntPtr SCDynamicStoreCopyComputerName(IntPtr store, IntPtr encoding);

    private static MachineInfo? _cached;

    private static byte[] Value(string name)
    {
        var buffer = new byte[256];
        nint size = buffer.Length;
        return ObjC.Available && sysctlbyname(name, buffer, ref size, 0, 0) == 0 ? buffer[..(int)size] : [];
    }

    public static ulong TotalMemory { get; } = ObjC.Available ? Value("hw.memsize") is { Length: 8 } b ? BitConverter.ToUInt64(b) : 0 : 16UL << 30;

    public static TimeSpan Uptime => Value("kern.boottime") is { Length: >= 8 } b ? DateTime.UtcNow - DateTime.UnixEpoch.AddSeconds(BitConverter.ToInt64(b)) : TimeSpan.FromMilliseconds(Environment.TickCount64);

    private static string System(Version v) => v.ToString(v.Build > 0 ? 3 : 2);

    public static MachineInfo Read()
    {
        if (_cached is not null) return _cached;
        var memory = $"{TotalMemory / 1073741824.0:0.#} GB";
        if (!ObjC.Available) return _cached = new("MacBook Pro", "macOS 11.7.10", "Intel Core i5", "Intel Iris Plus", memory);
        return _cached = ObjC.Pool(() => new MachineInfo(ObjC.Text(SCDynamicStoreCopyComputerName(0, 0)) ?? Environment.MachineName, "macOS " + System(Environment.OSVersion.Version),
            global::System.Text.Encoding.UTF8.GetString(Value("machdep.cpu.brand_string")).TrimEnd('\0') is { Length: > 0 } cpu ? cpu : "Unbekannt", ObjC.Text(ObjC.Send(MTLCreateSystemDefaultDevice(), "name")) ?? "Unbekannt", memory));
    }
}

public static class UserInfo
{
    public static string DisplayName { get; } = ObjC.Available ? ObjC.Pool(() => ObjC.Text(NSFullUserName())) is { Length: > 0 } name ? name : Environment.UserName : "Test";
    /// <summary>Das Kontobild liegt bei macOS in einer geschützten Datenbank. Gezeigt wird der Anfangsbuchstabe.</summary>
    public static string? PicturePath => null;
    [DllImport("/System/Library/Frameworks/Foundation.framework/Foundation")] private static extern IntPtr NSFullUserName();
}

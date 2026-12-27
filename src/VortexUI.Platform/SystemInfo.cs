using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using VortexUI.Core;

namespace VortexUI.Platform;

public sealed record Metrics(double Cpu, double Ram, double? Gpu, ulong RamUsed, ulong RamTotal);

/// <summary>CPU-, RAM- und GPU-Auslastung. Misst nur, solange mindestens ein Widget zuhört und der Desktop sichtbar ist.</summary>
public sealed class MetricsService : IDisposable
{
    private readonly Timer _timer;
    private readonly Lock _gate = new();
    private long _idle, _kernel, _user;
    private IntPtr _query, _counter;
    private bool _gpuFailed, _paused;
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

    private void Schedule() =>
        _timer.Change(_updated is null || _paused ? Timeout.Infinite : 100, Timeout.Infinite);

    private void Sample()
    {
        Metrics metrics;
        lock (_gate)
        {
            if (_updated is null || _paused) return;
            var memory = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            Native.GlobalMemoryStatusEx(ref memory);
            var used = memory.ullTotalPhys - memory.ullAvailPhys;
            metrics = new Metrics(SampleCpu(), memory.ullTotalPhys == 0 ? 0 : 100.0 * used / memory.ullTotalPhys, SampleGpu(), used, memory.ullTotalPhys);
            Last = metrics;
        }
        try { _updated?.Invoke(metrics); } catch (Exception ex) { Log.Error("Messwerte", ex); }
        lock (_gate) if (_updated is not null && !_paused) _timer.Change(2000, Timeout.Infinite);
    }

    private double SampleCpu()
    {
        if (!Native.GetSystemTimes(out var idle, out var kernel, out var user)) return 0;
        var total = kernel - _kernel + (user - _user); // Die Kernelzeit enthält die Leerlaufzeit bereits.
        var busy = total - (idle - _idle);
        var first = _kernel == 0;
        (_idle, _kernel, _user) = (idle, kernel, user);
        return first || total <= 0 ? 0 : Math.Clamp(100.0 * busy / total, 0, 100);
    }

    /// <summary>Wie im Task-Manager: Summe je GPU-Einheit, angezeigt wird die am stärksten ausgelastete.</summary>
    private double? SampleGpu()
    {
        if (_gpuFailed) return null;
        if (_query == 0)
        {
            if (PdhOpenQuery(null, 0, out _query) != 0 || PdhAddEnglishCounter(_query, @"\GPU Engine(*)\Utilization Percentage", 0, out _counter) != 0)
            {
                _gpuFailed = true;
                Log.Warn("GPU-Leistungsindikator nicht verfügbar.");
                return null;
            }
        }
        if (PdhCollectQueryData(_query) != 0) return null;
        uint size = 0;
        PdhGetFormattedCounterArray(_counter, 0x200, ref size, out _, 0);
        if (size == 0) return Last?.Gpu;
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(_counter, 0x200, ref size, out var count, buffer) != 0) return Last?.Gpu;
            var engines = new Dictionary<string, double>();
            for (var i = 0; i < count; i++)
            {
                var item = buffer + i * 24;
                var name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item)) ?? "";
                var status = Marshal.ReadInt32(item, 8);
                if (status is not (0 or 1)) continue;
                var value = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, 16));
                var luid = name.IndexOf("luid", StringComparison.Ordinal);
                if (luid < 0) continue;
                var engine = name[luid..];
                engines[engine] = engines.GetValueOrDefault(engine) + value;
            }
            return engines.Count == 0 ? 0 : Math.Clamp(engines.Values.Max(), 0, 100);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    [DllImport("pdh.dll", EntryPoint = "PdhOpenQueryW", CharSet = CharSet.Unicode)] private static extern int PdhOpenQuery(string? source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", CharSet = CharSet.Unicode)] private static extern int PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] private static extern int PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")] private static extern int PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint size, out uint count, IntPtr buffer);
    [DllImport("pdh.dll")] private static extern int PdhCloseQuery(IntPtr query);

    public void Dispose()
    {
        _timer.Dispose();
        lock (_gate) { if (_query != 0) PdhCloseQuery(_query); _query = 0; _gpuFailed = true; }
    }
}

public sealed record BatteryState(bool Present, int Percent, bool Charging, bool OnAc, TimeSpan? Remaining)
{
    public static BatteryState Read()
    {
        if (!Native.GetSystemPowerStatus(out var s) || (s.BatteryFlag & 128) != 0 || s.BatteryFlag == 255) return new(false, 100, false, true, null);
        return new(true, s.BatteryLifePercent > 100 ? 0 : s.BatteryLifePercent, (s.BatteryFlag & 8) != 0, s.ACLineStatus == 1,
            s.BatteryLifeTime > 0 ? TimeSpan.FromSeconds(s.BatteryLifeTime) : null);
    }
}

public enum NetworkKind { None, Ethernet, Wifi, Mobile }

public sealed record NetworkState(NetworkKind Kind, string Name, bool Internet, int Bars, string? Address, long BytesReceived, long BytesSent)
{
    public static NetworkState Read()
    {
        try
        {
            var profile = global::Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
            var adapter = ActiveInterface();
            var stats = adapter?.GetIPStatistics();
            var address = adapter?.GetIPProperties().UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)?.Address.ToString();
            if (profile is null) return new(NetworkKind.None, "Nicht verbunden", false, 0, address, stats?.BytesReceived ?? 0, stats?.BytesSent ?? 0);
            var kind = profile.IsWlanConnectionProfile ? NetworkKind.Wifi : profile.IsWwanConnectionProfile ? NetworkKind.Mobile : NetworkKind.Ethernet;
            var internet = profile.GetNetworkConnectivityLevel() == global::Windows.Networking.Connectivity.NetworkConnectivityLevel.InternetAccess;
            return new(kind, profile.ProfileName, internet, profile.GetSignalBars() ?? 0, address, stats?.BytesReceived ?? 0, stats?.BytesSent ?? 0);
        }
        catch (Exception ex)
        {
            Log.Warn("Netzwerkstatus: " + ex.Message);
            return new(NetworkKind.None, "Unbekannt", false, 0, null, 0, 0);
        }
    }

    /// <summary>Der Adapter mit Standardgateway trägt den Internetverkehr (nicht VPN-/VM-Adapter ohne Route).</summary>
    private static NetworkInterface? ActiveInterface() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
        .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Any(g => !g.Address.Equals(System.Net.IPAddress.Any)))
        .ThenByDescending(n => n.Speed).FirstOrDefault();
}

public sealed record MachineInfo(string ComputerName, string Windows, string Cpu, string Gpu, string Memory)
{
    private static MachineInfo? _cached;
    public static TimeSpan Uptime => TimeSpan.FromMilliseconds(Native.GetTickCount64());

    public static MachineInfo Read()
    {
        if (_cached is not null) return _cached;
        var build = Environment.OSVersion.Version.Build;
        var display = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion", null) as string;
        var cpu = (Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", null) as string)?.Trim() ?? "Unbekannt";
        var device = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
        var gpu = "Unbekannt";
        for (uint i = 0; Native.EnumDisplayDevices(null, i, ref device, 0); i++)
            if ((device.StateFlags & 4) != 0) { gpu = device.DeviceString; break; } // Karte des Hauptmonitors
        var memory = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        Native.GlobalMemoryStatusEx(ref memory);
        return _cached = new MachineInfo(Environment.MachineName, $"Windows {(build >= 22000 ? "11" : "10")} {display} ({build})", cpu, gpu, $"{memory.ullTotalPhys / 1073741824.0:0.#} GB");
    }
}

using System.Runtime.InteropServices;
using VortexUI.Core;

namespace VortexUI.Platform;

[ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioClient
{
    [PreserveSig] int Initialize(int shareMode, uint flags, long buffer, long period, IntPtr format, IntPtr session);
    [PreserveSig] int GetBufferSize(out uint frames);
    [PreserveSig] int GetStreamLatency(out long latency);
    [PreserveSig] int GetCurrentPadding(out uint frames);
    [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
    [PreserveSig] int GetMixFormat(out IntPtr format);
    [PreserveSig] int GetDevicePeriod(out long standard, out long minimum);
    [PreserveSig] int Start();
    [PreserveSig] int Stop();
    [PreserveSig] int Reset();
    [PreserveSig] int SetEventHandle(IntPtr handle);
    [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
}

[ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioCaptureClient
{
    [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong time);
    [PreserveSig] int ReleaseBuffer(uint frames);
    [PreserveSig] int GetNextPacketSize(out uint frames);
}

/// <summary>
/// Hört mit, was der PC gerade über das Standardgerät ausgibt. Gehalten werden nur die letzten Millisekunden im Speicher,
/// aus denen der Visualizer sein Spektrum berechnet. Es wird nichts aufgezeichnet, und Mikrofone sind nicht beteiligt.
/// Läuft nur, solange ein Visualizer sichtbar ist.
/// </summary>
public sealed class LoopbackService : IDisposable
{
    public const int Window = 2048;
    private readonly float[] _ring = new float[Window * 4];
    private readonly Lock _gate = new();
    private int _write, _users;
    private volatile bool _stop;
    private Thread? _thread;
    private long _lastSound = long.MinValue / 2;

    public int SampleRate { get; private set; } = 48_000;
    public bool IsSilent => Environment.TickCount64 - Interlocked.Read(ref _lastSound) > 900;

    public void Acquire()
    {
        lock (_gate)
        {
            if (++_users > 1) return;
            _stop = false;
            _thread = new Thread(Run) { IsBackground = true, Name = "Audio-Visualizer", Priority = ThreadPriority.BelowNormal };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }
    }

    public void Release()
    {
        Thread? ending = null;
        lock (_gate) if (_users > 0 && --_users == 0) { _stop = true; ending = _thread; _thread = null; }
        ending?.Join(500);
    }

    /// <summary>Kopiert die neuesten Abtastwerte (Mono).</summary>
    public void Read(Span<float> target)
    {
        lock (_ring)
        {
            var start = (_write - target.Length + _ring.Length * 2) % _ring.Length;
            for (var i = 0; i < target.Length; i++) target[i] = _ring[(start + i) % _ring.Length];
        }
    }

    private void Run()
    {
        while (!_stop)
        {
            try { Capture(); }
            catch (Exception ex) { Log.Warn("Visualizer: " + ex.Message); }
            for (var i = 0; i < 10 && !_stop; i++) Thread.Sleep(100); // Gerät gewechselt oder nicht vorhanden: gleich erneut versuchen.
        }
    }

    private unsafe void Capture()
    {
        var enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"))!)!;
        if (enumerator.GetDefaultAudioEndpoint(0, 1, out var device) != 0) return;
        device.GetId(out var id);
        var iid = typeof(IAudioClient).GUID;
        if (device.Activate(ref iid, 23, 0, out var raw) != 0) return;
        var client = (IAudioClient)raw;
        Marshal.ThrowExceptionForHR(client.GetMixFormat(out var format));
        int channels = Marshal.ReadInt16(format, 2), rate = Marshal.ReadInt32(format, 4), bits = Marshal.ReadInt16(format, 14);
        try
        {
            if (bits != 32 || channels < 1) return; // Das gemeinsame Mischformat ist immer Gleitkomma.
            Marshal.ThrowExceptionForHR(client.Initialize(0, 0x00020000 /* LOOPBACK */, 2_000_000, 0, format, 0));
        }
        finally { Marshal.FreeCoTaskMem(format); }
        iid = typeof(IAudioCaptureClient).GUID;
        Marshal.ThrowExceptionForHR(client.GetService(ref iid, out raw));
        var capture = (IAudioCaptureClient)raw;
        SampleRate = rate;
        Marshal.ThrowExceptionForHR(client.Start());
        var nextCheck = Environment.TickCount64 + 2000;
        try
        {
            while (!_stop)
            {
                while (capture.GetNextPacketSize(out var waiting) is var hr && waiting > 0)
                {
                    if (hr != 0) return;
                    if (capture.GetBuffer(out var data, out var frames, out var flags, out _, out _) != 0) return;
                    Store((float*)data, (int)frames, channels, silent: (flags & 2) != 0);
                    capture.ReleaseBuffer(frames);
                }
                Thread.Sleep(IsSilent ? 60 : 11);
                if (Environment.TickCount64 < nextCheck) continue;
                nextCheck = Environment.TickCount64 + 2000;
                if (enumerator.GetDefaultAudioEndpoint(0, 1, out var current) != 0 || current.GetId(out var now) != 0 || now != id) return;
            }
        }
        finally { client.Stop(); }
    }

    private unsafe void Store(float* data, int frames, int channels, bool silent)
    {
        float peak = 0;
        lock (_ring)
        {
            for (var i = 0; i < frames; i++)
            {
                float sum = 0;
                if (!silent) for (var c = 0; c < Math.Min(2, channels); c++) sum += data[i * channels + c];
                sum /= Math.Min(2, channels);
                peak = Math.Max(peak, Math.Abs(sum));
                _ring[_write] = sum;
                _write = (_write + 1) % _ring.Length;
            }
        }
        if (peak > 0.0004f) Interlocked.Exchange(ref _lastSound, Environment.TickCount64);
    }

    public void Dispose() { lock (_gate) { _users = 0; _stop = true; } }
}

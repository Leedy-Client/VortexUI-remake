using System.Runtime.InteropServices;
using VortexUI.Core;

namespace VortexUI.Platform;

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(int flow, int state, out IntPtr devices);
    [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
    [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDevice
{
    [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
    [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetState(out int state);
}

[ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMNotificationClient
{
    [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, int state);
    [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
    [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
    [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? id);
    [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, PROPERTYKEY key);
}

[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioEndpointVolume
{
    [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback callback);
    [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback callback);
    [PreserveSig] int GetChannelCount(out uint count);
    [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid context);
    [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
    [PreserveSig] int GetMasterVolumeLevel(out float db);
    [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
    [PreserveSig] int SetChannelVolumeLevel(uint channel, float db, ref Guid context);
    [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
    [PreserveSig] int GetChannelVolumeLevel(uint channel, out float db);
    [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
    [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
}

[ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioEndpointVolumeCallback
{
    [PreserveSig] int OnNotify(IntPtr data);
}

public sealed record VolumeState(bool Available, double Level, bool Muted, string Device);

/// <summary>Hauptlautstärke des Standardgeräts über Core Audio. Änderungen von außen kommen als Ereignis an.</summary>
public sealed class AudioService : IDisposable
{
    private readonly IMMDeviceEnumerator? _enumerator;
    private readonly VolumeCallback _volumeCallback;
    private readonly DeviceCallback _deviceCallback;
    private readonly Lock _gate = new();
    private IAudioEndpointVolume? _volume;
    private Guid _context = Guid.NewGuid();

    public VolumeState State { get; private set; } = new(false, 0, false, "Kein Ausgabegerät");

    /// <summary>Kommt aus einem Hintergrundthread.</summary>
    public event Action? Changed;

    public AudioService()
    {
        _volumeCallback = new VolumeCallback(this);
        _deviceCallback = new DeviceCallback(this);
        try
        {
            _enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"))!)!;
            _enumerator.RegisterEndpointNotificationCallback(_deviceCallback);
            Attach();
        }
        catch (Exception ex) { Log.Error("Audiodienst nicht verfügbar", ex); }
    }

    private void Attach()
    {
        lock (_gate)
        {
            var name = "Kein Ausgabegerät";
            _volume?.UnregisterControlChangeNotify(_volumeCallback);
            _volume = null;
            if (_enumerator is not null && _enumerator.GetDefaultAudioEndpoint(0, 1, out var device) == 0)
            {
                var iid = typeof(IAudioEndpointVolume).GUID;
                if (device.Activate(ref iid, 23, 0, out var volume) == 0)
                {
                    _volume = (IAudioEndpointVolume)volume;
                    _volume.RegisterControlChangeNotify(_volumeCallback);
                }
                name = FriendlyName(device) ?? "Standardgerät";
            }
            State = State with { Device = name };
        }
        Update();
    }

    private static string? FriendlyName(IMMDevice device)
    {
        if (device.OpenPropertyStore(0, out var store) != 0) return null;
        var key = new PROPERTYKEY(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);
        if (store.GetValue(ref key, out var value) != 0) return null;
        try { return value.vt == 31 ? Marshal.PtrToStringUni(value.ptr) : null; }
        finally { Native.PropVariantClear(ref value); }
    }

    private void Update()
    {
        lock (_gate)
        {
            State = _volume is not null && _volume.GetMasterVolumeLevelScalar(out var level) == 0 && _volume.GetMute(out var muted) == 0
                ? State with { Available = true, Level = level, Muted = muted }
                : State with { Available = false, Level = 0 };
        }
        Changed?.Invoke();
    }

    public void SetLevel(double level)
    {
        lock (_gate)
        {
            if (_volume is null) return;
            _volume.SetMasterVolumeLevelScalar((float)Math.Clamp(level, 0, 1), ref _context);
            if (level > 0 && State.Muted) _volume.SetMute(false, ref _context);
        }
    }

    public void ToggleMute()
    {
        lock (_gate) _volume?.SetMute(!State.Muted, ref _context);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            try
            {
                _volume?.UnregisterControlChangeNotify(_volumeCallback);
                _enumerator?.UnregisterEndpointNotificationCallback(_deviceCallback);
            }
            catch (COMException) { }
            _volume = null;
        }
    }

    // Aus einem Core-Audio-Rückruf heraus darf die Schnittstelle nicht erneut benutzt werden, daher der Umweg über den Threadpool.
    [ComVisible(true)]
    private sealed class VolumeCallback(AudioService owner) : IAudioEndpointVolumeCallback
    {
        public int OnNotify(IntPtr data) { ThreadPool.QueueUserWorkItem(_ => owner.Update()); return 0; }
    }

    [ComVisible(true)]
    private sealed class DeviceCallback(AudioService owner) : IMMNotificationClient
    {
        public int OnDeviceStateChanged(string id, int state) => 0;
        public int OnDeviceAdded(string id) => 0;
        public int OnDeviceRemoved(string id) => 0;
        public int OnPropertyValueChanged(string id, PROPERTYKEY key) => 0;
        public int OnDefaultDeviceChanged(int flow, int role, string? id)
        {
            if (flow == 0 && role == 1) ThreadPool.QueueUserWorkItem(_ => owner.Attach());
            return 0;
        }
    }
}

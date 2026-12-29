using System.Runtime.InteropServices;
using VortexUI.Core;

namespace VortexUI.Platform;

public sealed record VolumeState(bool Available, double Level, bool Muted, string Device);

/// <summary>Hauptlautstärke des Standardgeräts über Core Audio. Änderungen von außen kommen als Ereignis an.</summary>
public sealed class AudioService : IDisposable
{
    private const string CoreAudio = "/System/Library/Frameworks/CoreAudio.framework/CoreAudio";
    private const uint SystemObject = 1, Global = 0x676C6F62 /* glob */, Output = 0x6F757470 /* outp */;
    private const uint DefaultOutput = 0x644F7574 /* dOut */, Volume = 0x766D7663 /* vmvc */, Mute = 0x6D757465 /* mute */, Name = 0x6C6E616D /* lnam */;

    [StructLayout(LayoutKind.Sequential)] private struct Address(uint selector, uint scope) { public uint Selector = selector, Scope = scope, Element = 0; }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Listener(uint id, uint count, IntPtr addresses, IntPtr client);
    [DllImport(CoreAudio)] private static extern byte AudioObjectHasProperty(uint id, in Address address);
    [DllImport(CoreAudio)] private static extern int AudioObjectGetPropertyData(uint id, in Address address, uint qualifierSize, IntPtr qualifier, ref uint size, out uint data);
    [DllImport(CoreAudio)] private static extern int AudioObjectGetPropertyData(uint id, in Address address, uint qualifierSize, IntPtr qualifier, ref uint size, out float data);
    [DllImport(CoreAudio)] private static extern int AudioObjectGetPropertyData(uint id, in Address address, uint qualifierSize, IntPtr qualifier, ref uint size, out IntPtr data);
    [DllImport(CoreAudio)] private static extern int AudioObjectSetPropertyData(uint id, in Address address, uint qualifierSize, IntPtr qualifier, uint size, in uint data);
    [DllImport(CoreAudio)] private static extern int AudioObjectSetPropertyData(uint id, in Address address, uint qualifierSize, IntPtr qualifier, uint size, in float data);
    [DllImport(CoreAudio)] private static extern int AudioObjectAddPropertyListener(uint id, in Address address, Listener listener, IntPtr client);
    [DllImport(CoreAudio)] private static extern int AudioObjectRemovePropertyListener(uint id, in Address address, Listener listener, IntPtr client);

    private readonly Lock _gate = new();
    private readonly Listener _onValue, _onDevice; // Als Feld, damit die Speicherbereinigung sie nicht abräumt.
    private uint _device;

    public VolumeState State { get; private set; } = new(false, 0, false, "Kein Ausgabegerät");

    /// <summary>Kommt aus einem Hintergrundthread.</summary>
    public event Action? Changed;

    public AudioService()
    {
        // Aus einem Core-Audio-Rückruf heraus wird nichts abgefragt, daher der Umweg über den Threadpool.
        _onValue = (_, _, _, _) => { ThreadPool.QueueUserWorkItem(_ => Update()); return 0; };
        _onDevice = (_, _, _, _) => { ThreadPool.QueueUserWorkItem(_ => Attach()); return 0; };
        if (!ObjC.Available) { State = new(true, 0.6, false, "MacBook Pro-Lautsprecher"); return; }
        AudioObjectAddPropertyListener(SystemObject, new Address(DefaultOutput, Global), _onDevice, 0);
        Attach();
    }

    private void Attach()
    {
        lock (_gate)
        {
            Detach();
            uint size = 4;
            if (AudioObjectGetPropertyData(SystemObject, new Address(DefaultOutput, Global), 0, 0, ref size, out _device) != 0) _device = 0;
            var name = "Kein Ausgabegerät";
            if (_device != 0)
            {
                AudioObjectAddPropertyListener(_device, new Address(Volume, Output), _onValue, 0);
                AudioObjectAddPropertyListener(_device, new Address(Mute, Output), _onValue, 0);
                size = (uint)IntPtr.Size;
                name = "Standardgerät";
                if (AudioObjectGetPropertyData(_device, new Address(Name, Global), 0, 0, ref size, out IntPtr text) == 0 && text != 0)
                {
                    name = ObjC.Pool(() => ObjC.Text(text)) ?? name;
                    WindowTracker.CFRelease(text);
                }
            }
            State = State with { Device = name };
        }
        Update();
    }

    private void Detach()
    {
        if (_device == 0) return;
        AudioObjectRemovePropertyListener(_device, new Address(Volume, Output), _onValue, 0);
        AudioObjectRemovePropertyListener(_device, new Address(Mute, Output), _onValue, 0);
        _device = 0;
    }

    private void Update()
    {
        lock (_gate)
        {
            uint size = 4, muteSize = 4;
            // Monitore über HDMI und manche USB-Geräte regeln ihre Lautstärke selbst.
            if (_device == 0 || AudioObjectHasProperty(_device, new Address(Volume, Output)) == 0 || AudioObjectGetPropertyData(_device, new Address(Volume, Output), 0, 0, ref size, out float level) != 0)
                State = State with { Available = false, Level = 0 };
            else State = State with { Available = true, Level = level, Muted = AudioObjectGetPropertyData(_device, new Address(Mute, Output), 0, 0, ref muteSize, out uint muted) == 0 && muted != 0 };
        }
        Changed?.Invoke();
    }

    public void SetLevel(double level)
    {
        lock (_gate)
        {
            if (!ObjC.Available) { State = State with { Level = level }; return; }
            if (_device == 0) return;
            AudioObjectSetPropertyData(_device, new Address(Volume, Output), 0, 0, 4, (float)Math.Clamp(level, 0, 1));
            if (level > 0 && State.Muted) AudioObjectSetPropertyData(_device, new Address(Mute, Output), 0, 0, 4, 0u);
        }
    }

    public void ToggleMute()
    {
        lock (_gate) if (_device != 0) AudioObjectSetPropertyData(_device, new Address(Mute, Output), 0, 0, 4, State.Muted ? 0u : 1u);
    }

    public void Dispose()
    {
        if (!ObjC.Available) return;
        lock (_gate) { AudioObjectRemovePropertyListener(SystemObject, new Address(DefaultOutput, Global), _onDevice, 0); Detach(); }
    }
}

public sealed record AppVolume(string Key, string Name, string? ExePath, string? AppId, bool SystemSounds, double Level, bool Muted, bool Playing);

/// <summary>
/// macOS regelt die Lautstärke nur für das ganze Gerät, nicht je Programm. Das Discord-Widget benutzt dieselben Namen wie unter Windows
/// und bekommt hier eine leere Liste.
/// </summary>
#pragma warning disable CS0067, CS9113
public sealed class AppMixer(bool capture = false, Func<string, bool>? only = null, bool meters = true) : IDisposable
{
    public event Action? Changed, PeaksChanged;
    public IReadOnlyList<AppVolume> Apps => [];
    public double Peak(string key) => 0;
    public void Start(bool wait = true) { }
    public void SetLevel(string key, double level) { }
    public void SetMuted(string key, bool muted) { }
    public void Dispose() { }
}
#pragma warning restore CS0067, CS9113

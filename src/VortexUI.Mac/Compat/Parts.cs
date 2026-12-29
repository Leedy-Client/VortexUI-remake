using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;

namespace System.Windows
{
    public static class DataFormats { public const string FileDrop = "FileDrop", UnicodeText = "UnicodeText"; }

    public interface IDataObject
    {
        object? GetData(string format);
        bool GetDataPresent(string format);
    }

    public sealed class DataObject(string format, object data) : IDataObject
    {
        public object? GetData(string wanted) => wanted == format ? data : null;
        public bool GetDataPresent(string wanted) => wanted == format;
    }

    public sealed class DragEventArgs(Avalonia.Input.DragEventArgs inner) : EventArgs, IDataObject
    {
        /// <summary>Was gerade innerhalb des Programms gezogen wird. Es muss nicht den Umweg über das System nehmen.</summary>
        internal static DataObject? Own { get; set; }

        public IDataObject Data => Own ?? (IDataObject)this;
        public bool Handled { get => inner.Handled; set => inner.Handled = value; }
        public DragDropEffects Effects { get => inner.DragEffects; set => inner.DragEffects = value; }
        public Point GetPosition(Visual relativeTo) => inner.GetPosition(relativeTo);

        public object? GetData(string format) => format switch
        {
            DataFormats.FileDrop when inner.DataTransfer.TryGetFiles() is { Length: > 0 } files => files.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray(),
            DataFormats.UnicodeText => inner.DataTransfer.TryGetText(),
            _ => null,
        };
        public bool GetDataPresent(string format) => format == DataFormats.FileDrop && inner.DataTransfer.Contains(DataFormat.File) || format == DataFormats.UnicodeText && inner.DataTransfer.Contains(DataFormat.Text);
    }

    public delegate void DragEventHandler(object sender, DragEventArgs e);

    public static class DragDrop
    {
        public static async void DoDragDrop(Control source, DataObject data, DragDropEffects effects)
        {
            if (Mouse.Last is not { } pointer) return;
            var carrier = new DataTransfer();
            carrier.Add(DataTransferItem.CreateText("VortexUI"));
            DragEventArgs.Own = data;
            try { await Avalonia.Input.DragDrop.DoDragDropAsync(pointer, carrier, effects); }
            catch (Exception ex) { VortexUI.Core.Log.Warn("Ziehen: " + ex.Message); }
            finally { DragEventArgs.Own = null; }
        }

        extension(Control c)
        {
            public Hook<DragEventHandler> Drop { get => Hooks.On<DragEventHandler, Avalonia.Input.DragEventArgs>(c, Avalonia.Input.DragDrop.DropEvent, f => (_, e) => f(c, new(e))); set { } }
            public Hook<DragEventHandler> DragOver { get => Hooks.On<DragEventHandler, Avalonia.Input.DragEventArgs>(c, Avalonia.Input.DragDrop.DragOverEvent, f => (_, e) => f(c, new(e))); set { } }
        }
    }

    public enum LineStackingStrategy { MaxHeight, BlockLineHeight }
    public enum FontNumeralAlignment { Normal, Proportional, Tabular }
}

namespace System.Windows.Controls.Primitives
{
    public enum PlacementMode { MousePoint, Bottom, Top, Left, Right }

    internal static class Placing
    {
        public static Avalonia.Controls.PlacementMode Of(PlacementMode mode) => mode switch
        {
            PlacementMode.Bottom => Avalonia.Controls.PlacementMode.BottomEdgeAlignedLeft, PlacementMode.Top => Avalonia.Controls.PlacementMode.TopEdgeAlignedLeft,
            PlacementMode.Left => Avalonia.Controls.PlacementMode.LeftEdgeAlignedTop, PlacementMode.Right => Avalonia.Controls.PlacementMode.RightEdgeAlignedTop, _ => Avalonia.Controls.PlacementMode.Pointer,
        };
    }

    public class UniformGrid : Avalonia.Controls.Primitives.UniformGrid { protected override Type StyleKeyOverride => typeof(Avalonia.Controls.Primitives.UniformGrid); }

    public sealed class Popup : Avalonia.Controls.Primitives.Popup
    {
        protected override Type StyleKeyOverride => typeof(Avalonia.Controls.Primitives.Popup);
        public new PlacementMode Placement { set => base.Placement = Placing.Of(value); }
        public bool StaysOpen { set => IsLightDismissEnabled = !value; }
        public bool AllowsTransparency { set { } }

        public new bool IsOpen
        {
            get => base.IsOpen;
            set
            {
                // Ohne Eltern fände der Inhalt weder Stile noch Farben.
                if (value && Parent is null && PlacementTarget is { } owner) ((ISetLogicalParent)this).SetParent(owner);
                base.IsOpen = value;
            }
        }
    }
}

namespace System.Windows.Documents
{
    public static class Typography
    {
        /// <summary>Gleich breite Ziffern, damit laufende Uhren nicht zappeln.</summary>
        public static void SetNumeralAlignment(TextBlock text, FontNumeralAlignment alignment) =>
            text.FontFeatures = alignment == FontNumeralAlignment.Tabular ? [FontFeature.Parse("tnum")] : null;
    }
}

namespace System.Windows.Input
{
    public enum FocusNavigationDirection { First, Next, Previous }
    public sealed record TraversalRequest(FocusNavigationDirection Direction);

    public static class FocusExtensions
    {
        /// <summary>Gibt den Fokus an das erste bedienbare Element in diesem Bereich.</summary>
        public static bool MoveFocus(this Control area, TraversalRequest request) =>
            area.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c is { Focusable: true, IsEffectivelyVisible: true, IsEffectivelyEnabled: true })?.Focus(NavigationMethod.Tab) ?? false;
    }

    public static class KeyInterop
    {
        /// <summary>Tastennummern wie unter Windows, denn so stehen Tastenkürzel in den gemeinsamen Einstellungen.</summary>
        public static int VirtualKeyFromKey(Key key) => key switch
        {
            >= Key.A and <= Key.Z => 0x41 + (key - Key.A), >= Key.D0 and <= Key.D9 => 0x30 + (key - Key.D0),
            >= Key.NumPad0 and <= Key.NumPad9 => 0x60 + (key - Key.NumPad0), >= Key.F1 and <= Key.F24 => 0x70 + (key - Key.F1),
            Key.Space => 0x20, Key.Tab => 0x09, Key.Enter => 0x0D, Key.Escape => 0x1B, Key.Back => 0x08, Key.Delete => 0x2E, Key.Insert => 0x2D,
            Key.PageUp => 0x21, Key.PageDown => 0x22, Key.End => 0x23, Key.Home => 0x24, Key.Left => 0x25, Key.Up => 0x26, Key.Right => 0x27, Key.Down => 0x28,
            Key.Multiply => 0x6A, Key.Add => 0x6B, Key.Subtract => 0x6D, Key.Decimal => 0x6E, Key.Divide => 0x6F,
            Key.OemSemicolon => 0xBA, Key.OemPlus => 0xBB, Key.OemComma => 0xBC, Key.OemMinus => 0xBD, Key.OemPeriod => 0xBE, Key.OemQuestion => 0xBF, Key.OemTilde => 0xC0,
            Key.OemOpenBrackets => 0xDB, Key.OemPipe => 0xDC, Key.OemCloseBrackets => 0xDD, Key.OemQuotes => 0xDE, Key.OemBackslash => 0xE2,
            _ => 0,
        };
    }
}

namespace System.Security.Cryptography
{
    public enum DataProtectionScope { CurrentUser }

    /// <summary>
    /// shortcut: Der Discord-Zugang liegt auf dem Mac ohne eigene Verschlüsselung im Datenordner unter ~/Library, den nur das eigene Konto öffnen darf.
    /// In den Schlüsselbund gehört er, sobald die App eine feste Signatur hat. Bis dahin würde macOS nach jedem Update nach dem Kennwort fragen.
    /// </summary>
    public static class ProtectedData
    {
        public static byte[] Protect(byte[] data, byte[]? purpose, DataProtectionScope scope) => data;
        public static byte[] Unprotect(byte[] data, byte[]? purpose, DataProtectionScope scope) => data;
    }
}

namespace System.Media
{
    /// <summary>Spielt eine WAV-Datei aus dem Speicher über NSSound.</summary>
    public sealed class SoundPlayer(Stream stream) : IDisposable
    {
        private IntPtr _sound;

        public unsafe void Play()
        {
            if (!ObjC.Available) return;
            Dispose();
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            fixed (byte* bytes = copy.GetBuffer()) _sound = ObjC.Send(ObjC.Send(ObjC.Class("NSSound"), "alloc"), "initWithData:", ObjC.Send(ObjC.Class("NSData"), "dataWithBytes:length:", (IntPtr)bytes, (IntPtr)copy.Length));
            ObjC.SendBool(_sound, "play");
        }

        public void Stop() { if (_sound != 0) ObjC.SendBool(_sound, "stop"); }
        public void Dispose() { Stop(); ObjC.Send(_sound, "release"); _sound = 0; }
    }
}

namespace Microsoft.Win32
{
    public enum PowerModes { Resume, StatusChange, Suspend }
    public sealed class PowerModeChangedEventArgs(PowerModes mode) : EventArgs { public PowerModes Mode => mode; }
    public delegate void PowerModeChangedEventHandler(object sender, PowerModeChangedEventArgs e);

    /// <summary>
    /// Merkt Ruhezustand und verstellte Uhr daran, dass Uhrzeit und Laufzeit auseinanderlaufen: Die Laufzeit steht im Ruhezustand still.
    /// </summary>
    public static class SystemEvents
    {
        private static Timer? _timer;
        private static long _ticks;
        private static DateTime _time;

        public static event PowerModeChangedEventHandler? PowerModeChanged { add { _power += value; Watch(); } remove { _power -= value; Watch(); } }
        public static event EventHandler? TimeChanged { add { _clock += value; Watch(); } remove { _clock -= value; Watch(); } }
        private static PowerModeChangedEventHandler? _power;
        private static EventHandler? _clock;

        private static void Watch()
        {
            if (_power is null && _clock is null) { _timer?.Dispose(); _timer = null; return; }
            if (_timer is not null) return;
            (_ticks, _time) = (Environment.TickCount64, DateTime.UtcNow);
            _timer = new Timer(_ => Compare(), null, 5000, 5000);
        }

        private static void Compare()
        {
            var (ticks, time) = (Environment.TickCount64, DateTime.UtcNow);
            var drift = (time - _time).TotalMilliseconds - (ticks - _ticks);
            (_ticks, _time) = (ticks, time);
            if (Math.Abs(drift) < 2000) return;
            _clock?.Invoke(null, EventArgs.Empty);
            _power?.Invoke(typeof(SystemEvents), new(PowerModes.Resume));
        }
    }

    public abstract class FileDialog
    {
        public string Title { get; set; } = "";
        /// <summary>Wie unter Windows: „Name|*.a;*.b“, mehrere Gruppen hintereinander. Der Mac zeigt sie als eine Auswahl.</summary>
        public string Filter { get; set; } = "";
        public string InitialDirectory { get; set; } = "";
        public string FileName { get; set; } = "";
        public string[] FileNames { get; protected set; } = [];

        protected string[] Extensions
        {
            get
            {
                var all = Filter.Split('|').Where((_, i) => i % 2 == 1).SelectMany(p => p.Split(';')).Select(p => p.TrimStart('*').TrimStart('.')).ToArray();
                return all.Contains("") ? [] : all; // „*.*“ erlaubt alles.
            }
        }

        protected abstract string[] Ask();

        public bool? ShowDialog(Window? owner = null)
        {
            var result = Ask();
            if (result.Length == 0) return false;
            (FileNames, FileName) = (result, result[0]);
            return true;
        }
    }

    public sealed class OpenFileDialog : FileDialog
    {
        public bool Multiselect { get; set; }
        public bool DereferenceLinks { get; set; } = true;
        protected override string[] Ask() => FilePanel.Open(Title, Extensions, folders: false, Multiselect, DereferenceLinks, InitialDirectory);
    }

    public sealed class OpenFolderDialog : FileDialog
    {
        public string FolderName => FileName;
        protected override string[] Ask() => FilePanel.Open(Title, [], folders: true, false, true, InitialDirectory);
    }

    public sealed class SaveFileDialog : FileDialog
    {
        protected override string[] Ask() => FilePanel.Save(Title, FileName, Extensions, InitialDirectory) is { } path ? [path] : [];
    }
}

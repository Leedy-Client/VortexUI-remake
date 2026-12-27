using System.Numerics;
using System.Runtime.InteropServices;
using VortexUI.Core;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;

namespace VortexUI.Platform;

/// <summary>
/// Durchsichtige Ebene, auf der ein Fenster fliegt. Das Bild liefert der Fenstermanager von Windows live und auf der Grafikkarte
/// (DWM-Miniaturansicht), VortexUI gibt nur vor, welcher Streifen wohin kommt. Eine zweite Ebene darüber zeichnet mit Windows Composition die Leuchtkante.
/// Beide nehmen nie den Fokus und lassen jeden Klick zum echten Fenster durch.
/// </summary>
internal sealed class MotionStage : IDisposable
{
    private const string Class = "VortexUI.Bewegung";
    private const uint ExStyle = 0x8 /* TOPMOST */ | 0x20 /* TRANSPARENT */ | 0x80 /* TOOLWINDOW */ | 0x80000 /* LAYERED */ | 0x200000 /* NOREDIRECTIONBITMAP */ | 0x08000000 /* NOACTIVATE */;

    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);

    private static readonly Native.WndProc Proc = WndProc;
    private static bool _registered;
    private readonly IntPtr _hwnd, _light;
    private readonly MotionGlow? _glow;
    private readonly List<IntPtr> _thumbs = [];
    private RECT _area;
    private SIZE _source;
    private RECT _crop;
    private IntPtr _shown;
    private MotionSide _side;

    public bool InUse { get; private set; }
    public int SliceCount => _thumbs.Count;

    public MotionStage(Compositor? compositor)
    {
        if (!_registered)
        {
            _registered = true;
            var cls = new WNDCLASSEX { cbSize = Marshal.SizeOf<WNDCLASSEX>(), lpszClassName = Class, hInstance = Native.GetModuleHandle(null), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(Proc) };
            Native.RegisterClassEx(ref cls);
        }
        _hwnd = Layer();
        if (compositor is null) return;
        // Livebilder liegen in ihrem Fenster immer zuoberst. Die Leuchtkante braucht deshalb ein eigenes darüber.
        _light = Layer();
        try { _glow = new MotionGlow(compositor, _light); }
        catch (Exception ex) { Log.Warn("Fensterbewegung ohne Leuchtkante: " + ex.Message); }
    }

    private static IntPtr Layer()
    {
        var hwnd = Native.CreateWindowEx(ExStyle, Class, "VortexUI Bewegung", 0x80000000 /* POPUP */, 0, 0, 16, 16, 0, 0, Native.GetModuleHandle(null), 0);
        SetLayeredWindowAttributes(hwnd, 0, 255, 2);
        int on = 1;
        Native.DwmSetWindowAttribute(hwnd, 3 /* TRANSITIONS_FORCEDISABLED */, ref on, 4);
        Native.DwmSetWindowAttribute(hwnd, 12 /* EXCLUDED_FROM_PEEK */, ref on, 4);
        return hwnd;
    }

    private static IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam) =>
        msg == 0x84 /* NCHITTEST */ ? -1 /* HTTRANSPARENT */ : Native.DefWindowProc(hwnd, msg, wParam, lParam);

    /// <param name="source">Fenster, dessen Livebild fliegt.</param>
    /// <param name="visible">Sichtbare Kanten dieses Fensters auf dem Schirm.</param>
    /// <param name="below">Fenster, direkt hinter dem die Ebene liegen soll: die Leiste, oder bei der Vorbereitung das Fenster selbst. 0: ganz oben.</param>
    public bool Begin(IntPtr source, RECT area, MotionSide side, int slices, IntPtr below, uint accent)
    {
        (_area, _side) = (area, side);
        for (var i = 0; i < slices; i++)
        {
            if (Native.DwmRegisterThumbnail(_hwnd, source, out var thumb) != 0) { End(); return false; }
            _thumbs.Add(thumb);
        }
        if (Native.DwmQueryThumbnailSourceSize(_thumbs[0], out _source) != 0 || _source.Width < 8 || _source.Height < 8) { End(); return false; }
        InUse = true;
        _shown = source;
        Crop();
        _glow?.Begin(slices, side, accent);
        Place(below);
        return true;
    }

    /// <summary>Ordnet die Ebene neu ein, ohne an ihrem Bild etwas zu ändern.</summary>
    public void Place(IntPtr below)
    {
        const uint flags = Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER | Native.SWP_SHOWWINDOW;
        var top = below == 0 || (Native.GetWindowLongPtr(below, Native.GWL_EXSTYLE).ToInt64() & Native.WS_EX_TOPMOST) != 0;
        foreach (var hwnd in _glow is null ? [_hwnd] : new[] { _light, _hwnd })
        {
            // Lag die Ebene zuletzt unter einem gewöhnlichen Fenster, hat sie ihren Platz ganz oben verloren.
            if (top) Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, _area.Left, _area.Top, _area.Width, _area.Height, flags);
            if (below != 0) Native.SetWindowPos(hwnd, below, _area.Left, _area.Top, _area.Width, _area.Height, flags);
            below = hwnd;
        }
    }

    public bool Covers(RECT rect) => rect.Left >= _area.Left && rect.Top >= _area.Top && rect.Right <= _area.Right && rect.Bottom <= _area.Bottom;

    /// <summary>Das Fenster hat seine Größe geändert.</summary>
    public void Refresh()
    {
        if (_thumbs.Count == 0 || Native.DwmQueryThumbnailSourceSize(_thumbs[0], out var size) != 0 || size.Width <= 8) return;
        _source = size;
        Crop();
    }

    /// <summary>
    /// Das Livebild umfasst auch den unsichtbaren Rand, an dem sich ein Fenster ziehen lässt. Gezeigt wird nur der sichtbare Teil,
    /// sonst säße das Bild am Ziel ein paar Pixel neben dem echten Fenster.
    /// </summary>
    private void Crop()
    {
        _crop = new RECT(0, 0, _source.Width, _source.Height);
        if (Native.IsIconic(_shown) || !Native.GetWindowRect(_shown, out var full) || Math.Abs(full.Width - _source.Width) > 1 || Math.Abs(full.Height - _source.Height) > 1) return;
        var visible = WindowStyler.VisibleBounds(_shown);
        var crop = new RECT(visible.Left - full.Left, visible.Top - full.Top, visible.Right - full.Left, visible.Bottom - full.Top);
        if (crop is { Left: >= 0, Top: >= 0 } && crop.Right <= _source.Width && crop.Bottom <= _source.Height && crop.Width > 8 && crop.Height > 8) _crop = crop;
    }

    public void Resize(RECT area)
    {
        _area = area;
        foreach (var hwnd in new[] { _light, _hwnd })
            if (hwnd != 0) Native.SetWindowPos(hwnd, 0, area.Left, area.Top, area.Width, area.Height, Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER | Native.SWP_NOZORDER);
    }

    /// <returns>Falsch, wenn das gezeigte Fenster nicht mehr existiert.</returns>
    /// <param name="opening">Bestimmt die Reihenfolge. Zeichnet Windows mitten in der Änderung, überlappen sich zwei Streifen, statt eine Lücke zu lassen.</param>
    public bool Draw(ReadOnlySpan<MotionSlice> slices, double opacity, double glow, bool opening = false)
    {
        var alive = true;
        for (var step = 0; step < _thumbs.Count; step++)
        {
            var i = opening ? _thumbs.Count - 1 - step : step;
            var target = slices[i].Target;
            var from = MotionShape.Source(slices[i], _side);
            var props = new DWM_THUMBNAIL_PROPERTIES
            {
                dwFlags = 1 | 2 | 4 | 8,
                rcDestination = new RECT(Px(target.Left - _area.Left), Px(target.Top - _area.Top), Px(target.Right - _area.Left), Px(target.Bottom - _area.Top)),
                rcSource = new RECT(_crop.Left + Px(from.Left * _crop.Width), _crop.Top + Px(from.Top * _crop.Height), _crop.Left + Px(from.Right * _crop.Width), _crop.Top + Px(from.Bottom * _crop.Height)),
                opacity = (byte)Math.Clamp(opacity * 255, 0, 255),
            };
            props.fVisible = props.rcDestination.Width > 0 && props.rcDestination.Height > 0;
            alive &= Native.DwmUpdateThumbnailProperties(_thumbs[i], ref props) == 0;
        }
        _glow?.Draw(slices, _area, glow);
        return alive;
    }

    private static int Px(double value) => (int)Math.Round(value);

    public void End()
    {
        foreach (var thumb in _thumbs) Native.DwmUnregisterThumbnail(thumb);
        _thumbs.Clear();
        _glow?.End();
        if (InUse) { Native.ShowWindow(_hwnd, Native.SW_HIDE); if (_light != 0) Native.ShowWindow(_light, Native.SW_HIDE); }
        InUse = false;
    }

    public void Dispose()
    {
        End();
        _glow?.Dispose();
        Native.DestroyWindow(_hwnd);
        if (_light != 0) Native.DestroyWindow(_light);
    }
}

/// <summary>
/// Leuchtkante eines fliegenden Fensters: weiche Lichtbänder an beiden Seiten und am fernen Ende. Sie folgen der Kontur als geschrägte Stücke
/// und liegen über dem Bild. Wo es sich verjüngt, verdecken sie die feinen Stufen zwischen den Streifen.
/// </summary>
internal sealed class MotionGlow : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] private struct QueueOptions { public int Size, ThreadType, Apartment; }
    [DllImport("coremessaging.dll")] private static extern int CreateDispatcherQueueController(QueueOptions options, out IntPtr controller);

    [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICompositorDesktopInterop
    {
        [PreserveSig] int CreateDesktopWindowTarget(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool topmost, out IntPtr target);
        [PreserveSig] int EnsureOnThread(uint threadId);
    }

    private const float Reach = 15, Inside = 3;
    private const int Pieces = 40;
    private readonly Compositor _compositor;
    private readonly DesktopWindowTarget _target;
    private readonly ContainerVisual _root;
    private readonly List<SpriteVisual> _low = [], _high = [];
    private readonly SpriteVisual _end;
    private CompositionLinearGradientBrush? _lowBrush, _highBrush, _endBrush;
    private uint _accent;
    private int _count;
    private MotionSide _side;

    /// <summary>Muss einmal in dem Thread aufgerufen werden, der die Ebenen bewegt. Null, wenn Windows das nicht anbietet.</summary>
    public static Compositor? CreateCompositor()
    {
        try
        {
            var hr = CreateDispatcherQueueController(new QueueOptions { Size = 12, ThreadType = 2 /* CURRENT */, Apartment = 2 /* STA */ }, out _);
            if (hr != 0) throw new COMException("Warteschlange", hr);
            return new Compositor();
        }
        catch (Exception ex) { Log.Warn("Fensterbewegung ohne Leuchtkante: " + ex.Message); return null; }
    }

    public MotionGlow(Compositor compositor, IntPtr hwnd)
    {
        _compositor = compositor;
        var iid = typeof(ICompositorDesktopInterop).GUID;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(((WinRT.IWinRTObject)compositor).NativeObject.ThisPtr, in iid, out var pointer));
        try
        {
            var interop = (ICompositorDesktopInterop)Marshal.GetObjectForIUnknown(pointer);
            Marshal.ThrowExceptionForHR(interop.CreateDesktopWindowTarget(hwnd, false, out var target));
            try { _target = DesktopWindowTarget.FromAbi(target); }
            finally { Marshal.Release(target); }
        }
        finally { Marshal.Release(pointer); }
        _root = compositor.CreateContainerVisual();
        _target.Root = _root;
        _end = compositor.CreateSpriteVisual();
        _root.Children.InsertAtTop(_end);
        _root.Opacity = 0;
    }

    private CompositionLinearGradientBrush Edge(uint accent, Vector2 from, Vector2 to)
    {
        var brush = _compositor.CreateLinearGradientBrush();
        (brush.StartPoint, brush.EndPoint) = (from, to);
        foreach (var (at, alpha) in new[] { (0f, 0), (0.42f, 22), (0.68f, 74), (0.80f, 190), (0.88f, 255), (0.94f, 170), (1f, 0) })
            brush.ColorStops.Add(_compositor.CreateColorGradientStop(at, Windows.UI.Color.FromArgb((byte)alpha, (byte)(accent >> 16), (byte)(accent >> 8), (byte)accent)));
        return brush;
    }

    public void Begin(int slices, MotionSide side, uint accent)
    {
        slices = Math.Min(slices, Pieces);
        if (_lowBrush is null || accent != _accent || side != _side)
        {
            _lowBrush?.Dispose(); _highBrush?.Dispose(); _endBrush?.Dispose();
            var upright = side is MotionSide.Bottom or MotionSide.Top;
            Vector2 zero = new(0, 0), across = upright ? new(1, 0) : new(0, 1), along = upright ? new(0, 1) : new(1, 0);
            _lowBrush = Edge(accent, zero, across);
            _highBrush = Edge(accent, across, zero);
            _endBrush = side is MotionSide.Bottom or MotionSide.Right ? Edge(accent, zero, along) : Edge(accent, along, zero);
            (_accent, _side) = (accent, side);
            foreach (var visual in _low) visual.Brush = _lowBrush;
            foreach (var visual in _high) visual.Brush = _highBrush;
            _end.Brush = _endBrush;
        }
        while (_low.Count < slices)
        {
            foreach (var (list, brush) in new[] { (_low, _lowBrush), (_high, _highBrush!) })
            {
                var visual = _compositor.CreateSpriteVisual();
                visual.Brush = brush;
                _root.Children.InsertAtTop(visual);
                list.Add(visual);
            }
        }
        for (var i = 0; i < _low.Count; i++) _low[i].IsVisible = _high[i].IsVisible = i < slices;
        _count = slices;
        _root.Opacity = 0;
    }

    public void Draw(ReadOnlySpan<MotionSlice> slices, RECT area, double strength)
    {
        _root.Opacity = (float)Math.Clamp(strength, 0, 1);
        if (strength <= 0.004) return;
        (_left, _top) = (area.Left, area.Top);
        var from = Border(slices, 0);
        for (var i = 0; i < _count; i++)
        {
            var end = (i + 1) * slices.Length / _count;
            var to = Border(slices, end);
            var steps = Math.Max(1, end - i * slices.Length / _count);
            Side(_low[i], from.Along, to.Along, from.Low, to.Low, steps, true);
            Side(_high[i], from.Along, to.Along, from.High, to.High, steps, false);
            from = to;
        }
        // Das ferne Ende ist immer der erste Streifen.
        var f = slices[0].Target;
        float x = (float)(f.Left - area.Left), y = (float)(f.Top - area.Top), w = (float)f.Width, h = (float)f.Height;
        switch (_side)
        {
            case MotionSide.Bottom: Put(_end, x, y - Reach, w, Reach + Inside); break;
            case MotionSide.Top: Put(_end, x, y + h - Inside, w, Reach + Inside); break;
            case MotionSide.Left: Put(_end, x + w - Inside, y, Reach + Inside, h); break;
            default: Put(_end, x - Reach, y, Reach + Inside, h); break;
        }
    }

    /// <summary>Kontur an einer Grenze zwischen zwei Streifen, entlang der Bewegungsrichtung gemessen.</summary>
    private (double Along, double Low, double High) Border(ReadOnlySpan<MotionSlice> slices, int at)
    {
        MotionRect a = slices[Math.Max(0, at - 1)].Target, b = slices[Math.Min(slices.Length - 1, at)].Target;
        return _side switch
        {
            MotionSide.Bottom => (at == slices.Length ? a.Bottom : b.Top, (a.Left + b.Left) / 2, (a.Right + b.Right) / 2),
            MotionSide.Top => (at == slices.Length ? a.Top : b.Bottom, (a.Left + b.Left) / 2, (a.Right + b.Right) / 2),
            MotionSide.Right => (at == slices.Length ? a.Right : b.Left, (a.Top + b.Top) / 2, (a.Bottom + b.Bottom) / 2),
            _ => (at == slices.Length ? a.Left : b.Right, (a.Top + b.Top) / 2, (a.Bottom + b.Bottom) / 2),
        };
    }

    private void Side(SpriteVisual visual, double from, double to, double edgeFrom, double edgeTo, int steps, bool low)
    {
        if (from > to) (from, to, edgeFrom, edgeTo) = (to, from, edgeTo, edgeFrom);
        float length = (float)(to - from), slope = length > 0.5f ? (float)((edgeTo - edgeFrom) / length) : 0;
        if (length <= 0.5f || Math.Abs(slope) > 40) { visual.Size = Vector2.Zero; return; }
        // Je schräger, desto höher die Stufen im Bild und desto breiter das Band.
        var inside = Inside + Math.Min(9, (float)Math.Abs(edgeTo - edgeFrom) / steps * 0.75f);
        float across = (float)edgeFrom - (low ? Reach : inside), wide = Reach + inside, along = (float)from;
        var upright = _side is MotionSide.Bottom or MotionSide.Top;
        visual.Offset = upright ? new Vector3(across - _left, along - _top, 0) : new Vector3(along - _left, across - _top, 0);
        visual.Size = upright ? new Vector2(wide, length) : new Vector2(length, wide);
        var skew = Matrix4x4.Identity;
        if (upright) skew.M21 = slope; else skew.M12 = slope;
        visual.TransformMatrix = skew;
    }
    private float _left, _top;

    private static void Put(SpriteVisual visual, float x, float y, float width, float height)
    {
        visual.Offset = new Vector3(x, y, 0);
        visual.Size = new Vector2(Math.Max(0, width), Math.Max(0, height));
    }

    public void End() => _root.Opacity = 0;

    public void Dispose()
    {
        _target.Root = null;
        _target.Dispose();
    }
}

using System.Windows.Interop;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;

namespace VortexUI.App;

/// <summary>Anbindung des Shaders Assets/Shaders/Glass.hlsl.</summary>
public class GlassEffect : ShaderEffect
{
    private static readonly PixelShader Code = Load("Glass");

    internal static PixelShader Load(string name)
    {
        var shader = new PixelShader { UriSource = new Uri($"pack://application:,,,/Assets/Shaders/{name}.ps") };
        shader.Freeze();
        return shader;
    }

    /// <summary>Ob Grafikkarte und Treiber den Shader ausführen. In Software-Darstellung fehlt ps_3_0.</summary>
    public static bool Supported => RenderCapability.Tier >> 16 >= 2 && RenderCapability.IsPixelShaderVersionSupported(3, 0) && RenderOptions.ProcessRenderMode != RenderMode.SoftwareOnly;

    private static DependencyProperty Constant<T>(string name, int register, T fallback) =>
        DependencyProperty.Register(name, typeof(T), typeof(GlassEffect), new UIPropertyMetadata(fallback, PixelShaderConstantCallback(register)));

    public static readonly DependencyProperty BackdropProperty = RegisterPixelShaderSamplerProperty("Backdrop", typeof(GlassEffect), 0);
    public static readonly DependencyProperty SizeProperty = Constant("Size", 0, new Size(1, 1));
    public static readonly DependencyProperty ShapeProperty = Constant("Shape", 1, new Point(18, 20));
    public static readonly DependencyProperty OpticsProperty = Constant("Optics", 2, new Point4D());
    public static readonly DependencyProperty TintProperty = Constant("Tint", 3, new Point4D());
    public static readonly DependencyProperty AccentProperty = Constant("Accent", 4, new Point4D());
    public static readonly DependencyProperty RimProperty = Constant("Rim", 5, new Point4D());
    public static readonly DependencyProperty SurfaceProperty = Constant("Surface", 6, new Point4D(0, 0, 0, 1));
    public static readonly DependencyProperty LightProperty = Constant("Light", 7, RestingLight);
    public static readonly DependencyProperty SweepProperty = Constant("Sweep", 8, -1.0);

    /// <summary>Licht kommt in Ruhe von links oben, knapp außerhalb der Fläche.</summary>
    public static Point RestingLight => new(0.12, -0.15);

    public GlassEffect() : this(Code) { }

    protected GlassEffect(PixelShader code)
    {
        PixelShader = code;
        foreach (var p in new[] { BackdropProperty, SizeProperty, ShapeProperty, OpticsProperty, TintProperty, AccentProperty, RimProperty, SurfaceProperty, LightProperty, SweepProperty }) UpdateShaderValue(p);
    }

    public static Point4D Vector(Color c, double w) => new(c.R / 255.0, c.G / 255.0, c.B / 255.0, w);
}

/// <summary>Glas der Taskleiste: dieselbe Quelle, zusätzlich mit Wölbung und der Linse hinter dem Symbol.</summary>
public sealed class BarGlassEffect : GlassEffect
{
    private static readonly PixelShader Code = Load("GlassBar");

    private static DependencyProperty Constant<T>(string name, int register, T fallback) =>
        DependencyProperty.Register(name, typeof(T), typeof(BarGlassEffect), new UIPropertyMetadata(fallback, PixelShaderConstantCallback(register)));

    public static readonly DependencyProperty AreaProperty = Constant("Area", 9, new Point4D(0, 0, 1, 1));
    public static readonly DependencyProperty BulgeProperty = Constant("Bulge", 10, new Point4D(0, 0, 1, 0));
    public static readonly DependencyProperty InwardProperty = Constant("Inward", 11, new Point(0, -1));
    public static readonly DependencyProperty TileProperty = Constant("Tile", 12, new Point4D(0, 0, 1, 1));
    public static readonly DependencyProperty LookProperty = Constant("Look", 13, new Point4D(12, 0, 0, 5));
    public static readonly DependencyProperty NeonProperty = Constant("Neon", 14, new Point4D());
    public static readonly DependencyProperty BeamProperty = Constant("Beam", 15, new Point(0, -1));

    public BarGlassEffect() : base(Code)
    {
        foreach (var p in new[] { AreaProperty, BulgeProperty, InwardProperty, TileProperty, LookProperty, NeonProperty, BeamProperty }) UpdateShaderValue(p);
    }
}

/// <summary>Bildkorrektur für Videos, Gegenstück zu <see cref="ImageAdjuster"/>.</summary>
public sealed class AdjustEffect : ShaderEffect
{
    private static readonly PixelShader Code = GlassEffect.Load("Adjust");
    public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty("Input", typeof(AdjustEffect), 0);
    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register("Tone", typeof(Point4D), typeof(AdjustEffect), new UIPropertyMetadata(new Point4D(), PixelShaderConstantCallback(0)));
    public static readonly DependencyProperty TintProperty = DependencyProperty.Register("Tint", typeof(Point4D), typeof(AdjustEffect), new UIPropertyMetadata(new Point4D(), PixelShaderConstantCallback(1)));
    public static readonly DependencyProperty VignetteProperty = DependencyProperty.Register("Vignette", typeof(double), typeof(AdjustEffect), new UIPropertyMetadata(0.0, PixelShaderConstantCallback(2)));

    public AdjustEffect(ImageAdjust a)
    {
        PixelShader = Code;
        SetValue(ToneProperty, new Point4D(a.Brightness, a.Contrast, a.Saturation, a.Warmth));
        SetValue(TintProperty, GlassEffect.Vector(ThemeService.Parse(a.Tint, Colors.White), a.TintStrength * 0.8));
        SetValue(VignetteProperty, a.Vignette);
        foreach (var p in new[] { InputProperty, ToneProperty, TintProperty, VignetteProperty }) UpdateShaderValue(p);
    }
}
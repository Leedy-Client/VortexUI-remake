namespace VortexUI.App;

public enum BrandState { Live, Normal, Hover, Active }

/// <summary>Startfläche der Leiste. Form, Farben und Symbol kommen vollständig aus <see cref="BrandSettings"/>.</summary>
public sealed class BrandButton : Button, IMotionTile
{
    private static readonly ControlTemplate Bare = CreateTemplate();
    private readonly Border _hover, _active;
    private readonly ScaleTransform _scale = new(1, 1), _grow = new(1, 1);
    private readonly TranslateTransform _lift = new();
    private readonly bool _ownHover;
    private readonly BrandState _fixed;
    private bool _isOpen;

    /// <param name="state">Fester Zustand für die Vorschau in den Einstellungen.</param>
    public BrandButton(VortexHost host, double barSize, BrandState state = BrandState.Live)
    {
        var brand = host.Settings.Current.Taskbar.Brand;
        _fixed = state;
        _ownHover = brand.HoverColor.Length > 0;
        (Template, Focusable, Background) = (Bare, false, Brushes.Transparent);
        Width = Height = Math.Max(20, barSize - 10);
        var radius = new CornerRadius(Math.Min(brand.Radius, Width / 2));
        Border Surface(string color, string standard, bool visible)
        {
            var border = new Border { CornerRadius = radius, Opacity = visible ? 1 : 0 };
            if (color.Length > 0) border.Background = ThemeService.Solid(ThemeService.WithAlpha(ThemeService.Parse(color, host.Theme.Accent), (byte)Math.Round(brand.PlateOpacity * 255)));
            else border.SetResourceReference(Border.BackgroundProperty, standard);
            return border;
        }
        var plate = Surface(brand.PlateColor, "AccentSoftBrush", brand.Plate);
        _hover = Surface(brand.HoverColor, "HoverBrush", state == BrandState.Hover);
        _active = Surface(brand.ActiveColor, "PressedBrush", state == BrandState.Active);
        Content = new Grid
        {
            RenderTransform = new TransformGroup { Children = { _scale, _grow, _lift } }, RenderTransformOrigin = new Point(0.5, 0.5), Background = Brushes.Transparent,
            Children = { plate, _hover, _active, host.Brand.Element(brand, Math.Min(barSize * brand.Scale, Width)) },
        };
        System.Windows.Automation.AutomationProperties.SetName(this, "Startmenü");
        if (state != BrandState.Live) { IsHitTestVisible = false; return; }
        ToolTip = "VortexUI-Menü (Windows-Taste)";
        MouseEnter += (_, _) => Update();
        MouseLeave += (_, _) => Update();
    }

    /// <summary>Solange das Startmenü offen ist, bleibt die Aktivierungsfarbe sichtbar.</summary>
    public bool IsOpen { get => _isOpen; set { if (_isOpen == value) return; _isOpen = value; Update(); } }

    public FrameworkElement Element => this;

    /// <summary>Die Startfläche bewegt sich verhaltener als Programmsymbole, sie ist meist schon größer.</summary>
    public void Follow(double scale, Vector offset)
    {
        _grow.ScaleX = _grow.ScaleY = 1 + (scale - 1) * 0.6;
        (_lift.X, _lift.Y) = (offset.X * 0.6, offset.Y * 0.6);
    }

    private void Update()
    {
        if (_fixed != BrandState.Live) return;
        // Ohne eigene Farbe übernimmt die Glaslinse der Leiste die Hervorhebung.
        var hover = IsMouseOver && (_ownHover || !BarMotionDriver.Active);
        var active = IsPressed || _isOpen;
        Anim.To(_active, OpacityProperty, active ? 1 : 0, active ? 90 : 200);
        Anim.To(_hover, OpacityProperty, hover && !active ? 1 : 0, hover ? 120 : 220);
        Anim.To(_scale, ScaleTransform.ScaleXProperty, IsPressed ? 0.94 : 1, IsPressed ? 70 : 160);
        Anim.To(_scale, ScaleTransform.ScaleYProperty, IsPressed ? 0.94 : 1, IsPressed ? 70 : 160);
    }

    protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e) { base.OnIsPressedChanged(e); Update(); }

    private static ControlTemplate CreateTemplate()
    {
        var template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        template.Seal();
        return template;
    }
}
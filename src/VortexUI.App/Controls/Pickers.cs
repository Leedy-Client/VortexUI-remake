using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace VortexUI.App;

/// <summary>Farbfeld mit Auswahl: Farbfläche, Farbton, Palette und Hex-Wert.</summary>
public sealed class ColorField : Button
{
    private readonly Border _swatch = new() { Width = 22, Height = 22, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1) };
    private readonly TextBlock _label = Ui.Text("", 12.5);
    private readonly string? _auto;
    private readonly Action<string> _set;
    private string _value;

    /// <param name="auto">Name für "keine eigene Farbe", z. B. "Automatisch". Null, wenn immer eine Farbe nötig ist.</param>
    public ColorField(string value, Action<string> set, string? auto = null)
    {
        (_value, _set, _auto) = (value, set, auto);
        this.Res(StyleProperty, "CardButton");
        HorizontalContentAlignment = HorizontalAlignment.Left;
        Padding = new Thickness(8, 6, 12, 6);
        _swatch.Res(Border.BorderBrushProperty, "StrokeBrush");
        _label.Margin = new Thickness(10, 0, 0, 0);
        Content = Ui.Row(0, _swatch, _label);
        Update();
        Click += (_, _) => Open();
    }

    private void Update()
    {
        _swatch.Background = _value.Length > 0 ? ThemeService.Solid(ThemeService.Parse(_value, Colors.White))
            : _auto switch { "Ohne" => Brushes.Transparent, "Automatisch" => new LinearGradientBrush([new(Colors.White, 0.5), new(Color.FromRgb(0x15, 0x10, 0x1F), 0.5)], 45), _ => (Brush)Application.Current.FindResource("AccentGradient") };
        _label.Text = _value.Length > 0 ? _value : _auto ?? "";
    }

    private void Choose(string value) { if (value == _value) return; _value = value; Update(); _set(value); }

    private void Open()
    {
        var color = ThemeService.Parse(_value, VortexHost.Current.Theme.Accent);
        var (h, s, v) = ToHsv(color);
        var hex = new TextBox { Text = Hex(color), Width = 104 };
        var plane = new Plane(260, 150);
        var strip = new Strip(260, 16);
        void Show() { plane.Set(h, s, v); strip.Set(h); }
        void Apply() { Show(); hex.Text = Hex(FromHsv(h, s, v)); Choose(hex.Text); }
        plane.Picked += (x, y) => { (s, v) = (x, 1 - y); Apply(); };
        strip.Picked += x => { h = x * 360; if (s < 0.05) s = 0.7; if (v < 0.1) v = 0.9; Apply(); };
        var palette = new WrapPanel { Width = 260 };
        Popup popup = null!;
        foreach (var item in Form.Palette.Append("#FFFFFF").Append("#15101F"))
        {
            var dot = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 6, 6), Background = ThemeService.Solid(ThemeService.Parse(item, Colors.White)), Cursor = Cursors.Hand, ToolTip = item, BorderThickness = new Thickness(1) }.Res(Border.BorderBrushProperty, "StrokeBrush");
            dot.MouseLeftButtonUp += (_, _) => { (h, s, v) = ToHsv(ThemeService.Parse(item, Colors.White)); Apply(); };
            palette.Children.Add(dot);
        }
        hex.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            var text = hex.Text.Trim().TrimStart('#');
            if (text.Length != 6 || !text.All(Uri.IsHexDigit)) return;
            (h, s, v) = ToHsv(ThemeService.Parse("#" + text, Colors.White));
            Apply();
        };
        var bottom = Ui.Row(8, hex);
        if (_auto is not null) bottom.Children.Add(Ui.Button(_auto, () => { Choose(""); popup.IsOpen = false; }).With(b => b.Margin = new Thickness(8, 0, 0, 0)));
        Show();
        popup = Popups.Create(this, Ui.Column(10, plane, strip, palette, bottom));
        popup.IsOpen = true;
    }

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static (double H, double S, double V) ToHsv(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b));
        var h = d == 0 ? 0 : max == r ? 60 * (((g - b) / d + 6) % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
        return (h, max == 0 ? 0 : d / max, max);
    }

    private static Color FromHsv(double h, double s, double v)
    {
        double F(double n) { var k = (n + h / 60) % 6; return v - v * s * Math.Max(0, Math.Min(Math.Min(k, 4 - k), 1)); }
        return Color.FromRgb((byte)Math.Round(F(5) * 255), (byte)Math.Round(F(3) * 255), (byte)Math.Round(F(1) * 255));
    }

    /// <summary>Fläche, in der man mit gedrückter Maus wählt.</summary>
    private abstract class Pad : FrameworkElement
    {
        protected Pad(double width, double height) { (Width, Height, Cursor) = (width, height, Cursors.Cross); }
        protected abstract void Pick(double x, double y);
        private void Take(MouseEventArgs e) { var p = e.GetPosition(this); Pick(Math.Clamp(p.X / Width, 0, 1), Math.Clamp(p.Y / Height, 0, 1)); }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { e.Handled = true; CaptureMouse(); Take(e); }
        protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) Take(e); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();
    }

    private sealed class Plane(double w, double h) : Pad(w, h)
    {
        private double _h, _s, _v;
        public event Action<double, double>? Picked;
        public void Set(double hue, double s, double v) { (_h, _s, _v) = (hue, s, v); InvalidateVisual(); }
        protected override void Pick(double x, double y) => Picked?.Invoke(x, y);
        protected override void OnRender(DrawingContext dc)
        {
            var area = new Rect(0, 0, Width, Height);
            dc.DrawRoundedRectangle(new LinearGradientBrush(Colors.White, FromHsv(_h, 1, 1), 0), null, area, 9, 9);
            dc.DrawRoundedRectangle(new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90), null, area, 9, 9);
            var p = new Point(_s * Width, (1 - _v) * Height);
            dc.DrawEllipse(null, new Pen(Brushes.Black, 3), p, 7, 7);
            dc.DrawEllipse(null, new Pen(Brushes.White, 1.8), p, 7, 7);
        }
    }

    private sealed class Strip(double w, double h) : Pad(w, h)
    {
        private double _h;
        public event Action<double>? Picked;
        public void Set(double hue) { _h = hue; InvalidateVisual(); }
        protected override void Pick(double x, double y) => Picked?.Invoke(Math.Min(x, 0.9999));
        protected override void OnRender(DrawingContext dc)
        {
            var stops = new GradientStopCollection(Enumerable.Range(0, 7).Select(i => new GradientStop(FromHsv(i * 60 % 360, 1, 1), i / 6.0)));
            dc.DrawRoundedRectangle(new LinearGradientBrush(stops, 0), null, new Rect(0, 0, Width, Height), Height / 2, Height / 2);
            dc.DrawEllipse(ThemeService.Solid(FromHsv(_h, 1, 1)), new Pen(Brushes.White, 2.4), new Point(_h / 360 * Width, Height / 2), Height / 2 + 1, Height / 2 + 1);
        }
    }
}

public static class Popups
{
    public static Popup Create(UIElement owner, UIElement content)
    {
        var panel = new Border { Child = content, Padding = new Thickness(14), BorderThickness = new Thickness(1), Margin = new Thickness(8) }
            .Res(Border.BackgroundProperty, "PopupBrush").Res(Border.BorderBrushProperty, "StrokeBrush").Res(Border.CornerRadiusProperty, "ItemRadius");
        var popup = new Popup { PlacementTarget = owner, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, Child = panel };
        panel.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { popup.IsOpen = false; e.Handled = true; } };
        return popup;
    }
}

/// <summary>Auswahl eines Symbols aus der Windows-Symbolschrift.</summary>
public sealed class GlyphField : Button
{
    private static readonly string Glyphs =
        "\uE734\uE735\uEB51\uEB52\uE774\uE71B\uE8A7\uE80F\uE8B7\uE8A5\uE8B9\uE714\uE8D6\uE768\uE769\uE893\uE892\uE767\uE720\uE7F6\uE7FC\uE8F1\uE753\uE706\uE708\uE787\uE823\uE916\uE8F2\uE8BD\uE715\uE717\uE77B\uE716\uE713\uE90F\uE721\uE710\uE73E\uE711\uE74D\uE70F\uE70B\uE73A\uE7C3\uE896\uE898\uE72D\uE72C\uE7E8\uE72E\uE785\uE945\uE9CA\uE9D9\uE950\uE977\uE7F4\uE968\uE701\uE702\uE707\uE81E\uE909\uE8C7\uE719\uE8EC\uE7BE\uE7ED\uE943\uE756\uE8D2\uE790\uE91B\uE722\uE8D4\uE8E1\uE76E\uEB9F\uE95E";

    public GlyphField(string value, Action<string> set, bool optional)
    {
        this.Res(StyleProperty, "CardButton");
        Padding = new Thickness(12, 6, 12, 6);
        HorizontalContentAlignment = HorizontalAlignment.Left;
        void Update() => Content = value.Length > 0 ? Ui.Row(10, Ui.Glyph(value, 16), Ui.Text("Ändern", 12.5)) : Ui.Text("Symbol wählen", 12.5);
        Update();
        Click += (_, _) =>
        {
            var grid = new WrapPanel { Width = 304 };
            System.Windows.Controls.Primitives.Popup popup = null!;
            void Choose(string glyph) { value = glyph; Update(); set(glyph); popup.IsOpen = false; }
            foreach (var glyph in Glyphs) grid.Children.Add(Ui.Icon(glyph.ToString(), () => Choose(glyph.ToString()), $"Symbol {(int)glyph:X4}", 16, 38));
            var scroll = Ui.Scroll(grid);
            scroll.MaxHeight = 280;
            var body = Ui.Column(8, scroll);
            if (optional) body.Children.Add(Ui.Button("Kein Symbol", () => Choose("")).With(b => b.Margin = new Thickness(0, 8, 0, 0)));
            popup = Popups.Create(this, body);
            popup.IsOpen = true;
        };
    }
}

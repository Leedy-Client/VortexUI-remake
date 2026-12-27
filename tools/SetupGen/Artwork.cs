namespace VortexUI.SetupGen;

/// <summary>Das Bild der Installationsfenster: links die Mondnacht, rechts eine ruhige Fläche für Text.</summary>
internal static class Artwork
{
    private const int W = 1120, H = 624, Split = 448;

    public static void Save(string assets, string target)
    {
        var night = Load(Path.Combine(assets, "Wallpapers", "mondnacht.jpg"));
        var logo = BitmapDecoder.Create(new Uri(Path.Combine(assets, "vortex.ico")), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.OrderByDescending(f => f.PixelWidth).First();
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Gradient(new Point(0, 0), new Point(1, 1), ("#1B1038", 0), ("#120A28", 0.55), ("#1E0F3D", 1)), null, new Rect(0, 0, W, H));
            dc.DrawEllipse(Glow("#8B3DFF", 0.30), null, new Point(W - 40, 20), 420, 300);
            dc.DrawEllipse(Glow("#E05CC8", 0.14), null, new Point(Split + 120, H + 40), 420, 220);

            // Ausschnitt mit Mond und Fuji, auf die Höhe des Bildes gebracht.
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, Split, H)));
            var scale = (double)H / night.PixelHeight;
            dc.DrawImage(night, new Rect(Split / 2.0 - night.PixelWidth * scale * 0.56, 0, night.PixelWidth * scale, H));
            dc.DrawRectangle(Gradient(new Point(0, 0), new Point(0, 1), ("#00120A28", 0.55), ("#99120A28", 1)), null, new Rect(0, 0, Split, H));
            dc.Pop();
            dc.DrawRectangle(Gradient(new Point(0, 0), new Point(0, 1), ("#20B98CFF", 0), ("#E0C79BFF", 0.45), ("#20E05CC8", 1)), null, new Rect(Split - 1, 0, 2, H));

            dc.DrawEllipse(Glow("#A04DFF", 0.55), null, new Point(536, 84), 96, 90);
            dc.DrawImage(logo, new Rect(492, 40, 88, 88));
        }
        var render = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
        render.Render(visual);
        using var stream = File.Create(target);
        new JpegBitmapEncoder { QualityLevel = 94, Frames = { BitmapFrame.Create(render) } }.Save(stream);
    }

    private static BitmapImage Load(string path)
    {
        var image = new BitmapImage();
        image.BeginInit(); image.UriSource = new Uri(path); image.CacheOption = BitmapCacheOption.OnLoad; image.EndInit();
        return image;
    }

    private static Color Hex(string value) => (Color)ColorConverter.ConvertFromString(value);
    private static LinearGradientBrush Gradient(Point from, Point to, params (string Color, double At)[] stops) =>
        new([.. stops.Select(s => new GradientStop(Hex(s.Color), s.At))], from, to);
    private static RadialGradientBrush Glow(string color, double strength)
    {
        var c = Hex(color);
        return new RadialGradientBrush(Color.FromArgb((byte)(strength * 255), c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B));
    }
}

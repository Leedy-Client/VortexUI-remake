namespace VortexUI.App;

public sealed partial class SettingsPages
{
    /// <summary>Eine Materialprobe: echtes Glas über dem aktuellen Hintergrund.</summary>
    private Button MaterialTile(GlassMaterial id, string name, string description, bool selected, Action choose)
    {
        var picture = new Border().Res(Border.CornerRadiusProperty, "SmallRadius");
        var glass = new GlassPanel { Material = GlassMaterials.Create(id), ShowShadow = true, Radius = 16, Margin = new Thickness(26, 18, 26, 18) };
        var area = new Grid { Height = 116, ClipToBounds = true, Children = { picture, glass } };
        WallpaperFrame? frame = null;
        void Place()
        {
            if (frame is null || area.ActualWidth < 60) return;
            glass.SetBackdrop(frame, new Rect(0, -20, area.ActualWidth, area.ActualWidth * 0.5625), new Point(26, 18));
        }
        async void Load()
        {
            frame = await host.Wallpaper.GetAsync(host.Desktop.Windows.FirstOrDefault()?.Monitor ?? Monitors.GetAll().First());
            if (frame is null) return;
            picture.Background = new ImageBrush(frame.Image) { Stretch = Stretch.Fill, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, -20, Math.Max(60, area.ActualWidth), Math.Max(60, area.ActualWidth) * 0.5625) };
            Place();
        }
        area.SizeChanged += (_, _) => Load();
        var button = Ui.Button(Ui.Column(1, area, new Border { Height = 7 }, Ui.Text(name, 13, weight: FontWeights.SemiBold), Ui.Text(description, 11, "TextFaintBrush")), choose, "CardButton", name);
        button.ToolTip = description;
        button.Padding = new Thickness(8);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.VerticalContentAlignment = VerticalAlignment.Top;
        if (selected) { button.BorderThickness = new Thickness(2); button.SetResourceReference(Control.BorderBrushProperty, "AccentBrightBrush"); }
        return button;
    }

    private UIElement Glass()
    {
        const SettingsSection section = SettingsSection.Theme;
        var form = new Form().Title("Liquid Glass", "Ein Material wählen und nach Geschmack verändern. Einzelne Widgets können davon abweichen (Rechtsklick > Konfigurieren).");
        form.Group("Material");
        var gallery = new TilePanel { MinTileWidth = 220, TileHeight = 178, Gap = 10 };
        foreach (var (id, name, description) in GlassMaterials.All)
            gallery.Children.Add(MaterialTile(id, name, description, S.Theme.Glass.Material == id, () =>
            {
                host.Settings.Update(section, s =>
                {
                    var next = GlassMaterials.Create(id);
                    (next.Quality, next.Animated) = (s.Theme.Glass.Quality, s.Theme.Glass.Animated);
                    (s.Theme.Glass, s.Theme.GlassOpacity) = (next, next.Tint);
                });
                window.Reload();
            }));
        form.Custom(gallery);

        void Slide(string label, string? hint, Func<GlassSettings, double> get, Action<GlassSettings, double> set) =>
            form.Slider(label, hint, 0, 1, 0.02, () => get(S.Theme.Glass), Set<double>(section, (s, v) => set(s.Theme.Glass, v)), Percent);
        form.Group("Fläche");
        form.Slider("Tönung", "Niedriger ist durchsichtiger", 0, 1, 0.02, () => S.Theme.GlassOpacity, Set<double>(section, (s, v) => s.Theme.GlassOpacity = s.Theme.Glass.Tint = v), Percent);
        form.Color("Glasfarbe", null, () => S.Theme.Glass.Color, Set<string>(section, (s, v) => s.Theme.Glass.Color = v));
        form.Toggle("Hintergrund weichzeichnen", null, () => S.Theme.Blur, Set<bool>(section, (s, v) => s.Theme.Blur = v));
        Slide("Stärke der Unschärfe", null, g => g.Blur, (g, v) => g.Blur = v);
        Slide("Satinierung", "Feine Körnung wie bei Milchglas", g => g.Frost, (g, v) => g.Frost = v);
        Slide("Farbkraft", "Wie kräftig der Hintergrund durchscheint", g => g.Saturation, (g, v) => g.Saturation = v);
        form.Group("Licht");
        Slide("Lichtbrechung", "Verzerrt den Hintergrund am gewölbten Rand", g => g.Refraction, (g, v) => g.Refraction = v);
        Slide("Farbsäume", "Zerlegt Licht am Rand in seine Farben", g => g.Dispersion, (g, v) => g.Dispersion = v);
        Slide("Reflexionen", null, g => g.Reflection, (g, v) => g.Reflection = v);
        Slide("Lichtkante", null, g => g.Edge, (g, v) => g.Edge = v);
        Slide("Glanz", null, g => g.Gloss, (g, v) => g.Gloss = v);
        form.Group("Form");
        Slide("Materialdicke", null, g => g.Depth, (g, v) => g.Depth = v);
        Slide("Schatten", null, g => g.Shadow, (g, v) => g.Shadow = v);
        form.Slider("Eckenradius", null, 0, 32, 1, () => S.Theme.CornerRadius, Set<double>(section, (s, v) => s.Theme.CornerRadius = v), Pixels);
        form.Slider("Leuchten", null, 0, 1, 0.05, () => S.Theme.Glow, Set<double>(section, (s, v) => s.Theme.Glow = v), Percent);
        form.Group("Bewegung und Leistung");
        form.Toggle("Lebendiges Licht", "Der Glanz folgt der Maus", () => S.Theme.Glass.Animated, Set<bool>(section, (s, v) => s.Theme.Glass.Animated = v));
        form.Segments("Darstellung", GlassEffect.Supported ? "Auto: reduziert sich im Akkubetrieb. Reduziert: ohne Lichtbrechung, für schwächere Grafikchips." : "Diese Grafikkarte unterstützt die volle Darstellung nicht.",
            [(GlassQuality.Auto, "Auto"), (GlassQuality.Full, "Voll"), (GlassQuality.Reduced, "Reduziert")], () => S.Theme.Glass.Quality, Set<GlassQuality>(section, (s, v) => s.Theme.Glass.Quality = v));
        form.Button("Regler zurücksetzen", null, $"{GlassMaterials.Name(S.Theme.Glass.Material)} wiederherstellen", () =>
        {
            host.Settings.Update(section, s => { var g = GlassMaterials.Create(s.Theme.Glass.Material); g.Quality = s.Theme.Glass.Quality; (s.Theme.Glass, s.Theme.GlassOpacity) = (g, g.Tint); });
            form.Refresh();
        });
        form.Group("Automatische Anpassung");
        AdaptiveOptions(form);
        return form.Root;
    }
}
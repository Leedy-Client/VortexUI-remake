using Microsoft.Win32;

namespace VortexUI.App;

public sealed partial class SettingsPages
{
    private BrandSettings Brand => S.Taskbar.Brand;

    private void ChangeBrand(Action<BrandSettings> change) => host.Settings.Update(SettingsSection.Taskbar, s => change(s.Taskbar.Brand));

    /// <summary>Zeigt die Startfläche in allen drei Zuständen auf echtem Glas. Dieselbe Klasse wie in der Leiste, also genau das spätere Aussehen.</summary>
    private UIElement BrandPreview()
    {
        var picture = new Border().Res(Border.CornerRadiusProperty, "SmallRadius");
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var glass = new GlassPanel { ShowShadow = true, Margin = new Thickness(24, 0, 24, 0), VerticalAlignment = VerticalAlignment.Center, Child = row };
        var labels = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 2) };
        var area = new Grid { Height = 128, ClipToBounds = true, Children = { picture, glass } };
        WallpaperFrame? frame = null;
        void Build(SettingsSection section = SettingsSection.Taskbar)
        {
            if ((section & (SettingsSection.Taskbar | SettingsSection.Theme)) == 0) return;
            row.Children.Clear();
            labels.Children.Clear();
            var bar = S.Taskbar;
            const double cell = 132;
            foreach (var (state, name) in new[] { (BrandState.Normal, "Normal"), (BrandState.Hover, "Maus darüber"), (BrandState.Active, "Menü offen") })
            {
                row.Children.Add(new Border { Width = cell, Child = new BrandButton(host, bar.Size, state) { HorizontalAlignment = HorizontalAlignment.Center } });
                labels.Children.Add(new Border { Width = cell, Child = Ui.Text(name, 11.5, "TextDimBrush").With(t => t.HorizontalAlignment = HorizontalAlignment.Center) });
            }
            glass.Height = bar.Size;
            glass.Radius = Math.Min(S.Theme.CornerRadius, bar.Size / 2);
            glass.Tint = Math.Max(0.2, bar.Opacity);
            Place();
        }
        void Place()
        {
            if (frame is null || area.ActualWidth < 60) return;
            glass.SetBackdrop(frame, new Rect(0, -60, area.ActualWidth, area.ActualWidth * 0.5625), new Point(24, (area.Height - glass.Height) / 2));
        }
        async void Load()
        {
            frame = await host.Wallpaper.GetAsync(host.Desktop.Windows.FirstOrDefault()?.Monitor ?? Monitors.GetAll().First());
            if (frame is null) return;
            picture.Background = new ImageBrush(frame.Image) { Stretch = Stretch.Fill, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, -60, Math.Max(60, area.ActualWidth), Math.Max(60, area.ActualWidth) * 0.5625) };
            Place();
        }
        area.SizeChanged += (_, _) => Load();
        area.Loaded += (_, _) => host.Settings.Changed += Build;
        area.Unloaded += (_, _) => host.Settings.Changed -= Build;
        Build();
        return Ui.Column(0, area, labels);
    }

    private Button BrandTile(string id, string name, bool own)
    {
        var selected = Brand.Icon == id;
        var look = new BrandSettings { Icon = id, Color = Brand.Color, Glow = false };
        var content = Ui.Column(8, host.Brand.Element(look, 38).With(e => e.HorizontalAlignment = HorizontalAlignment.Center), Ui.Text(name, 11.5, selected ? "TextBrush" : "TextDimBrush").With(t => t.HorizontalAlignment = HorizontalAlignment.Center));
        var tile = Ui.Button(content, () => { ChangeBrand(b => b.Icon = id); window.Reload(); }, "CardButton", name);
        tile.Padding = new Thickness(6, 10, 6, 8);
        if (selected) { tile.BorderThickness = new Thickness(2); tile.SetResourceReference(Control.BorderBrushProperty, "AccentBrightBrush"); }
        if (!own) return tile;
        tile.ToolTip = "Rechtsklick zum Entfernen";
        tile.ContextMenu = new ContextMenu { Items = { Ui.MenuItem("Symbol entfernen", "\uE74D", () =>
        {
            host.Brand.Delete(new BrandIcon(id, name, id[BrandSettings.OwnPrefix.Length..], true));
            if (Brand.Icon == id) ChangeBrand(b => b.Icon = "vortex");
            window.Reload();
        }) } };
        return tile;
    }

    private void ImportBrandIcon()
    {
        var dialog = new OpenFileDialog { Title = "Symbol auswählen", Filter = "Symbole|" + string.Join(';', BrandService.Extensions.Select(e => "*" + e)) };
        if (dialog.ShowDialog(window) != true) return;
        var (id, message) = host.Brand.Import(dialog.FileName);
        if (id is not null) { ChangeBrand(b => (b.Icon, b.Color) = (id, "")); window.Reload(); }
        if (message.Length > 0) VxDialog.Info(id is null ? "Symbol nicht übernommen" : "Symbol übernommen", message);
    }

    private UIElement Branding()
    {
        var form = new Form().Title("Taskbar Icon & Branding", "Das Symbol, das in der Taskleiste das Startmenü öffnet. Änderungen erscheinen sofort.");
        form.Group("Vorschau").Custom(BrandPreview(), 8);

        form.Group("Symbol");
        var gallery = new TilePanel { MinTileWidth = 108, TileHeight = 88, Gap = 8 };
        foreach (var icon in host.Brand.Catalog) gallery.Children.Add(BrandTile(icon.Id, icon.Name, false));
        foreach (var icon in host.Brand.Own) gallery.Children.Add(BrandTile(icon.Id, icon.Name, true));
        form.Custom(gallery);
        form.Button("Eigenes Symbol", "SVG, PNG, ICO, JPG oder WEBP. Die Datei wird kopiert, das Original kannst du danach löschen.", "Importieren …", ImportBrandIcon);

        form.Group("Größe und Farbe");
        form.Slider("Größe", "Im Verhältnis zur Höhe der Leiste", 0.25, 0.85, 0.01, () => Brand.Scale, v => ChangeBrand(b => b.Scale = v), Percent);
        var mode = Brand.Color.Length == 0 ? "" : Brand.Color == BrandSettings.Accent ? BrandSettings.Accent : "eigene";
        form.Segments("Farbe des Symbols", "Original behält die Farben der Grafik, sonst wird sie einfarbig", [("", "Original"), (BrandSettings.Accent, "Akzentfarbe"), ("eigene", "Eigene")], () => mode, v =>
        {
            ChangeBrand(b => b.Color = v == "eigene" ? "#F5F2FF" : v);
            window.Reload();
        });
        if (mode == "eigene") form.Row("Eigene Symbolfarbe", null, new ColorField(Brand.Color, v => ChangeBrand(b => b.Color = v)));
        form.Toggle("Leuchten", "Weicher Schein um das Symbol", () => Brand.Glow, v => ChangeBrand(b => b.Glow = v));

        form.Group("Fläche hinter dem Symbol");
        form.Toggle("Hintergrund anzeigen", "Aus: Eine Fläche erscheint nur beim Überfahren und Öffnen", () => Brand.Plate, v => ChangeBrand(b => b.Plate = v));
        form.Row("Hintergrundfarbe", null, new ColorField(Brand.PlateColor, v => ChangeBrand(b => b.PlateColor = v), "Wie Design"));
        form.Row("Hover-Farbe", "Wenn die Maus darüber liegt", new ColorField(Brand.HoverColor, v => ChangeBrand(b => b.HoverColor = v), "Wie Design"));
        form.Row("Aktivierungsfarbe", "Beim Klicken und solange das Startmenü offen ist", new ColorField(Brand.ActiveColor, v => ChangeBrand(b => b.ActiveColor = v), "Wie Design"));
        form.Slider("Deckkraft eigener Farben", null, 0.05, 1, 0.05, () => Brand.PlateOpacity, v => ChangeBrand(b => b.PlateOpacity = v), Percent);
        form.Slider("Rundung", "0 ist eckig, der höchste Wert ergibt einen Kreis", 0, 40, 1, () => Brand.Radius, v => ChangeBrand(b => b.Radius = v), Pixels);

        form.Group("Abstände");
        form.Slider("Zum Rand der Leiste", null, 0, 40, 1, () => Brand.Before, v => ChangeBrand(b => b.Before = v), Pixels);
        form.Slider("Zu den Programmen", null, 0, 40, 1, () => Brand.After, v => ChangeBrand(b => b.After = v), Pixels);

        form.Group("Weiteres");
        form.Toggle("Auch im Startmenü zeigen", "Ersetzt dort das V neben dem Namen", () => Brand.InStartMenu, v => ChangeBrand(b => b.InStartMenu = v));
        form.Button("Zurücksetzen", "Stellt das VortexUI-Logo und alle Werte dieser Seite wieder her. Eigene Symbole bleiben in der Auswahl.", "Standard wiederherstellen", () =>
        {
            host.Settings.Update(SettingsSection.Taskbar, s => s.Taskbar.Brand = new BrandSettings());
            window.Reload();
        });
        return form.Root;
    }
}
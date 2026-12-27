using System.Globalization;
using System.Windows.Media.Effects;

namespace VortexUI.App;

public sealed partial class SettingsPages
{
    private const SettingsSection Apps = SettingsSection.Appearance;
    private string _appQuery = "";
    private bool _allApps;
    private AppItem? _app;

    /// <param name="Window">Ein offenes Fenster des Programms, falls es gerade läuft.</param>
    private sealed record AppItem(string Key, string Name, string? Exe, AppWindow? Window);

    private AppearanceSettings Looks => S.Appearance;

    /// <summary>Beim Wechsel über die Seitenleiste beginnt die Seite wieder mit der Programmliste.</summary>
    public void LeaveApp() => _app = null;
    public bool ShowsAppList => _app is null;

    private UIElement AppDesigns() => _app is null ? AppList() : AppDetail(_app);

    // ---------------------------------------------------------------- Programmliste

    private static IReadOnlyList<AppWindow> OpenWindows() => VortexHost.Current.Windows?.Windows ?? WindowTracker.Snapshot();

    private AppItem ItemFor(AppWindow window)
    {
        if (Looks.Profiles.Find(p => AppCatalog.Matches(p.Key, window)) is { } profile) return new AppItem(profile.Key, profile.Name, window.ExePath, window);
        if (AppCatalog.FindFor(window) is { } entry) return new AppItem(entry.Id, entry.Name, window.ExePath, window);
        return new AppItem(window.ExePath ?? window.AppId ?? "", window.ExePath is { } exe ? System.IO.Path.GetFileNameWithoutExtension(exe) : window.Title, window.ExePath, window);
    }

    private static readonly string[] WindowsApps =
        ["windows.immersivecontrolpanel_", "Microsoft.Windows.Explorer", "Microsoft.WindowsCalculator_", "Microsoft.WindowsNotepad_", "Microsoft.Paint_", "Microsoft.WindowsTerminal_", "Microsoft.Windows.Photos_", "Microsoft.ScreenSketch_", "Microsoft.WindowsAlarms_"];

    private UIElement AppList()
    {
        var form = new Form().Title("VortexUI App Appearance Engine", "Gib anderen Programmen ein eigenes Aussehen: Glas, Durchsicht, Rahmen, Schatten. Verändert wird nur, was hier ein Design hat, und nur solange VortexUI läuft.");
        form.Group();
        form.Toggle("App-Designs anwenden", host.Appearance.CanRun ? "Aus: Alle Fenster bekommen sofort ihr Original zurück" : "Wirkt, sobald VortexUI aktiv ist", () => Looks.Enabled, v => { host.Settings.Update(Apps, s => s.Appearance.Enabled = v); window.Reload(); });

        var box = new TextBox { Text = _appQuery, MinWidth = 260, Padding = new Thickness(36, 8, 10, 8) };
        System.Windows.Automation.AutomationProperties.SetName(box, "Programm suchen");
        var search = Ui.WithHint(box, "Programm suchen");
        search.Children.OfType<TextBlock>().First().Margin = new Thickness(39, 0, 8, 0);
        var lens = Ui.Glyph("\uE721", 14, "TextFaintBrush");
        (lens.HorizontalAlignment, lens.Margin, lens.IsHitTestVisible) = (HorizontalAlignment.Left, new Thickness(13, 0, 0, 0), false);
        search.Children.Add(lens);
        var results = new StackPanel();
        var chips = Segments([(false, "Übersicht"), (true, "Alle Programme")], _allApps, v => { _allApps = v; Fill(); });
        chips.Margin = new Thickness(10, 0, 0, 0);
        var bar = Ui.Columns((Ui.Star, search), (Ui.Auto, chips));
        bar.Margin = new Thickness(0, 18, 0, 0);

        void Section(string name, IEnumerable<AppItem> items)
        {
            var list = items.ToList();
            if (list.Count == 0) return;
            results.Children.Add(Ui.Text(name, 13, "TextDimBrush", FontWeights.SemiBold).With(t => t.Margin = new Thickness(2, 20, 0, 8)));
            var tiles = new TilePanel { MinTileWidth = 250, TileHeight = 70, Gap = 8 };
            foreach (var item in list) tiles.Children.Add(AppCard(item));
            results.Children.Add(tiles);
        }
        void Fill()
        {
            results.Children.Clear();
            var open = OpenWindows().Where(w => !w.Title.StartsWith("VortexUI", StringComparison.Ordinal) || AppSupport.Blocked(w.ExePath) is null).Select(ItemFor).Where(i => i.Key.Length > 0).DistinctBy(i => i.Key.ToLowerInvariant()).ToList();
            AppWindow? Running(string key) => open.Find(o => o.Key.Equals(key, StringComparison.OrdinalIgnoreCase))?.Window;
            AppItem Entry(AppEntry a) => new(a.Id, a.Name, a.TargetPath, Running(a.Id));
            bool Hit(string name) => CultureInfo.InvariantCulture.CompareInfo.IndexOf(name, _appQuery.Trim(), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
            if (_allApps || _appQuery.Trim().Length > 0)
            {
                const int most = 60;
                var found = open.Concat(AppCatalog.Apps.Select(Entry)).Where(i => Hit(i.Name)).DistinctBy(i => i.Key.ToLowerInvariant()).OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                Section(found.Count == 1 ? "Ein Programm" : $"{found.Count} Programme", found.Take(most));
                if (found.Count > most) results.Children.Add(Ui.Text($"Gezeigt werden die ersten {most}. Die Suche grenzt weiter ein.", 12.5, "TextFaintBrush").With(t => t.Margin = new Thickness(2, 12, 0, 0)));
                if (found.Count == 0) results.Children.Add(Ui.Text($"Kein Programm passt zu „{_appQuery.Trim()}“.", 13.5, "TextDimBrush").With(t => (t.Margin, t.HorizontalAlignment) = (new Thickness(0, 40, 0, 0), HorizontalAlignment.Center)));
                return;
            }
            var styled = Looks.Profiles.Select(p => new AppItem(p.Key, p.Name, Running(p.Key)?.ExePath ?? AppCatalog.FindById(p.Key)?.TargetPath, Running(p.Key))).ToList();
            bool HasLook(AppItem i) => styled.Any(s => s.Key.Equals(i.Key, StringComparison.OrdinalIgnoreCase));
            Section("Mit eigenem Design", styled.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase));
            Section("Gerade geöffnet", open.Where(i => !HasLook(i)).OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase));
            Section("Windows-Apps", WindowsApps.Select(id => AppCatalog.Apps.FirstOrDefault(a => a.Id.StartsWith(id, StringComparison.OrdinalIgnoreCase))).OfType<AppEntry>().Select(Entry).Where(i => i.Window is null && !HasLook(i)));
        }
        box.TextChanged += (_, _) => { _appQuery = box.Text; Fill(); };
        Fill();
        void Updated() => host.Ui(() => { if (results.IsLoaded) Fill(); });
        results.Loaded += (_, _) => { AppCatalog.Updated += Updated; _ = AppCatalog.RefreshAsync(TimeSpan.FromMinutes(10)); };
        results.Unloaded += (_, _) => AppCatalog.Updated -= Updated;
        form.Root.Children.Add(bar);
        form.Root.Children.Add(results);
        return form.Root;
    }

    private static (string Glyph, string Brush) Sign(SupportLevel level) => level switch
    {
        SupportLevel.Yes => ("\uE73E", "AccentBrightBrush"), SupportLevel.Partly => ("\uE946", "TextDimBrush"), _ => ("\uE711", "TextFaintBrush"),
    };

    private AppTraits? TraitsOf(AppItem item) =>
        item.Window is { } w && (!Native.IsIconic(w.Handle) || AppSupport.IsTypical(Native.ClassName(w.Handle))) ? host.Appearance.TraitsOf(w) : Looks.Find(item.Key)?.Seen ?? AppSupport.Expected(item.Key);

    private static string? BlockReason(AppItem item) =>
        AppSupport.Blocked(item.Window?.ExePath ?? item.Exe, item.Window is { } w ? Native.ClassName(w.Handle) : null, item.Key.StartsWith("steam://", StringComparison.OrdinalIgnoreCase));

    private Image AppIcon(AppItem item, double size)
    {
        var image = new Image { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        IconService.Assign(image, host.Icons.ForAppAsync(item.Key, null, item.Window));
        return image;
    }

    private Button AppCard(AppItem item)
    {
        var profile = Looks.Find(item.Key);
        var blocked = BlockReason(item);
        var (level, support) = blocked is null ? AppSupport.Summary(TraitsOf(item)) : (SupportLevel.No, blocked);
        var hint = Ui.Text(profile is null ? support : (profile.Enabled ? AppDesignPresets.NameOf(profile.Design) : "Design ausgeschaltet") + " · " + support, 11.5, "TextFaintBrush");
        var text = Ui.Column(2, Ui.Text(item.Name, 13.5, weight: FontWeights.SemiBold), hint);
        (text.VerticalAlignment, text.Margin) = (VerticalAlignment.Center, new Thickness(13, 0, 8, 0));
        FrameworkElement mark = profile is { Enabled: true }
            ? new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(6), Background = ThemeService.Solid(ThemeService.Parse(profile.Design.Accent.Length > 0 ? profile.Design.Accent : "", host.Theme.Accent)) }
            : Ui.Glyph(blocked is null ? "\uE76C" : "\uE72E", 12, "TextFaintBrush");
        var card = Ui.Button(Ui.Columns((Ui.Auto, AppIcon(item, 32)), (Ui.Star, text), (Ui.Auto, mark)), () => { _app = item; window.Navigate("apps"); }, "CardButton", item.Name);
        card.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        card.ToolTip = level == SupportLevel.No ? support : null;
        card.IsEnabled = blocked is null;
        ToolTipService.SetShowOnDisabled(card, true);
        return card;
    }

    // ---------------------------------------------------------------- Ein Programm

    private void ChangeDesign(string key, Action<AppDesign> change, bool reload = false)
    {
        host.Settings.Update(Apps, s => { if (s.Appearance.Find(key) is { } p) change(p.Design); });
        if (reload) window.Reload();
    }

    private UIElement AppDetail(AppItem item)
    {
        // Seit dem Öffnen der Seite kann das Programm gestartet oder geschlossen worden sein.
        var open = OpenWindows().FirstOrDefault(w => AppCatalog.Matches(item.Key, w) || w.ExePath is not null && w.ExePath.Equals(item.Key, StringComparison.OrdinalIgnoreCase));
        _app = item = item with { Window = open };
        var profile = Looks.Find(item.Key);
        var traits = TraitsOf(item);
        if (profile is not null && open is not null && traits is not null && !SameTraits(profile.Seen, traits)) host.Settings.Update(SettingsSection.None, _ => profile.Seen = traits);
        var support = traits is null ? [] : AppSupport.Assess(traits);
        var form = new Form();

        var back = Ui.Icon("\uE72B", () => { _app = null; window.Navigate("apps"); }, "Zurück zur Programmliste", 14, 36);
        var state = open is null ? "Gerade nicht geöffnet" : host.Appearance.StyledCount(h => h == open.Handle) > 0 ? "Geöffnet, Design wirkt" : "Geöffnet";
        var name = Ui.Column(2, Ui.Text(item.Name, 24, weight: FontWeights.SemiBold), Ui.Text(state, 12.5, "TextDimBrush"));
        name.Margin = new Thickness(14, 0, 12, 0);
        var start = Ui.Button("Programm öffnen", () => Launcher.StartId(item.Key, item.Name));
        start.Visibility = open is null ? Visibility.Visible : Visibility.Collapsed;
        start.VerticalAlignment = VerticalAlignment.Center;
        var head = Ui.Columns((Ui.Auto, back), (Ui.Auto, AppIcon(item, 40).With(i => i.Margin = new Thickness(10, 0, 0, 0))), (Ui.Star, name), (Ui.Auto, start));
        form.Root.Children.Add(head);

        if (traits?.NoAccess == true)
        {
            form.Group("Was bei diesem Programm geht").Info("Dieses Programm läuft mit Administratorrechten. Windows lässt andere Programme nicht an solche Fenster, deshalb kann VortexUI hier nichts verändern.");
            return form.Root;
        }

        if (profile is not null)
        {
            form.Group();
            form.Toggle("Design anwenden", host.Appearance.CanRun ? Looks.Enabled ? "Wirkt sofort auf alle Fenster dieses Programms" : "App-Designs sind insgesamt ausgeschaltet" : "Wirkt, sobald VortexUI aktiv ist", () => profile.Enabled, v => { host.Settings.Update(Apps, _ => profile.Enabled = v); });
        }
        form.Group("Vorschau").Custom(AppPreview(item, () => Looks.Find(item.Key)?.Design ?? new AppDesign(), support), 8);

        form.Group("Design");
        var gallery = new TilePanel { MinTileWidth = 190, TileHeight = 132, Gap = 8 };
        foreach (var preset in AppDesignPresets.All) gallery.Children.Add(PresetTile(item, preset, profile?.Design.Preset == preset.Id));
        form.Custom(gallery);

        form.Group("Was bei diesem Programm geht");
        if (traits is null) form.Info("Das lässt sich erst am offenen Fenster ablesen. Öffne das Programm einmal, dann steht hier genau, was funktioniert.");
        else form.Custom(SupportList(support), 14);

        if (profile is null) return form.Root;
        DesignOptions(form, item.Key, profile.Design, support);

        form.Group("Profil");
        var others = Looks.Profiles.Where(p => p != profile).ToList();
        if (others.Count > 0) form.Choice("Design übernehmen von", "Kopiert das Aussehen eines anderen Programms", [(-1, "Programm wählen"), .. others.Select((o, i) => (i, o.Name))], () => -1, index =>
        {
            if (index < 0) return;
            host.Settings.Update(Apps, _ => profile.Design = others[index].Design.Clone());
            window.Reload();
        });
        form.Button("Design entfernen", "Das Programm bekommt sofort sein Original zurück", "Entfernen", () => { host.Settings.Update(Apps, s => s.Appearance.Profiles.Remove(profile)); window.Reload(); }, "DangerButton");
        return form.Root;
    }

    private static bool SameTraits(AppTraits? a, AppTraits b) =>
        a is not null && a.Class == b.Class && a.OwnTitleBar == b.OwnTitleBar && a.NoAccess == b.NoAccess && a.Layered == b.Layered && (a.Rejected ?? []).SequenceEqual(b.Rejected ?? []);

    private static UIElement SupportList(IReadOnlyList<FeatureSupport> support)
    {
        var panel = new TilePanel { MinTileWidth = 290, TileHeight = 56, Gap = 6 };
        foreach (var item in support)
        {
            var (glyph, brush) = Sign(item.Level);
            var note = Ui.Text(item.Note, 11.5, "TextFaintBrush");
            (note.TextWrapping, note.MaxHeight) = (TextWrapping.Wrap, 32);
            var text = Ui.Column(1, Ui.Text(AppSupport.NameOf(item.Feature) + (item.Level switch { SupportLevel.Partly => " (teilweise)", SupportLevel.No => " (nicht möglich)", _ => "" }), 12.5, item.Level == SupportLevel.No ? "TextDimBrush" : "TextBrush", FontWeights.SemiBold), note);
            text.Margin = new Thickness(10, 0, 6, 0);
            text.VerticalAlignment = VerticalAlignment.Top;
            var sign = Ui.Glyph(glyph, 13, brush);
            (sign.VerticalAlignment, sign.Margin) = (VerticalAlignment.Top, new Thickness(0, 2, 0, 0));
            var row = Ui.Columns((new GridLength(16), sign), (Ui.Star, text));
            row.ToolTip = item.Note;
            panel.Children.Add(row);
        }
        return panel;
    }

    private Button PresetTile(AppItem item, AppDesignPreset preset, bool selected)
    {
        var sample = AppScene(null, () => preset.Design, 74, new Size(104, 48), small: true);
        var text = Ui.Column(0, Ui.Text(preset.Name, 12.5, weight: FontWeights.SemiBold), Ui.Text(preset.Description, 11, "TextFaintBrush"));
        text.Margin = new Thickness(2, 7, 0, 0);
        var tile = Ui.Button(Ui.Column(0, sample, text), () =>
        {
            host.Settings.Update(Apps, s =>
            {
                if (s.Appearance.Find(item.Key) is { } p) p.Design = AppDesignPresets.Create(preset.Id);
                else s.Appearance.Profiles.Add(new AppProfile { Key = item.Key, Name = item.Name, Design = AppDesignPresets.Create(preset.Id) });
            });
            window.Reload();
        }, "CardButton", preset.Name);
        tile.ToolTip = preset.Description;
        tile.Padding = new Thickness(7);
        tile.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        tile.VerticalContentAlignment = VerticalAlignment.Top;
        if (selected) { tile.BorderThickness = new Thickness(2); tile.SetResourceReference(Control.BorderBrushProperty, "AccentBrightBrush"); }
        return tile;
    }

    /// <summary>Farbe mit den Möglichkeiten „wie Windows“, „Akzent des Designs“ und „eigene“.</summary>
    private FrameworkElement ColorChoice(string key, Func<AppDesign, string> get, Action<AppDesign, string> set, string fallback, bool windows = true)
    {
        var current = get(Looks.Find(key)!.Design);
        var own = current.Length > 0 && current != AppDesign.AccentColor;
        List<(string, string)> options = [(AppDesign.AccentColor, "Akzent"), ("eigene", "Eigene")];
        if (windows) options.Insert(0, ("", "Windows"));
        var segments = Segments(options, own ? "eigene" : current, v => ChangeDesign(key, d => set(d, v == "eigene" ? fallback : v), reload: true));
        return own ? Ui.Row(8, new ColorField(current, v => ChangeDesign(key, d => set(d, v))), segments) : segments;
    }

    private void DesignOptions(Form form, string key, AppDesign design, IReadOnlyList<FeatureSupport> support)
    {
        Form Mark(AppFeature feature) { if (support.FirstOrDefault(f => f.Feature == feature) is { } s) form.Limit(s.Level == SupportLevel.No, s.Level == SupportLevel.Yes ? null : s.Note); return form; }
        AppDesign Now() => Looks.Find(key)?.Design ?? design;
        void Slide(string label, string? hint, double min, double max, double step, Func<AppDesign, double> get, Action<AppDesign, double> set, Func<double, string> format) =>
            form.Slider(label, hint, min, max, step, () => get(Now()), v => ChangeDesign(key, d => set(d, v)), format);

        form.Group("Glas und Durchsicht");
        form.Toggle("Liquid-Glass-Effekt", "Glanz und Lichtkante über dem Fenster", () => Now().Glass, v => ChangeDesign(key, d => { d.Glass = v; if (v && d.Opacity > 0.97 && support.All(f => f.Feature != AppFeature.Opacity || f.Level != SupportLevel.No)) d.Opacity = 0.9; }, reload: true)); Mark(AppFeature.Glass);
        if (design.Glass) Slide("Stärke des Glanzes", null, 0, 1, 0.05, d => d.Gloss, (d, v) => d.Gloss = v, Percent);
        Slide("Durchsicht", "Gilt für das ganze Fenster, auch für Text. Mehr als 45 % wären kaum noch lesbar.", 0, 1 - AppDesign.MinOpacity, 0.01, d => 1 - d.Opacity, (d, v) => d.Opacity = 1 - v, Percent); Mark(AppFeature.Opacity);
        form.Toggle("Hintergrundunschärfe", "Was durchscheint, wird weichgezeichnet", () => Now().Blur, v => ChangeDesign(key, d => d.Blur = v)); Mark(AppFeature.Blur);
        form.Row("Hintergrundfarbe", "Tönung hinter dem durchsichtigen Fenster", new ColorField(design.Background, v => ChangeDesign(key, d => { d.Background = v; if (d.BackgroundStrength == 0) d.BackgroundStrength = 0.5; }))); Mark(AppFeature.Background);
        Slide("Stärke der Hintergrundfarbe", null, 0, 1, 0.05, d => d.BackgroundStrength, (d, v) => d.BackgroundStrength = v, Percent); form.Limit(support.Any(f => f is { Feature: AppFeature.Background, Level: SupportLevel.No }), null);

        form.Group("Farben");
        form.Row("Akzentfarbe", "Für Rahmen, Umrandung und Leuchten dieses Programms", new ColorField(design.Accent, v => ChangeDesign(key, d => d.Accent = v), "Wie VortexUI")); Mark(AppFeature.Accent);
        form.Row("Fensterrahmenfarbe", "Die feine Linie, die Windows um das Fenster zieht", ColorChoice(key, d => d.Border, (d, v) => d.Border = v, "#A63BFF")); Mark(AppFeature.Border);
        form.Row("Titelleistenfarbe", null, ColorChoice(key, d => d.Caption, (d, v) => d.Caption = v, "#150C2A")); Mark(AppFeature.Caption);
        form.Row("Schrift in der Titelleiste", null, ColorChoice(key, d => d.CaptionText, (d, v) => d.CaptionText = v, "#F5F2FF")); form.Limit(support.Any(f => f is { Feature: AppFeature.Caption, Level: SupportLevel.No }), null);
        form.Segments("Hell oder dunkel", null, [(AppShade.Windows, "Windows"), (AppShade.Dark, "Dunkel"), (AppShade.Light, "Hell")], () => Now().Shade, v => ChangeDesign(key, d => d.Shade = v)); Mark(AppFeature.Shade);

        form.Group("Umrandung");
        Slide("Umrandungsstärke", null, 0, 12, 1, d => d.OutlineWidth, (d, v) => d.OutlineWidth = v, Pixels); Mark(AppFeature.Outline);
        form.Row("Umrandungsfarbe", null, ColorChoice(key, d => d.Outline, (d, v) => d.Outline = v, "#C9B8FF", windows: false));
        form.Segments("Ecken des Fensters", null, [(AppCorners.Windows, "Windows"), (AppCorners.Square, "Eckig"), (AppCorners.Small, "Leicht rund"), (AppCorners.Round, "Rund")], () => Now().Corners, v => ChangeDesign(key, d => d.Corners = v)); Mark(AppFeature.Radius);
        Slide("Eckenradius der Umrandung", "Je dicker die Umrandung, desto runder kann sie werden. Bei dünnen Rändern begrenzt sie sich selbst.", 0, 48, 1, d => d.Radius, (d, v) => d.Radius = v, Pixels);
        Slide("Schatten", null, 0, 1, 0.05, d => d.Shadow, (d, v) => d.Shadow = v, Percent); Mark(AppFeature.Shadow);
        Slide("Leuchten", "Schein in der Akzentfarbe", 0, 1, 0.05, d => d.Glow, (d, v) => d.Glow = v, Percent);

        form.Group("Fensterhintergrund");
        form.Choice("Material von Windows", null, [(AppMaterial.Windows, "Wie im Programm"), (AppMaterial.None, "Ohne"), (AppMaterial.Mica, "Mica"), (AppMaterial.Acrylic, "Acryl"), (AppMaterial.Tabbed, "Mica, kräftig")], () => Now().Material, v => ChangeDesign(key, d => d.Material = v)); Mark(AppFeature.Material);
    }

    // ---------------------------------------------------------------- Vorschau

    private UIElement AppPreview(AppItem item, Func<AppDesign> design, IReadOnlyList<FeatureSupport> support)
    {
        var scene = AppScene(item, design, 250, new Size(430, 180), small: false, support);
        return scene;
    }

    /// <summary>
    /// Modellfenster auf dem echten Hintergrund. Umrandung, Schatten und Glanz zeichnet dieselbe Klasse wie später am echten Fenster.
    /// Was das Programm nicht zulässt, fehlt auch hier.
    /// </summary>
    private Grid AppScene(AppItem? item, Func<AppDesign> design, double height, Size size, bool small, IReadOnlyList<FeatureSupport>? support = null)
    {
        bool Can(AppFeature f) => support?.FirstOrDefault(s => s.Feature == f)?.Level != SupportLevel.No;
        var picture = new Border { CornerRadius = new CornerRadius(small ? 8 : 10) };
        var blurred = new Border { Effect = new BlurEffect { Radius = small ? 10 : 22, KernelType = KernelType.Gaussian } };
        var blurFrame = new Border { Width = size.Width, Height = size.Height, ClipToBounds = false, Child = blurred, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var under = new SkinVisual(SkinPart.Under) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var over = new SkinVisual(SkinPart.Over) { Width = size.Width, Height = size.Height, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var bar = new Border { Height = small ? 11 : 32, VerticalAlignment = VerticalAlignment.Top };
        var body = new Border { Margin = new Thickness(0, bar.Height, 0, 0) };
        var model = new Border { Width = size.Width, Height = size.Height, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(1), Child = new Grid { Children = { body, bar } } };
        TextBlock? title = null;
        if (!small)
        {
            title = Ui.Text(item?.Name ?? "", 12);
            var buttons = Ui.Row(18, Ui.Glyph("\uE921", 9), Ui.Glyph("\uE922", 9), Ui.Glyph("\uE8BB", 9));
            buttons.Margin = new Thickness(0, 0, 14, 0);
            var icon = item is null ? null : AppIcon(item, 16);
            if (icon is not null) icon.Margin = new Thickness(12, 0, 9, 0);
            bar.Child = Ui.Columns((Ui.Auto, icon), (Ui.Star, title), (Ui.Auto, buttons));
            var lines = new StackPanel { Margin = new Thickness(18, 16, 18, 0) };
            foreach (var (width, alpha) in new[] { (190.0, 0.75), (330.0, 0.35), (300.0, 0.35), (240.0, 0.35) })
                lines.Children.Add(new Border { Width = width, Height = width < 200 ? 11 : 7, CornerRadius = new CornerRadius(4), Background = ThemeService.Solid(Color.FromArgb((byte)(255 * alpha), 0xE8, 0xE4, 0xF5)), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 13) });
            body.Child = lines;
        }
        var area = new Grid { Height = height, ClipToBounds = true, Children = { picture, blurFrame, under, model, over } };
        WallpaperFrame? frame = null;

        void Draw(SettingsSection section = Apps)
        {
            if ((section & (Apps | SettingsSection.Theme)) == 0) return;
            var d = design();
            var look = SkinLook.From(d, Hex(host.Theme.Accent));
            if (small) look = look with { OutlineWidth = Math.Min(3, look.OutlineWidth), Radius = Math.Min(8, look.Radius) };
            if (!Can(AppFeature.Opacity)) look = look with { TintAlpha = 0 };
            var radius = d.Corners switch { AppCorners.Square => 0, AppCorners.Small => 4, _ => small ? 5 : 8 };
            under.Width = size.Width + 2 * look.Padding;
            under.Height = size.Height + 2 * look.Padding;
            under.Set(look, radius, new Thickness(look.Padding));
            over.Set(look, radius, new Thickness(0));
            var native = d.ToNative(Hex(host.Theme.Accent));
            Color Pick(string color, Color fallback) => color.Length == 0 ? fallback : color == AppDesign.AccentColor ? look.Accent : ThemeService.Parse(color, fallback);
            var light = d.Shade == AppShade.Light && Can(AppFeature.Shade);
            var barColor = Can(AppFeature.Caption) ? Pick(d.Caption, light ? Color.FromRgb(0xF3, 0xF3, 0xF3) : Color.FromRgb(0x20, 0x20, 0x20)) : Color.FromRgb(0x20, 0x20, 0x20);
            bar.Background = ThemeService.Solid(barColor);
            bar.CornerRadius = new CornerRadius(Math.Max(0, radius - 1), Math.Max(0, radius - 1), 0, 0);
            body.Background = ThemeService.Solid(Color.FromRgb(0x2B, 0x2B, 0x2B));
            body.CornerRadius = new CornerRadius(0, 0, Math.Max(0, radius - 1), Math.Max(0, radius - 1));
            model.CornerRadius = new CornerRadius(radius);
            model.BorderBrush = ThemeService.Solid(Pick(d.Border, Color.FromRgb(0x4A, 0x4A, 0x4A)));
            model.Opacity = Can(AppFeature.Opacity) ? d.Opacity : 1;
            if (title is not null) title.Foreground = ThemeService.Solid(Can(AppFeature.Caption) ? Pick(d.CaptionText, light ? Colors.Black : Colors.White) : Colors.White);
            blurFrame.Visibility = d.HasBlur && Can(AppFeature.Blur) ? Visibility.Visible : Visibility.Collapsed;
            blurFrame.Clip = new RectangleGeometry(new Rect(0, 0, size.Width, size.Height), radius, radius);
        }
        async void Load()
        {
            if (area.ActualWidth < 60) return;
            frame = await host.Wallpaper.GetAsync(host.Desktop.Windows.FirstOrDefault()?.Monitor ?? Monitors.GetAll().First());
            if (frame is null) return;
            double w = area.ActualWidth, h = Math.Max(w * 0.5625, height), top = -(h - height) * 0.45;
            ImageBrush Cut(double x, double y) => new(frame.Image) { Stretch = Stretch.UniformToFill, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(x, y, w, h) };
            picture.Background = Cut(0, top);
            // Der Rand wird größer weichgezeichnet als sichtbar, sonst liefe er zur Kante hin aus.
            const double margin = 40;
            blurred.Margin = new Thickness(-margin);
            blurred.Background = Cut(margin - (w - size.Width) / 2, margin + top - (height - size.Height) / 2);
        }
        area.SizeChanged += (_, _) => Load();
        if (!small)
        {
            area.Loaded += (_, _) => host.Settings.Changed += Draw;
            area.Unloaded += (_, _) => host.Settings.Changed -= Draw;
        }
        Draw();
        return area;
    }

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}

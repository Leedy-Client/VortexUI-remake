namespace VortexUI.App;

public sealed partial class SettingsPages(VortexHost host, SettingsWindow window)
{
    private VortexSettings S => host.Settings.Current;
    private static string Percent(double v) => $"{v * 100:0} %";
    private static string Pixels(double v) => $"{v:0} px";

    private Action<T> Set<T>(SettingsSection section, Action<VortexSettings, T> apply) => value => host.Settings.Update(section, s => apply(s, value));

    private static string Display(string hotkey) => Hotkey.TryParse(hotkey, out var h) ? h.ToDisplayString() : "nicht belegt";

    private static Border KeyCap(string text) => new Border { Child = Ui.Text(text, 12.5, weight: FontWeights.SemiBold), Padding = new Thickness(12, 6, 12, 6), CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1) }
        .Res(Border.BackgroundProperty, "CardBrush").Res(Border.BorderBrushProperty, "CardStrokeBrush");

    // ---------------------------------------------------------------- Allgemein

    private UIElement General()
    {
        var form = new Form().Title("Allgemein").Group("Start");
        Startup(form);
        form.Group("Programm");
        form.Toggle("Bei den Nutzerzahlen mitzählen", "Meldet sich höchstens einmal am Tag bei vortextools.de, ohne Namen und Kennung. Was gesendet wird, steht unter „Dienste“.", () => host.Usage.Allowed, host.Usage.Allow);
        form.Button("Einstellungsordner", VortexPaths.Data, "Öffnen", () => { host.Settings.Flush(); Launcher.Open(VortexPaths.Data); });
        form.Button("VortexUI beenden", Os.Pick("Stellt Taskleiste und Startmenü von Windows wieder her", "Desktop, Leiste und Menü verschwinden, macOS bleibt unverändert"), "Beenden", host.Exit, "DangerButton");
        form.Group("Über");
        form.Button("Version", $"VortexUI {UpdateService.Current}", "Updates & Versionen", () => window.Navigate("updates"));
        form.Button("Discord-Server Vortex-Tools", "Für Fragen zu VortexUI: discord.gg/vortextools", "Öffnen", () => Launcher.Open("https://discord.gg/vortextools", "Discord-Server Vortex-Tools"));
        form.Button("Rechtliches", "Lizenz, mitgelieferte Software und Datenschutz", "Öffnen", () => window.Navigate("legal"));
        form.Info($".NET {Environment.Version}\nWetterdaten: open-meteo.com. Die mitgelieferten Hintergründe wurden für VortexUI berechnet und gezeichnet.");
        return form.Root;
    }

    // ---------------------------------------------------------------- Desktop

    private UIElement Desktop()
    {
        var form = new Form().Title("Desktop", "Anordnungen von Widgets speichern und wechseln");
        form.Group("Layouts");
        foreach (var layout in host.Settings.Layouts.Layouts.ToList())
        {
            var isActive = layout.Id == host.Settings.Layouts.ActiveId;
            var use = Ui.Button(isActive ? "Aktiv" : "Verwenden", () => host.Desktop.SwitchLayout(layout.Id), isActive ? "AccentButton" : "CardButton");
            use.IsHitTestVisible = !isActive;
            form.Row(layout.Name, $"{layout.Widgets.Count} Widgets", Ui.Row(6, Ui.Icon("\uE8AC", () => host.Desktop.RenameLayout(layout), "Umbenennen", 13, 34), Ui.Icon("\uE74D", () => host.Desktop.DeleteLayout(layout), "Löschen", 13, 34), use));
        }
        form.Row("Weiteres Layout", $"Zwischen Layouts wechseln: {Display(S.Hotkeys.NextLayout)}", Ui.Row(8, Ui.Button("Leer anlegen", () => host.Desktop.NewLayout(false)), Ui.Button("Aktuelles duplizieren", () => host.Desktop.NewLayout(true))));

        form.Group("Verhalten");
        form.Toggle("Beim Verschieben einrasten", "Richtet Widgets aneinander aus. Alt gedrückt halten schaltet es kurz ab.", () => S.Desktop.Snap, Set<bool>(SettingsSection.Desktop, (s, v) => s.Desktop.Snap = v));
        return form.Root;
    }

    private bool PickSingle()
    {
        if (Form.PickImage(window) is not { } file) return false;
        host.Settings.Update(SettingsSection.Desktop, s => { s.Desktop.Mode = WallpaperMode.Single; s.Desktop.WallpaperPath = file; });
        return true;
    }

    private UIElement PresetGallery()
    {
        var panel = new TilePanel { MinTileWidth = 210, TileHeight = 168, Gap = 10 };
        foreach (var preset in ThemeService.Presets)
        {
            var selected = S.Theme.Preset == preset.Id && S.Desktop.Mode == WallpaperMode.Theme;
            var image = new Border { Height = 100, CornerRadius = new CornerRadius(9) };
            if (IconService.LoadFile(ThemeService.PresetWallpaper(preset.Id), 420) is { } source) image.Background = Paint.Picture(source);
            var tile = Ui.Button(Ui.Column(1, image, new Border { Height = 6 }, Ui.Text(preset.Name, 13, weight: FontWeights.SemiBold), Ui.Text(preset.Description, 11, "TextFaintBrush")), () => { host.Theme.Select(preset.Id); window.Reload(); }, "CardButton");
            tile.Padding = new Thickness(8);
            tile.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            tile.VerticalContentAlignment = VerticalAlignment.Top;
            if (selected) { tile.BorderThickness = new Thickness(2); tile.SetResourceReference(Control.BorderBrushProperty, "AccentBrightBrush"); }
            panel.Children.Add(tile);
        }
        return panel;
    }

    // ---------------------------------------------------------------- Startmenü

    private UIElement StartMenu()
    {
        const SettingsSection section = SettingsSection.StartMenu;
        var form = new Form().Title("Startmenü", Os.Pick("Öffnet sich mit der Windows-Taste, mit Strg+Esc", $"Öffnet sich mit {Display(S.Hotkeys.StartMenu)}") + " oder über das Startsymbol in der Leiste.");
        form.Group("Position und Größe");
        form.Choice("Position", S.StartMenu.Position switch { MenuPosition.Free => "Im geöffneten Menü am Logo anfassen und ziehen", MenuPosition.Symbol => "Über dem Startsymbol, beim Dock über der Mitte", _ => null },
            [(MenuPosition.Symbol, "Am Startsymbol"), (MenuPosition.Left, "Links"), (MenuPosition.Right, "Rechts"), (MenuPosition.Top, "Oben"), (MenuPosition.Bottom, "Unten"), (MenuPosition.Center, "Mitte"), (MenuPosition.Free, "Frei")],
            () => S.StartMenu.Position, v => { host.Settings.Update(section, s => s.StartMenu.Position = v); window.Reload(); });
        form.Slider("Breite", null, 560, 1200, 20, () => S.StartMenu.Width, Set<double>(section, (s, v) => s.StartMenu.Width = v), Pixels);
        form.Slider("Höhe", null, 480, 1100, 20, () => S.StartMenu.Height, Set<double>(section, (s, v) => s.StartMenu.Height = v), Pixels);
        form.Slider("Deckkraft", null, 0.2, 1, 0.02, () => S.StartMenu.Opacity, Set<double>(section, (s, v) => s.StartMenu.Opacity = v), Percent);
        form.Group("Inhalt");
        form.Toggle("Zuletzt verwendete Programme", null, () => S.StartMenu.ShowRecents, Set<bool>(section, (s, v) => s.StartMenu.ShowRecents = v));
        form.Toggle("Schnellzugriff auf Ordner", null, () => S.StartMenu.ShowQuickAccess, Set<bool>(section, (s, v) => s.StartMenu.ShowQuickAccess = v));
        form.Button("Angeheftete Programme", $"{S.StartMenu.Pinned.Count} angeheftet. Anheften per Rechtsklick auf ein Programm.", "Standard wiederherstellen", () =>
        {
            host.Settings.Update(section, s => s.StartMenu.PinsInitialized = false);
            Pins.EnsureDefaults(host.Settings);
            host.Menu?.Refresh();
            window.Reload();
        });
        if (host.IsActive) form.Button("Ausprobieren", null, "Menü öffnen", () => host.ToggleMenu());
        return form.Root;
    }

    // ---------------------------------------------------------------- Design, Animationen

    private UIElement Theme()
    {
        const SettingsSection section = SettingsSection.Theme;
        var form = new Form().Title("Design");
        form.Group("Themes").Custom(PresetGallery());
        form.Group("Nach Tageszeit");
        void Schedule(Action<ThemeSchedule> change) => host.Settings.Update(SettingsSection.None, s => { change(s.Theme.Schedule); s.Theme.Schedule.Applied = ""; });
        var presets = ThemeService.Presets.Select(p => (p.Id, p.Name)).ToList();
        form.Toggle("Themes automatisch wechseln", "Wählst du zwischendurch ein anderes, bleibt es bis zum nächsten Wechsel", () => S.Theme.Schedule.Enabled, v => Schedule(t => t.Enabled = v));
        form.Choice("Am Tag", null, presets, () => S.Theme.Schedule.Day, v => Schedule(t => t.Day = v));
        form.Slider("Tag beginnt um", null, 0, 23.5, 0.5, () => S.Theme.Schedule.DayFrom, v => Schedule(t => t.DayFrom = v), Hour);
        form.Choice("Am Abend", null, presets, () => S.Theme.Schedule.Night, v => Schedule(t => t.Night = v));
        form.Slider("Abend beginnt um", null, 0, 23.5, 0.5, () => S.Theme.Schedule.NightFrom, v => Schedule(t => t.NightFrom = v), Hour);
        static string Hour(double h) => $"{(int)h}:{(h % 1 > 0 ? "30" : "00")}";
        form.Group("Farben");
        form.Color("Akzentfarbe", null, () => S.Theme.Accent, Set<string>(section, (s, v) => s.Theme.Accent = v));
        form.Color("Zweite Akzentfarbe", "Für Blütenblätter, Diagramme und Hinweispunkte", () => S.Theme.Accent2, Set<string>(section, (s, v) => s.Theme.Accent2 = v));
        form.TextBox("Grundton der Flächen", "Hex-Wert, am besten sehr dunkel", () => S.Theme.Panel, v =>
        {
            if (v.Trim() is ['#', .. { Length: 6 } hex] && hex.All(Uri.IsHexDigit)) host.Settings.Update(section, s => s.Theme.Panel = "#" + hex.ToUpperInvariant());
            else window.Reload();
        }, 110);
        form.Toggle("Farben aus dem Hintergrund", "Akzente und Grundton folgen dem Bild. Die Auswahl oben ruht dann.", () => S.Theme.Adaptive.Accent, Set<bool>(section, (s, v) => s.Theme.Adaptive.Accent = v));
        form.Group("Glas und Schrift");
        form.Button("Glas", $"Material: {GlassMaterials.Name(S.Theme.Glass.Material)}", "Glas einstellen", () => window.Navigate("glass"));
        var installed = Fonts.SystemFontFamilies.Select(f => f.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var standard = new ThemeSettings().Font;
        string[] fonts = Os.IsMac ? [standard, "Avenir Next", "Helvetica Neue", "Futura", "Gill Sans", "Optima", "Didot", "Menlo"] : [standard, "Segoe UI", "Bahnschrift", "Yu Gothic UI", "Century Gothic", "Corbel", "Calibri", "Consolas"];
        form.Choice("Schrift für Überschriften und Uhr", null, fonts.Where(f => installed.Contains(f) || f == S.Theme.Font || Os.IsMac && f == standard).Select(f => (f, Os.IsMac && f == standard ? "Systemschrift" : f)).ToList(), () => S.Theme.Font, Set<string>(section, (s, v) => s.Theme.Font = v));
        return form.Root;
    }

    private UIElement Animations()
    {
        const SettingsSection section = SettingsSection.Animations;
        var form = new Form().Title("Animationen");
        if (!SystemParameters.ClientAreaAnimation) form.Group().Info(Os.Pick("In Windows sind Animationseffekte abgeschaltet (Einstellungen > Barrierefreiheit > Visuelle Effekte).", "In macOS ist „Bewegung reduzieren“ eingeschaltet (Systemeinstellungen > Bedienungshilfen > Anzeige).") + " VortexUI richtet sich danach.");
        form.Group("Bewegung");
        form.Toggle("Animationen", null, () => S.Animations.Enabled, Set<bool>(section, (s, v) => s.Animations.Enabled = v));
        form.Slider("Geschwindigkeit", null, 0.5, 2, 0.1, () => S.Animations.Speed, Set<double>(section, (s, v) => s.Animations.Speed = v), v => $"{v:0.0}×");
        form.Segments("Startmenü", null, [(MenuAnimation.SlideFade, "Gleiten"), (MenuAnimation.Zoom, "Zoom"), (MenuAnimation.Fade, "Einblenden")], () => S.Animations.Menu, Set<MenuAnimation>(section, (s, v) => s.Animations.Menu = v));
        form.Toggle("Kacheln in Widgets beim Überfahren vergrößern", "Für die Leiste gibt es eigene Einstellungen", () => S.Animations.HoverEffects, Set<bool>(section, (s, v) => s.Animations.HoverEffects = v));
        if (!Os.IsMac)
        {
            form.Button("Taskleiste", "Bewegung, Form und Licht unter der Maus", "Hover-Animationen", () => window.Navigate("taskmotion"));
            form.Button("Fenster", "Öffnen, Schließen und Minimieren von Programmen", "Fensteranimationen", () => window.Navigate("windowmotion"));
        }
        PerformanceToggle(form);
        form.Group("Blütenblätter");
        form.Toggle("Fallende Blütenblätter", null, () => S.Desktop.Petals, Set<bool>(SettingsSection.Desktop, (s, v) => s.Desktop.Petals = v));
        form.Slider("Anzahl", null, 5, 80, 1, () => S.Desktop.PetalCount, Set<double>(SettingsSection.Desktop, (s, v) => s.Desktop.PetalCount = (int)v));
        form.Group("Ressourcen sparen");
        form.Toggle("Pausieren, wenn der Desktop verdeckt ist", "Hält Blütenblätter und Messungen hinter maximierten Fenstern und Spielen an", () => S.Animations.PauseWhenCovered, Set<bool>(section, (s, v) => s.Animations.PauseWhenCovered = v));
        form.Toggle("Im Akkubetrieb pausieren", null, () => S.Animations.PauseOnBattery, Set<bool>(section, (s, v) => s.Animations.PauseOnBattery = v));
        return form.Root;
    }

    private void PerformanceToggle(Form form) =>
        form.Toggle("Performance-Modus", "Gilt für alles: einfache Bewegungen ohne Verformung und Lichteffekte, Glas in reduzierter Darstellung", () => S.Animations.Performance,
            v => { host.Settings.Update(SettingsSection.Motion | SettingsSection.Animations | SettingsSection.Theme, s => s.Animations.Performance = v); window.Reload(); });

}

using System.Diagnostics;
using System.Windows.Input;
using Microsoft.Win32;

namespace VortexUI.App;

public sealed partial class SettingsPages(VortexHost host, SettingsWindow window)
{
    private VortexSettings S => host.Settings.Current;
    private static string Percent(double v) => $"{v * 100:0} %";
    private static string Pixels(double v) => $"{v:0} px";

    private Action<T> Set<T>(SettingsSection section, Action<VortexSettings, T> apply) => value => host.Settings.Update(section, s => apply(s, value));

    public UIElement Create(string page) => page switch
    {
        "general" => General(), "background" => Background(), "desktop" => Desktop(), "glass" => Glass(), "taskbar" => Taskbar(), "branding" => Branding(), "taskmotion" => TaskbarMotionPage(), "windowmotion" => WindowMotionPage(), "startmenu" => StartMenu(), "widgets" => Widgets(), "builder" => Builder(), "services" => Services(), "theme" => Theme(),
        "animations" => Animations(), "hotkeys" => Hotkeys(), "monitors" => MonitorPage(), "integration" => Integration(), "recovery" => Recovery(), "updates" => Updates(), "apps" => AppDesigns(), _ => Home(),
    };

    private static string Display(string hotkey) => Hotkey.TryParse(hotkey, out var h) ? h.ToDisplayString() : "nicht belegt";

    // ---------------------------------------------------------------- Start

    private UIElement Home()
    {
        var form = new Form();
        var active = host.IsActive;
        form.Title(active ? "VortexUI ist aktiv" : "Willkommen bei VortexUI", active
            ? "Taskleiste, Startmenü und Desktop werden gerade von VortexUI gestellt."
            : "VortexUI legt einen eigenen Desktop über Windows und blendet die Windows-Taskleiste aus. Der Explorer läuft im Hintergrund weiter, ein Wächter stellt bei Problemen alles wieder her.");
        var button = active
            ? Ui.Button("Zu Windows zurückkehren", host.Deactivate, "CardButton")
            : Ui.Button(Ui.Row(10, Ui.Glyph("\uE768", 14), Ui.Text("VortexUI aktivieren", 14, weight: FontWeights.SemiBold)), () => { if (host.Activate()) window.Close(); }, "AccentButton");
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.Margin = new Thickness(0, 18, 0, 4);
        form.Root.Children.Add(button);

        Startup(form.Group("Start"));

        form.Group("Das solltest du kennen");
        form.Row("Windows-Taste", "Öffnet das VortexUI-Startmenü. Kombinationen wie Win+E oder Win+V bleiben wie gewohnt.", Key("Win"));
        form.Row("Notfall: sofort zurück zu Windows", "Funktioniert auch, wenn VortexUI nicht mehr reagiert.", Key(Display(S.Hotkeys.Emergency)));
        form.Row("Desktop bearbeiten", "Widgets verschieben, skalieren, hinzufügen. Auch per Rechtsklick auf den Desktop.", Key(Display(S.Hotkeys.EditMode)));
        form.Row("Desktop anzeigen", null, Key("Win+D"));
        return form.Root;
    }

    /// <summary>Steht auf den Seiten "Start" und "Allgemein".</summary>
    private void Startup(Form form)
    {
        form.Toggle("Mit dem PC starten", "PC einschalten, anmelden, und Desktop, Taskleiste und Startmenü von VortexUI sind von selbst da. Du musst nichts mehr öffnen.", () => Autostart.IsEnabled, v =>
        {
            try { Autostart.Set(v); }
            catch (Exception ex)
            {
                Log.Error("Start mit dem PC", ex);
                VxDialog.Info("Nicht möglich", "Windows hat die Änderung abgelehnt.\n\n" + ex.Message);
            }
            window.Reload();
        });
        if (!Autostart.IsEnabled && Autostart.Target is { } other && File.Exists(other)) form.Info($"Beim Anmelden startet zurzeit ein anderes VortexUI:\n{other}\nEinschalten nimmt stattdessen dieses hier.");
        form.Toggle("Beim Öffnen sofort aktivieren", "Gilt, wenn du VortexUI selbst öffnest. Aus: Es zeigt sich nur dieses Fenster, Windows bleibt unverändert", () => S.General.ActivateOnStart, Set<bool>(SettingsSection.General, (s, v) => s.General.ActivateOnStart = v));
    }

    private static Border Key(string text) => new Border { Child = Ui.Text(text, 12.5, weight: FontWeights.SemiBold), Padding = new Thickness(12, 6, 12, 6), CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1) }
        .Res(Border.BackgroundProperty, "CardBrush").Res(Border.BorderBrushProperty, "CardStrokeBrush");

    // ---------------------------------------------------------------- Allgemein

    private UIElement General()
    {
        var form = new Form().Title("Allgemein").Group("Start");
        Startup(form);
        form.Group("Programm");
        form.Button("Einstellungsordner", VortexPaths.Data, "Öffnen", () => { host.Settings.Flush(); Launcher.Open(VortexPaths.Data); });
        form.Button("VortexUI beenden", "Stellt Taskleiste und Startmenü von Windows wieder her", "Beenden", host.Exit, "DangerButton");
        form.Group("Über");
        form.Button("Version", $"VortexUI {UpdateService.Current}", "Updates & Versionen", () => window.Navigate("updates"));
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
            if (IconService.LoadFile(ThemeService.PresetWallpaper(preset.Id), 420) is { } source) image.Background = new ImageBrush(source) { Stretch = Stretch.UniformToFill };
            var tile = Ui.Button(Ui.Column(1, image, new Border { Height = 6 }, Ui.Text(preset.Name, 13, weight: FontWeights.SemiBold), Ui.Text(preset.Description, 11, "TextFaintBrush")), () => { host.Theme.Select(preset.Id); window.Reload(); }, "CardButton");
            tile.Padding = new Thickness(8);
            tile.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            tile.VerticalContentAlignment = VerticalAlignment.Top;
            if (selected) { tile.BorderThickness = new Thickness(2); tile.SetResourceReference(Control.BorderBrushProperty, "AccentBrightBrush"); }
            panel.Children.Add(tile);
        }
        return panel;
    }

    // ---------------------------------------------------------------- Taskleiste

    private UIElement Taskbar()
    {
        const SettingsSection section = SettingsSection.Taskbar;
        var form = new Form().Title("Taskleiste");
        form.Group("Position und Größe");
        form.Segments("Position", S.Taskbar.Edge == DockEdge.Free ? "An einer freien Stelle anfassen und ziehen" : null, [(DockEdge.Bottom, "Unten"), (DockEdge.Top, "Oben"), (DockEdge.Left, "Links"), (DockEdge.Right, "Rechts"), (DockEdge.Free, "Frei")], () => S.Taskbar.Edge, v => { host.Settings.Update(section, s => s.Taskbar.Edge = v); window.Reload(); });
        if (S.Taskbar.Edge == DockEdge.Free) form.Toggle("Senkrecht", null, () => S.Taskbar.FreeVertical, Set<bool>(section, (s, v) => s.Taskbar.FreeVertical = v));
        form.Slider("Höhe", null, 36, 96, 2, () => S.Taskbar.Size, Set<double>(section, (s, v) => s.Taskbar.Size = v), Pixels);
        form.Slider("Abstand zum Rand", "0 lässt die Leiste bündig abschließen, mehr lässt sie schweben", 0, 40, 1, () => S.Taskbar.Margin, Set<double>(section, (s, v) => s.Taskbar.Margin = v), Pixels);
        form.Toggle("Nur so breit wie nötig", "Kompaktes Dock statt voller Breite", () => S.Taskbar.FitToContent, Set<bool>(section, (s, v) => s.Taskbar.FitToContent = v));
        form.Segments("Ausrichtung der Symbole", null, [(BarAlignment.Start, "Am Anfang"), (BarAlignment.Center, "Zentriert")], () => S.Taskbar.Alignment, Set<BarAlignment>(section, (s, v) => s.Taskbar.Alignment = v));

        form.Group("Aussehen");
        form.Segments("Design", null, [(BarStyle.Glass, "Glas"), (BarStyle.Neon, "Neon"), (BarStyle.Solid, "Einfarbig"), (BarStyle.Minimal, "Minimal")], () => S.Taskbar.Style, Set<BarStyle>(section, (s, v) => s.Taskbar.Style = v));
        form.Slider("Deckkraft", "Niedriger ist durchsichtiger", 0, 1, 0.02, () => S.Taskbar.Opacity, Set<double>(section, (s, v) => s.Taskbar.Opacity = v), Percent);
        form.Slider("Symbolgröße", null, 0.35, 0.8, 0.01, () => S.Taskbar.IconScale, Set<double>(section, (s, v) => s.Taskbar.IconScale = v), Percent);
        form.Toggle("Beschriftungen", "Zeigt Fenstertitel neben den Symbolen (waagerechte Leiste)", () => S.Taskbar.ShowLabels, Set<bool>(section, (s, v) => s.Taskbar.ShowLabels = v));

        form.Button("Hover-Animationen", Hover.Enabled ? $"Stil: {HoverCharacter.NameOf(Hover.Style)}" : "Ausgeschaltet", "Taskbar Motion Settings", () => window.Navigate("taskmotion"));
        form.Button("Startsymbol", $"Aktuell: {host.Brand.Name(S.Taskbar.Brand)}", "Symbol anpassen", () => window.Navigate("branding"));

        form.Group("Verhalten");
        form.Toggle("Automatisch ausblenden", "Erscheint, sobald die Maus den Bildschirmrand berührt", () => S.Taskbar.AutoHide, Set<bool>(section, (s, v) => s.Taskbar.AutoHide = v));
        form.Toggle("Platz freihalten", "Maximierte Fenster enden vor der Leiste", () => S.Taskbar.ReserveSpace, Set<bool>(section, (s, v) => s.Taskbar.ReserveSpace = v));
        form.Toggle("Fenstervorschau", "Live-Bild beim Überfahren eines Symbols", () => S.Taskbar.ShowPreviews, Set<bool>(section, (s, v) => s.Taskbar.ShowPreviews = v));

        form.Group("Rechter Bereich");
        form.Toggle("Symbole anderer Programme", "Infobereich, z. B. Discord oder Steam", () => S.Taskbar.ShowTray, Set<bool>(section, (s, v) => s.Taskbar.ShowTray = v));
        form.Toggle("Netzwerk", null, () => S.Taskbar.ShowNetwork, Set<bool>(section, (s, v) => s.Taskbar.ShowNetwork = v));
        form.Toggle("Lautstärke", null, () => S.Taskbar.ShowVolume, Set<bool>(section, (s, v) => s.Taskbar.ShowVolume = v));
        form.Toggle("Akku", BatteryState.Read().Present ? null : "Dieser PC hat keinen Akku, das Symbol bleibt deshalb aus", () => S.Taskbar.ShowBattery, Set<bool>(section, (s, v) => s.Taskbar.ShowBattery = v));
        form.Toggle("Uhrzeit und Datum", null, () => S.Taskbar.ShowClock, Set<bool>(section, (s, v) => s.Taskbar.ShowClock = v));
        form.Toggle("Sekunden", null, () => S.Taskbar.ShowSeconds, Set<bool>(section, (s, v) => s.Taskbar.ShowSeconds = v));
        form.Toggle("Benachrichtigungen", "Öffnet das Windows-Benachrichtigungscenter", () => S.Taskbar.ShowNotifications, Set<bool>(section, (s, v) => s.Taskbar.ShowNotifications = v));
        return form.Root;
    }

    // ---------------------------------------------------------------- Startmenü

    private UIElement StartMenu()
    {
        const SettingsSection section = SettingsSection.StartMenu;
        var form = new Form().Title("Startmenü", "Öffnet sich mit der Windows-Taste, mit Strg+Esc oder über das Startsymbol in der Leiste.");
        form.Group("Position und Größe");
        form.Segments("Position", S.StartMenu.Position == MenuPosition.Free ? "Im geöffneten Menü am Logo anfassen und ziehen" : null,
            [(MenuPosition.Left, "Links"), (MenuPosition.Right, "Rechts"), (MenuPosition.Top, "Oben"), (MenuPosition.Bottom, "Unten"), (MenuPosition.Center, "Mitte"), (MenuPosition.Free, "Frei")],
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

    // ---------------------------------------------------------------- Widgets

    // ---------------------------------------------------------------- Design, Animationen

    private UIElement Theme()
    {
        const SettingsSection section = SettingsSection.Theme;
        var form = new Form().Title("Design");
        form.Group("Themes").Custom(PresetGallery());
        form.Group("Farben");
        form.Color("Akzentfarbe", null, () => S.Theme.Accent, Set<string>(section, (s, v) => s.Theme.Accent = v));
        form.Color("Zweite Akzentfarbe", "Für Verläufe und Blütenblätter", () => S.Theme.Accent2, Set<string>(section, (s, v) => s.Theme.Accent2 = v));
        form.TextBox("Grundton der Flächen", "Hex-Wert, am besten sehr dunkel", () => S.Theme.Panel, v =>
        {
            if (v.Trim() is ['#', .. { Length: 6 } hex] && hex.All(Uri.IsHexDigit)) host.Settings.Update(section, s => s.Theme.Panel = "#" + hex.ToUpperInvariant());
            else window.Reload();
        }, 110);
        form.Toggle("Farben aus dem Hintergrund", "Akzente und Grundton folgen dem Bild. Die Auswahl oben ruht dann.", () => S.Theme.Adaptive.Accent, Set<bool>(section, (s, v) => s.Theme.Adaptive.Accent = v));
        form.Group("Glas und Schrift");
        form.Button("Liquid Glass", $"Material: {GlassMaterials.Name(S.Theme.Glass.Material)}", "Glas einstellen", () => window.Navigate("glass"));
        var installed = Fonts.SystemFontFamilies.Select(f => f.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string[] fonts = ["Segoe UI Variable Display", "Segoe UI", "Bahnschrift", "Yu Gothic UI", "Century Gothic", "Corbel", "Calibri", "Consolas"];
        form.Choice("Schrift für Überschriften und Uhr", null, fonts.Where(f => installed.Contains(f) || f == S.Theme.Font).Select(f => (f, f)).ToList(), () => S.Theme.Font, Set<string>(section, (s, v) => s.Theme.Font = v));
        return form.Root;
    }

    private UIElement Animations()
    {
        const SettingsSection section = SettingsSection.Animations;
        var form = new Form().Title("Animationen");
        if (!SystemParameters.ClientAreaAnimation) form.Group().Info("In Windows sind Animationseffekte abgeschaltet (Einstellungen > Barrierefreiheit > Visuelle Effekte). VortexUI richtet sich danach.");
        form.Group("Bewegung");
        form.Toggle("Animationen", null, () => S.Animations.Enabled, Set<bool>(section, (s, v) => s.Animations.Enabled = v));
        form.Slider("Geschwindigkeit", null, 0.5, 2, 0.1, () => S.Animations.Speed, Set<double>(section, (s, v) => s.Animations.Speed = v), v => $"{v:0.0}×");
        form.Segments("Startmenü", null, [(MenuAnimation.SlideFade, "Gleiten"), (MenuAnimation.Zoom, "Zoom"), (MenuAnimation.Fade, "Einblenden")], () => S.Animations.Menu, Set<MenuAnimation>(section, (s, v) => s.Animations.Menu = v));
        form.Toggle("Kacheln in Widgets beim Überfahren vergrößern", "Für die Leiste gibt es eigene Einstellungen", () => S.Animations.HoverEffects, Set<bool>(section, (s, v) => s.Animations.HoverEffects = v));
        form.Button("Taskleiste", "Bewegung, Form und Licht unter der Maus", "Taskbar Motion Settings", () => window.Navigate("taskmotion"));
        form.Button("Fenster", "Öffnen, Schließen und Minimieren von Programmen", "Window Motion Settings", () => window.Navigate("windowmotion"));
        PerformanceToggle(form);
        form.Group("Blütenblätter");
        form.Toggle("Fallende Blütenblätter", null, () => S.Desktop.Petals, Set<bool>(SettingsSection.Desktop, (s, v) => s.Desktop.Petals = v));
        form.Slider("Anzahl", null, 5, 80, 1, () => S.Desktop.PetalCount, Set<double>(SettingsSection.Desktop, (s, v) => s.Desktop.PetalCount = (int)v));
        form.Group("Ressourcen sparen");
        form.Toggle("Pausieren, wenn der Desktop verdeckt ist", "Hält Blütenblätter und Messungen hinter maximierten Fenstern und Spielen an", () => S.Animations.PauseWhenCovered, Set<bool>(section, (s, v) => s.Animations.PauseWhenCovered = v));
        form.Toggle("Im Akkubetrieb pausieren", null, () => S.Animations.PauseOnBattery, Set<bool>(section, (s, v) => s.Animations.PauseOnBattery = v));
        return form.Root;
    }

    // ---------------------------------------------------------------- Tastenkombinationen

    private UIElement Hotkeys()
    {
        const SettingsSection section = SettingsSection.Hotkeys;
        var form = new Form().Title("Tastenkombinationen", "Zum Ändern anklicken und neue Kombination drücken. Entf löscht die Belegung, Esc bricht ab.");
        form.Group("Notfall");
        string? Unique(string candidate, string self)
        {
            var h = S.Hotkeys;
            var others = new List<string> { h.Emergency, h.EditMode, h.NextLayout, h.NextWallpaper, h.OpenSettings };
            others.Remove(self);
            return others.Contains(candidate) ? "Diese Kombination ist schon belegt." : null;
        }
        form.HotkeyBox("Sofort zurück zu Windows", "Wird zusätzlich vom Wächterprozess überwacht. Kann nicht gelöscht werden.", () => S.Hotkeys.Emergency, Set<string>(section, (s, v) => s.Hotkeys.Emergency = v), c => Unique(c, S.Hotkeys.Emergency), optional: false);
        form.Group("Windows-Taste");
        form.Toggle("Windows-Taste öffnet VortexUI-Menü", "Aus: Es erscheint das originale Startmenü", () => S.Hotkeys.WinKeyOpensMenu, Set<bool>(section, (s, v) => s.Hotkeys.WinKeyOpensMenu = v));
        form.Toggle("Win+D zeigt den VortexUI-Desktop", null, () => S.Hotkeys.WinDShowsDesktop, Set<bool>(section, (s, v) => s.Hotkeys.WinDShowsDesktop = v));
        form.Toggle("Win+1 bis Win+9 für angeheftete Programme", null, () => S.Hotkeys.WinDigitsLaunchPins, Set<bool>(section, (s, v) => s.Hotkeys.WinDigitsLaunchPins = v));
        form.Group("VortexUI");
        form.HotkeyBox("Desktop bearbeiten", null, () => S.Hotkeys.EditMode, Set<string>(section, (s, v) => s.Hotkeys.EditMode = v), c => Unique(c, S.Hotkeys.EditMode), optional: true);
        form.HotkeyBox("Nächstes Layout", null, () => S.Hotkeys.NextLayout, Set<string>(section, (s, v) => s.Hotkeys.NextLayout = v), c => Unique(c, S.Hotkeys.NextLayout), optional: true);
        form.HotkeyBox("Nächster Hintergrund", null, () => S.Hotkeys.NextWallpaper, Set<string>(section, (s, v) => s.Hotkeys.NextWallpaper = v), c => Unique(c, S.Hotkeys.NextWallpaper), optional: true);
        form.HotkeyBox("Einstellungen öffnen", null, () => S.Hotkeys.OpenSettings, Set<string>(section, (s, v) => s.Hotkeys.OpenSettings = v), c => Unique(c, S.Hotkeys.OpenSettings), optional: true);
        form.Group().Info("Ist ein Fenster mit Administratorrechten im Vordergrund (z. B. der Task-Manager), gibt Windows Tasten nicht an VortexUI weiter. Die Windows-Taste öffnet dann das originale Startmenü.");
        return form.Root;
    }

    // ---------------------------------------------------------------- Monitore, Systemintegration

    private UIElement MonitorPage()
    {
        const SettingsSection section = SettingsSection.Monitors;
        var form = new Form().Title("Monitore").Group("Angeschlossen");
        foreach (var m in Monitors.GetAll())
        {
            var text = $"{m.Bounds.Width} × {m.Bounds.Height}, Skalierung {m.Scale * 100:0} %{(m.IsPrimary ? ", Hauptmonitor" : "")}";
            var name = $"{m.DeviceName.Replace(@"\\.\DISPLAY", "Monitor ")} · {m.FriendlyName}";
            if (m.IsPrimary) form.Row(name, text, Key("Immer aktiv"));
            else form.Toggle(name, text, () => !S.Monitors.Disabled.Contains(m.Key), v => host.Settings.Update(section, s => { s.Monitors.Disabled.Remove(m.Key); if (!v) s.Monitors.Disabled.Add(m.Key); }));
        }
        form.Group("Verteilung");
        form.Toggle("Taskleiste auf allen Monitoren", null, () => S.Monitors.TaskbarOnAll, Set<bool>(section, (s, v) => s.Monitors.TaskbarOnAll = v));
        form.Segments("Startmenü öffnet sich", null, [(MenuMonitor.Mouse, "Bei der Maus"), (MenuMonitor.Primary, "Auf dem Hauptmonitor")], () => S.Monitors.Menu, Set<MenuMonitor>(section, (s, v) => s.Monitors.Menu = v));
        form.Group().Info("Widgets merken sich ihren Monitor. Ist er nicht angeschlossen, bleiben sie gespeichert und erscheinen wieder, sobald er da ist. Auf Monitoren ohne VortexUI bleibt auch die Windows-Taskleiste ausgeblendet, solange VortexUI aktiv ist.");
        return form.Root;
    }

    private UIElement Integration()
    {
        const SettingsSection section = SettingsSection.Integration;
        var form = new Form().Title("Systemintegration", "Windows bleibt vollständig nutzbar. Alle Werkzeuge findest du auch im Startmenü unter „System“ und per Rechtsklick auf das Startsymbol.");
        form.Group("Einbindung");
        form.Toggle("Symbole des Infobereichs übernehmen", "Liest mit, welche Symbole Programme anmelden, und reicht alles an Windows weiter", () => S.Integration.TrayIcons, Set<bool>(section, (s, v) => s.Integration.TrayIcons = v));
        form.Toggle("Dateien in der Suche", "Nutzt den Windows-Suchindex", () => S.Integration.FileSearch, Set<bool>(section, (s, v) => s.Integration.FileSearch = v));
        form.Toggle("Verlauf von Windows für „Zuletzt verwendet“", "Liest lokal, welche Programme du zuletzt gestartet hast. Nichts verlässt den PC.", () => S.Integration.WindowsRecents, Set<bool>(section, (s, v) => s.Integration.WindowsRecents = v));
        form.Group("Windows-Werkzeuge");
        var links = new TilePanel { MinTileWidth = 200, TileHeight = 42, Gap = 6 };
        foreach (var link in SystemLinks.Main)
        {
            var icon = Ui.Glyph(link.Glyph, 15, "AccentBrightBrush");
            icon.Width = 20;
            var b = Ui.Button(Ui.Row(11, icon, Ui.Text(link.Name, 13)), link.Open, "GhostButton");
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            links.Children.Add(b);
        }
        form.Custom(links);
        form.Button("Originales Startmenü", "Öffnet das Windows-Startmenü, ohne VortexUI zu beenden", "Öffnen", () => KeyboardHook.SendWinCombo());
        return form.Root;
    }

    // ---------------------------------------------------------------- Wiederherstellung

    private UIElement Recovery()
    {
        const SettingsSection section = SettingsSection.Recovery;
        var form = new Form().Title("Wiederherstellung");
        form.Group("Zustand");
        void Status(string label, bool ok, string text) => form.Row(label, null, Ui.Row(8, Ui.Glyph(ok ? "\uE73E" : "\uE7BA", 13, ok ? "AccentBrightBrush" : "DangerBrush"), Ui.Text(text, 13, "TextDimBrush")));
        var guard = Process.GetProcessesByName("VortexGuard").Length > 0;
        Status("Wächterprozess", guard || !host.IsActive, guard ? "Läuft" : host.IsActive ? "Läuft nicht" : "Startet beim Aktivieren");
        Status("Windows-Explorer", ExplorerTaskbar.ExplorerIsShell(), ExplorerTaskbar.ExplorerIsShell() ? "Läuft als Windows-Shell" : "Läuft nicht");
        Status("Windows-Taskleiste", host.IsActive || ExplorerTaskbar.AnyVisible(), ExplorerTaskbar.AnyVisible() ? "Sichtbar" : host.IsActive ? "Von VortexUI ausgeblendet" : "Nicht sichtbar");

        form.Group("Sofort zurück zu Windows");
        form.Row("Notfall-Tastenkombination", "Beendet VortexUI, auch wenn es nicht mehr reagiert", Key(Display(S.Hotkeys.Emergency)));
        form.Button("Windows-Taskleiste wiederherstellen", "Nimmt die Desktop-Ersetzung zurück, dieses Fenster bleibt offen", "Wiederherstellen", () => { if (host.IsActive) host.Deactivate(); else ExplorerTaskbar.Restore(); window.Reload(); });
        form.Button("VortexUI beenden", null, "Beenden", host.Exit, "DangerButton");

        form.Group("Bei Problemen");
        form.Choice("Nach einem Absturz", "Die Windows-Taskleiste wird in jedem Fall wiederhergestellt", [(CrashAction.SafeMode, "Sicher neu starten"), (CrashAction.Full, "Wieder aktivieren"), (CrashAction.None, "Nichts starten")], () => S.Recovery.AfterCrash, Set<CrashAction>(section, (s, v) => s.Recovery.AfterCrash = v));
        form.Toggle("Eingefrorene Oberfläche erkennen", "Der Wächter beendet VortexUI, wenn es nicht mehr reagiert", () => S.Recovery.DetectHang, Set<bool>(section, (s, v) => s.Recovery.DetectHang = v));
        form.Slider("Eingreifen nach", null, 15, 120, 5, () => S.Recovery.HangTimeoutSeconds, Set<double>(section, (s, v) => s.Recovery.HangTimeoutSeconds = (int)v), v => $"{v:0} s");
        form.Toggle("Nächster Start im sicheren Modus", "Auch möglich: Umschalttaste beim Start gedrückt halten", () => S.Recovery.SafeStartNext, Set<bool>(section, (s, v) => s.Recovery.SafeStartNext = v));

        form.Group("Zurücksetzen");
        form.Button("Einstellungen zurücksetzen", "Layouts und Widget-Inhalte bleiben erhalten", "Zurücksetzen", () =>
        {
            if (VxDialog.Confirm("Einstellungen zurücksetzen?", "Design, Leiste, Startmenü, Anheftungen und Tastenkombinationen werden auf den Auslieferungszustand gesetzt.", "Zurücksetzen", danger: true)) { host.Settings.ResetSettings(); Pins.EnsureDefaults(host.Settings); if (host.IsActive) { host.Bars.Refresh(); host.Menu?.Refresh(); } window.Reload(); }
        }, "DangerButton");
        form.Button("Layouts zurücksetzen", "Löscht alle eigenen Layouts samt Notizen und Aufgaben", "Zurücksetzen", () =>
        {
            if (VxDialog.Confirm("Layouts zurücksetzen?", "Alle Layouts, Notizen und To-Do-Listen werden gelöscht und durch die Standardlayouts ersetzt.", "Löschen", danger: true)) { host.Settings.ResetLayouts(); window.Reload(); }
        }, "DangerButton");
        form.Button("Protokolle", VortexPaths.Logs, "Öffnen", () => { Directory.CreateDirectory(VortexPaths.Logs); Launcher.Open(VortexPaths.Logs); });
        form.Group().Info("Letzte Rückfallebene ohne VortexUI: Mit Strg+Umschalt+Esc den Task-Manager öffnen und dort „Windows-Explorer“ neu starten. Auch der Aufruf „VortexUI.exe --restore“ beendet alles und holt die Taskleiste zurück.");
        return form.Root;
    }
}

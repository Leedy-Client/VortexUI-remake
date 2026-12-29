using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;

namespace VortexUI.App;

/// <summary>Kleiner Monitor mit dem aktuellen Hintergrund und einer Glasprobe. Ziehen verschiebt den Bildausschnitt.</summary>
public sealed class WallpaperPreview : Border
{
    private readonly VortexHost _host;
    private readonly GlassPanel _sample = new() { ShowShadow = true, Width = 210, Height = 86, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(22) };
    private readonly Border _dim = new() { Background = Brushes.Black, IsHitTestVisible = false };
    private readonly MonitorDevice _monitor;
    private WallpaperFrame? _frame;
    private Point? _grab;
    private double _fx, _fy;

    public WallpaperPreview(VortexHost host)
    {
        _host = host;
        _monitor = host.Desktop.Windows.FirstOrDefault()?.Monitor ?? Monitors.GetAll().First();
        Cursor = Cursors.SizeAll;
        ClipToBounds = true;
        this.Res(CornerRadiusProperty, "ItemRadius");
        _dim.Res(CornerRadiusProperty, "ItemRadius");
        this.ToolTip = "Ziehen verschiebt den Ausschnitt";
        var text = Ui.Column(2, Ui.Text("21:45", 25, weight: FontWeights.SemiBold), Ui.Text("So wirkt Glas auf diesem Bild", 11.5, "TextDimBrush"));
        text.VerticalAlignment = VerticalAlignment.Center;
        text.Margin = new Thickness(18, 0, 14, 0);
        _sample.Child = text;
        Child = new Grid { Children = { _dim, _sample } };
        SizeChanged += (_, e) => { if (e.WidthChanged) Height = Math.Min(400, e.NewSize.Width * _monitor.HeightDip / _monitor.WidthDip); Place(); };
        Loaded += (_, _) => { host.Wallpaper.Changed += Load; host.Settings.Changed += OnSettings; Load(); };
        Unloaded += (_, _) => { host.Wallpaper.Changed -= Load; host.Settings.Changed -= OnSettings; };
    }

    private void OnSettings(SettingsSection section) => Place();

    private async void Load()
    {
        if (await _host.Wallpaper.GetAsync(_monitor) is not { } frame) return;
        _frame = frame;
        Background = Paint.Picture(frame.Image);
        Place();
    }

    private void Place()
    {
        if (_frame is null || ActualWidth < 10 || double.IsNaN(Height)) return;
        _dim.Opacity = _host.Settings.Current.Desktop.Dim;
        var stats = _frame.Map.Analyze(new Box(22 / ActualWidth, (Height - 108) / Height, 210 / ActualWidth, 86 / Height));
        var theme = _host.Settings.Current.Theme;
        var look = AdaptiveEngine.Decide(stats, theme.Glass, _host.Theme.Panel.ToRgb(), theme.GlassOpacity, theme.Adaptive);
        _sample.Look = look;
        _host.Theme.ApplyLook(_sample.Resources, look.DarkText);
        _sample.SetBackdrop(_frame, new Rect(0, 0, ActualWidth, Height), new Point(22, Height - 108));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var a = _host.Settings.Current.Desktop.Adjust;
        (_grab, _fx, _fy) = (e.GetPosition(this), a.FocusX, a.FocusY);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_grab is not { } start) return;
        var p = e.GetPosition(this);
        _host.Settings.Update(SettingsSection.Desktop, s =>
        {
            s.Desktop.Adjust.FocusX = Math.Clamp(_fx - (p.X - start.X) / ActualWidth * 1.4, 0, 1);
            s.Desktop.Adjust.FocusY = Math.Clamp(_fy - (p.Y - start.Y) / ActualHeight * 1.4, 0, 1);
        });
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { _grab = null; ReleaseMouseCapture(); }
}

public sealed partial class SettingsPages
{
    private static readonly (string Name, Action<ImageAdjust> Apply)[] Moods =
    [
        ("Original", _ => { }),
        ("Nacht", a => { a.Brightness = -0.28; a.Contrast = 0.1; a.Warmth = -0.2; a.Vignette = 0.45; }),
        ("Kino", a => { a.Contrast = 0.22; a.Saturation = -0.12; a.Warmth = 0.12; a.Vignette = 0.5; }),
        ("Sakura", a => { a.Tint = "#FF5C9E"; a.TintStrength = 0.24; a.Saturation = 0.1; a.Warmth = 0.1; }),
        ("Violett", a => { a.Tint = "#7A3BFF"; a.TintStrength = 0.38; a.Brightness = -0.08; a.Vignette = 0.3; }),
        ("Schwarzweiß", a => { a.Saturation = -1; a.Contrast = 0.12; a.Vignette = 0.25; }),
        ("Traum", a => { a.Blur = 0.45; a.Brightness = 0.05; a.Saturation = 0.15; }),
    ];

    private UIElement Background()
    {
        const SettingsSection section = SettingsSection.Desktop;
        var form = new Form().Title("Hintergrund", Os.Pick("Bilder, Videos", "Bilder") + " und ihre Darstellung. Änderungen erscheinen sofort auf dem Desktop.");
        form.Group("Vorschau").Custom(new WallpaperPreview(host), 10);

        form.Group("Quelle");
        form.Segments("Art", null, [(WallpaperMode.Theme, "Theme"), (WallpaperMode.Single, "Bild"), .. Os.IsMac ? [] : new[] { (WallpaperMode.Video, "Video") }, (WallpaperMode.Slideshow, "Diashow")], () => S.Desktop.Mode, v =>
        {
            if (v == WallpaperMode.Single && !File.Exists(S.Desktop.WallpaperPath) && !PickSingle()) { window.Reload(); return; }
            host.Settings.Update(section, s => s.Desktop.Mode = v);
            window.Reload();
        });
        switch (S.Desktop.Mode)
        {
            case WallpaperMode.Theme: form.Custom(PresetGallery()); break;
            case WallpaperMode.Single:
                form.Button("Bild", S.Desktop.WallpaperPath, "Auswählen …", () => { if (PickSingle()) window.Reload(); });
                break;
            case WallpaperMode.Video:
                var isUrl = WebAddress.LooksLikeUrl(S.Desktop.VideoSource);
                form.Button("Videodatei", isUrl || string.IsNullOrEmpty(S.Desktop.VideoSource) ? "MP4 mit H.264 läuft überall. MOV, WMV, MKV, WEBM und AVI, soweit Windows den Codec hat." : S.Desktop.VideoSource, "Auswählen …", () =>
                {
                    if (PickVideo() is { } file) { host.Settings.Update(section, s => s.Desktop.VideoSource = file); window.Reload(); }
                });
                AddressRow(form, "Internetadresse", "YouTube-Video oder direkter Link auf eine Videodatei. Für YouTube gelten dessen Nutzungsbedingungen, siehe „Rechtliches“.", () => isUrl ? S.Desktop.VideoSource! : "", v => host.Settings.Update(section, s => s.Desktop.VideoSource = v));
                if (isUrl) form.Info(WebAddress.ForWallpaper(S.Desktop.VideoSource, out _)?.Kind == WebKind.YouTube
                    ? "YouTube läuft im offiziellen eingebetteten Player. Dessen Regeln verbieten, ihn zu verdecken oder zu verändern: Bedienelemente und Werbung bleiben sichtbar, Bildkorrekturen wirken nicht. YouTube sieht dabei deine IP-Adresse."
                    : "Das Video wird direkt vom angegebenen Server abgespielt und nicht gespeichert.");
                break;
            default:
                form.Button("Einzelne Dateien", $"{S.Desktop.Slideshow.Count} ausgewählt, " + Os.Pick("Bilder und Videos", "Bilder"), "Hinzufügen …", () =>
                {
                    var dialog = new OpenFileDialog { Multiselect = true, Title = "Dateien für die Diashow", Filter = $"Bilder und Videos|{Pattern([.. WallpaperService.Extensions, .. WallpaperService.VideoExtensions])}" };
                    if (dialog.ShowDialog(window) != true) return;
                    host.Settings.Update(section, s => s.Desktop.Slideshow = [.. s.Desktop.Slideshow.Union(dialog.FileNames)]);
                    window.Reload();
                });
                if (S.Desktop.Slideshow.Count > 0) form.Button("Auswahl leeren", null, "Leeren", () => { host.Settings.Update(section, s => s.Desktop.Slideshow.Clear()); window.Reload(); });
                form.Button("Ordner", S.Desktop.SlideshowFolder ?? "Kein Ordner gewählt", "Auswählen …", () =>
                {
                    var dialog = new OpenFolderDialog { Title = "Ordner für die Diashow" };
                    if (dialog.ShowDialog(window) != true) return;
                    host.Settings.Update(section, s => s.Desktop.SlideshowFolder = dialog.FolderName);
                    window.Reload();
                });
                form.Slider("Wechsel alle", null, 1, 120, 1, () => S.Desktop.IntervalMinutes, Set<double>(section, (s, v) => s.Desktop.IntervalMinutes = v), v => $"{v:0} Min");
                form.Toggle("Zufällige Reihenfolge", null, () => S.Desktop.Shuffle, Set<bool>(section, (s, v) => s.Desktop.Shuffle = v));
                form.Button("Jetzt wechseln", null, "Nächster Hintergrund", host.Wallpaper.Next);
                break;
        }

        PerMonitor(form);
        if (!Os.IsMac && (S.Desktop.Mode is WallpaperMode.Video or WallpaperMode.Slideshow || S.Desktop.PerMonitor.Count > 0)) VideoOptions(form);

        form.Group("Darstellung");
        form.Segments("Anpassung", null, [(WallpaperFit.Fill, "Ausfüllen"), (WallpaperFit.Fit, "Ganz zeigen"), (WallpaperFit.Stretch, "Strecken"), (WallpaperFit.Center, "Originalgröße")], () => S.Desktop.Fit, Set<WallpaperFit>(section, (s, v) => s.Desktop.Fit = v));
        form.Slider("Zoom", "Den Ausschnitt verschiebst du oben in der Vorschau", 1, 3, 0.05, () => S.Desktop.Adjust.Zoom, Set<double>(section, (s, v) => s.Desktop.Adjust.Zoom = v), v => $"{v * 100:0} %");
        form.Slider("Abdunkeln", "Verbessert die Lesbarkeit auf hellen Bildern", 0, 0.8, 0.05, () => S.Desktop.Dim, Set<double>(section, (s, v) => s.Desktop.Dim = v), Percent);

        form.Group("Bildstimmung");
        var moods = new WrapPanel();
        foreach (var (name, apply) in Moods)
        {
            var b = Ui.Button(name, () =>
            {
                host.Settings.Update(section, s => { var old = s.Desktop.Adjust; var next = new ImageAdjust { Zoom = old.Zoom, FocusX = old.FocusX, FocusY = old.FocusY }; apply(next); s.Desktop.Adjust = next; });
                form.Refresh();
            });
            b.Margin = new Thickness(0, 0, 8, 0);
            moods.Children.Add(b);
        }
        form.Custom(moods);
        void Adjust(string label, double min, Func<ImageAdjust, double> get, Action<ImageAdjust, double> set) =>
            form.Slider(label, null, min, 1, 0.02, () => get(S.Desktop.Adjust), Set<double>(section, (s, v) => set(s.Desktop.Adjust, Math.Abs(v) < 0.005 ? 0 : v)), v => min < 0 ? $"{v * 100:+0;-0;0}" : Percent(v));
        Adjust("Helligkeit", -1, a => a.Brightness, (a, v) => a.Brightness = v);
        Adjust("Kontrast", -1, a => a.Contrast, (a, v) => a.Contrast = v);
        Adjust("Sättigung", -1, a => a.Saturation, (a, v) => a.Saturation = v);
        Adjust("Wärme", -1, a => a.Warmth, (a, v) => a.Warmth = v);
        Adjust("Unschärfe", 0, a => a.Blur, (a, v) => a.Blur = v);
        Adjust("Vignette", 0, a => a.Vignette, (a, v) => a.Vignette = v);
        Adjust("Einfärben", 0, a => a.TintStrength, (a, v) => a.TintStrength = v);
        form.Color("Farbe zum Einfärben", null, () => S.Desktop.Adjust.Tint, Set<string>(section, (s, v) => s.Desktop.Adjust.Tint = v));

        form.Group("Widgets an den Hintergrund anpassen");
        AdaptiveOptions(form);
        return form.Root;
    }

    private void AdaptiveOptions(Form form)
    {
        const SettingsSection theme = SettingsSection.Theme;
        form.Toggle("Textfarbe", "Auf hellen Stellen wird die Schrift dunkel", () => S.Theme.Adaptive.Text, Set<bool>(theme, (s, v) => s.Theme.Adaptive.Text = v));
        form.Toggle("Transparenz", "Glas wird nur so weit dichter, wie es für lesbaren Text nötig ist", () => S.Theme.Adaptive.Opacity, Set<bool>(theme, (s, v) => s.Theme.Adaptive.Opacity = v));
        form.Toggle("Glasfarbe", "Jedes Widget nimmt die Farbe auf, über der es liegt", () => S.Theme.Adaptive.Tint, Set<bool>(theme, (s, v) => s.Theme.Adaptive.Tint = v));
        form.Toggle("Material", "Wählt je nach Helligkeit und Unruhe des Bildes ein passendes Glas", () => S.Theme.Adaptive.Material, Set<bool>(theme, (s, v) => s.Theme.Adaptive.Material = v));
        form.Toggle("Akzentfarbe", "Leitet Akzente und Grundton aus dem Hintergrund ab. Aus: Farben aus „Design“", () => S.Theme.Adaptive.Accent, Set<bool>(theme, (s, v) => s.Theme.Adaptive.Accent = v));
    }

    private static string Pattern(IEnumerable<string> extensions) => string.Join(';', extensions.Select(e => "*" + e));

    private string? PickVideo()
    {
        var dialog = new OpenFileDialog { Title = "Video auswählen", Filter = $"Videos|{Pattern(WallpaperService.VideoExtensions)}" };
        return dialog.ShowDialog(window) == true ? dialog.FileName : null;
    }

    /// <summary>Eingabezeile für Adressen mit sofortiger Prüfung und verständlicher Erklärung.</summary>
    private void AddressRow(Form form, string label, string hint, Func<string> get, Action<string> set)
    {
        var box = new TextBox { Width = 330, Text = get() };
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        var problem = Ui.Text("", 12.5, "DangerBrush");
        problem.TextWrapping = TextWrapping.Wrap;
        problem.Visibility = Visibility.Collapsed;
        void Commit()
        {
            var address = WebAddress.ForWallpaper(box.Text, out var why);
            problem.Text = why;
            problem.Visibility = address is null ? Visibility.Visible : Visibility.Collapsed;
            if (address is null) return;
            set(address.Uri.AbsoluteUri);
            window.Reload();
        }
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); };
        var line = Ui.Columns((Ui.Star, Ui.Column(2, Ui.Text(label, 13.5), Ui.Text(hint, 12, "TextFaintBrush").With(t => (t.TextWrapping, t.Margin) = (TextWrapping.Wrap, new Thickness(0, 0, 14, 0))))), (Ui.Auto, Ui.Row(8, box, Ui.Button("Prüfen und verwenden", Commit)).With(r => r.VerticalAlignment = VerticalAlignment.Center)));
        form.Custom(Ui.Column(6, line, problem), 14);
    }

    private void PerMonitor(Form form)
    {
        const SettingsSection section = SettingsSection.Desktop;
        var monitors = host.Desktop.Windows.Count > 0 ? [.. host.Desktop.Windows.Select(w => w.Monitor)] : Monitors.GetAll();
        form.Group("Eigener Hintergrund je Monitor");
        foreach (var m in monitors)
        {
            var own = S.Desktop.PerMonitor.GetValueOrDefault(m.Key);
            void Assign(string? value)
            {
                host.Settings.Update(section, s => { if (value is null) s.Desktop.PerMonitor.Remove(m.Key); else s.Desktop.PerMonitor[m.Key] = value; });
                window.Reload();
            }
            var pick = Ui.Button("Datei …", () =>
            {
                var dialog = new OpenFileDialog { Title = $"Hintergrund für {m.FriendlyName}", Filter = $"Bilder und Videos|{Pattern([.. WallpaperService.Extensions, .. WallpaperService.VideoExtensions])}" };
                if (dialog.ShowDialog(window) == true) Assign(dialog.FileName);
            });
            var link = Ui.Button("Adresse …", () =>
            {
                if (VxDialog.Prompt("Video aus dem Internet", "YouTube-Video oder direkter Link auf eine Videodatei:", WebAddress.LooksLikeUrl(own) ? own! : "https://") is not { } text) return;
                if (WebAddress.ForWallpaper(text, out var why) is { } address) Assign(address.Uri.AbsoluteUri); else VxDialog.Info("Diese Adresse geht nicht", why);
            });
            var row = Ui.Row(8, pick);
            if (!Os.IsMac) row.Children.Add(link);
            if (own is not null) row.Children.Add(Ui.Button("Zurücksetzen", () => Assign(null)));
            form.Row($"{m.DeviceName.Replace(@"\\.\DISPLAY", "Monitor ")} · {m.FriendlyName}", own is null ? "Wie oben gewählt" : WebAddress.LooksLikeUrl(own) ? own : Path.GetFileName(own), row);
        }
    }

    private void VideoOptions(Form form)
    {
        const SettingsSection section = SettingsSection.Desktop;
        form.Group("Videowiedergabe");
        var status = Ui.Text("", 13, "TextDimBrush");
        status.TextWrapping = TextWrapping.Wrap;
        status.MaxWidth = 420;
        void Show() => status.Text = host.Video.LastError ?? (!host.HasDesktop ? "Startet, sobald VortexUI aktiv ist" : host.Video.Blocked is { } why ? $"Pausiert: {why}" : host.Video.IsShowing ? "Läuft" : "Kein Video aktiv");
        Show();
        status.Loaded += (_, _) => host.Video.Changed += Show;
        status.Unloaded += (_, _) => host.Video.Changed -= Show;
        form.Row("Zustand", null, status);
        form.Toggle("Endlos wiederholen", null, () => S.Desktop.Video.Loop, Set<bool>(section, (s, v) => s.Desktop.Video.Loop = v));
        form.Toggle("Stumm", null, () => S.Desktop.Video.Muted, Set<bool>(section, (s, v) => s.Desktop.Video.Muted = v));
        form.Slider("Lautstärke", "Bei mehreren Videos ist nur das erste zu hören", 0, 1, 0.02, () => S.Desktop.Video.Volume, Set<double>(section, (s, v) => s.Desktop.Video.Volume = v), Percent);
        form.Segments("Leistung", "Ausgewogen: ohne Blütenblätter. Sparsam: zusätzlich Glas mit Standbild und langsamere Webseiten", [(VideoQuality.Best, "Beste Qualität"), (VideoQuality.Balanced, "Ausgewogen"), (VideoQuality.Saver, "Sparsam")], () => S.Desktop.Video.Quality, Set<VideoQuality>(section, (s, v) => s.Desktop.Video.Quality = v));
        form.Toggle("Lebendiges Glas", "Glasflächen zeigen das laufende Video statt eines Standbilds", () => S.Desktop.Video.LiveGlass, Set<bool>(section, (s, v) => s.Desktop.Video.LiveGlass = v));
        form.Segments("YouTube-Player", "Er darf nicht verdeckt werden", [(StreamLayout.FreeArea, "Freie Fläche"), (StreamLayout.Full, "Ganzer Bildschirm ohne Widgets")], () => S.Desktop.Video.Stream, Set<StreamLayout>(section, (s, v) => s.Desktop.Video.Stream = v));
        form.Toggle("Bei Vollbildprogrammen pausieren", "Spiele bekommen die volle Leistung", () => S.Desktop.Video.PauseFullscreen, Set<bool>(section, (s, v) => s.Desktop.Video.PauseFullscreen = v));
        form.Toggle("Bei hoher Systemlast pausieren", null, () => S.Desktop.Video.PauseOnLoad, Set<bool>(section, (s, v) => s.Desktop.Video.PauseOnLoad = v));
        form.Slider("Grenze für hohe Last", "CPU oder GPU, Mittel über 8 Sekunden", 40, 98, 1, () => S.Desktop.Video.LoadLimit, Set<double>(section, (s, v) => s.Desktop.Video.LoadLimit = v), v => $"{v:0} %");
        form.Toggle("Im Akkubetrieb pausieren", null, () => S.Desktop.Video.PauseOnBattery, Set<bool>(section, (s, v) => s.Desktop.Video.PauseOnBattery = v));
    }
}
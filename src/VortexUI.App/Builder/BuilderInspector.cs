using System.Globalization;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;

namespace VortexUI.App;

/// <summary>Rechte Seite des Builders: Eigenschaften der Auswahl oder, ohne Auswahl, des ganzen Widgets.</summary>
public sealed class BuilderInspector : Border
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");
    private readonly VortexHost _host;
    private readonly BuilderWindow _window;
    private readonly StackPanel _root = new() { Margin = new Thickness(16, 0, 12, 16) };
    private readonly List<Action> _numbers = [];
    private CustomWidget _widget = new();
    private List<CustomElement> _chosen = [];
    private TextBox? _text;
    private bool _loading;

    public BuilderInspector(VortexHost host, BuilderWindow window)
    {
        (_host, _window) = (host, window);
        Child = Ui.Scroll(_root);
    }

    public void UpdateNumbers() { _loading = true; foreach (var update in _numbers) update(); _loading = false; }
    public void FocusText() { if (_text is null) return; _text.Focus(); _text.SelectAll(); }

    public void Show(CustomWidget widget, List<CustomElement> chosen)
    {
        (_widget, _chosen) = (widget, chosen);
        _root.Children.Clear();
        _numbers.Clear();
        _text = null;
        if (chosen.Count == 0) ShowWidget();
        else if (chosen.Count == 1) ShowElement(chosen[0]);
        else { Title($"{chosen.Count} Elemente"); Arrange(); Slider("Deckkraft", 0.05, 1, 0.05, () => chosen[0].Opacity, v => { foreach (var e in chosen) e.Opacity = v; }, Percent); }
    }

    // ---------------------------------------------------------------- Widget

    private void ShowWidget()
    {
        var w = _widget;
        Title("Widget");
        Numbers(("Breite", () => w.Width, v => w.Width = Math.Clamp(v, CustomWidget.MinSize, CustomWidget.MaxSize)), ("Höhe", () => w.Height, v => w.Height = Math.Clamp(v, CustomWidget.MinSize, CustomWidget.MaxSize)));
        Group("Hintergrund");
        Choice("Art", [(BackgroundKind.Glass, "Glas"), (BackgroundKind.Color, "Farbe"), (BackgroundKind.Gradient, "Verlauf"), (BackgroundKind.Image, "Bild"), (BackgroundKind.None, "Durchsichtig")], () => w.Background, v => w.Background = v, rebuild: true);
        switch (w.Background)
        {
            case BackgroundKind.Glass:
                Choice("Glasmaterial", [("", "Wie im Design"), .. GlassMaterials.All.Select(m => (m.Id.ToString(), m.Name))], () => w.Material, v => w.Material = v);
                break;
            case BackgroundKind.Color:
                Color("Farbe", () => w.Color1, v => w.Color1 = v);
                break;
            case BackgroundKind.Gradient:
                Color("Anfang", () => w.Color1, v => w.Color1 = v);
                Color("Ende", () => w.Color2, v => w.Color2 = v);
                Slider("Richtung", 0, 360, 5, () => (w.Angle + 360) % 360, v => w.Angle = v, v => $"{v:0}°");
                break;
            case BackgroundKind.Image:
                Actions(Ui.Button(w.BackgroundImage.Length > 0 ? "Anderes Bild …" : "Bild wählen …", () => { if (PickImage() is { } name) { w.BackgroundImage = name; _window.Apply(""); } }, "CardButton"));
                break;
        }
        if (w.Background is not (BackgroundKind.Glass or BackgroundKind.None))
        {
            Slider("Deckkraft", 0, 1, 0.05, () => w.BackgroundOpacity, v => w.BackgroundOpacity = v, Percent);
            Slider("Runde Ecken", 0, 80, 1, () => w.Radius, v => w.Radius = v, Pixels);
        }
        Note($"Tipp: Element anklicken, um es zu bearbeiten. {Os.Control}+Klick wählt mehrere. Alt schaltet das Einrasten ab, Umschalt hält das Seitenverhältnis. Mausrad zoomt.");
    }

    // ---------------------------------------------------------------- Element

    private void ShowElement(CustomElement e)
    {
        Title(e.Kind switch { ElementKind.Text => "Text", ElementKind.Image => "Bild", ElementKind.Button => "Schaltfläche", ElementKind.Icon => "Symbol", ElementKind.Value => "Live-Wert", _ => "Form" });
        if (e.Kind is ElementKind.Text or ElementKind.Button) Text(e.Kind == ElementKind.Text ? "Text" : "Beschriftung", () => e.Text, v => e.Text = v, multiline: e.Kind == ElementKind.Text);
        if (e.Kind == ElementKind.Value)
        {
            Choice("Anzeigen", LiveValues.All, () => e.Value, v => e.Value = v);
            Text("Text davor", () => e.Text, v => e.Text = v);
            Note("{0} setzt den Wert mitten in den Text, z. B. „Es ist {0} Uhr“.");
        }
        if (e.Kind == ElementKind.Shape) Choice("Form", [(ShapeKind.Rectangle, "Rechteck"), (ShapeKind.Ellipse, "Ellipse"), (ShapeKind.Line, "Linie")], () => e.Shape, v => e.Shape = v, rebuild: true);
        if (e.Kind is ElementKind.Image or ElementKind.Button)
        {
            var pick = Ui.Button(e.Image.Length > 0 ? "Anderes Bild …" : "Bild wählen …", () => { if (PickImage() is { } name) { e.Image = name; _window.Apply(""); } }, "CardButton");
            if (e.Kind == ElementKind.Image) { Actions(pick); Toggle("Fläche füllen", () => e.Cover, v => e.Cover = v); }
            else
            {
                Row("Symbol", new GlyphField(e.Glyph, v => { e.Glyph = v; if (v.Length > 0) e.Image = ""; _window.Apply(""); }, optional: true));
                var buttons = new List<UIElement> { pick };
                if (e.Image.Length > 0) buttons.Add(Ui.Button("Bild entfernen", () => { e.Image = ""; _window.Apply(""); }, "GhostButton"));
                Actions([.. buttons]);
            }
        }
        if (e.Kind == ElementKind.Icon) Row("Symbol", new GlyphField(e.Glyph, v => { e.Glyph = v; _window.Apply("glyph"); }, optional: false));

        if (e.Kind is ElementKind.Text or ElementKind.Value or ElementKind.Button)
        {
            Group("Schrift");
            var fonts = Fonts.SystemFontFamilies.Select(f => f.Source).Order(StringComparer.CurrentCultureIgnoreCase).Select(f => (f, f));
            Choice("Schriftart", [("", "Wie im Design"), .. fonts], () => e.Font, v => e.Font = v);
            Slider("Größe", 8, 140, 1, () => e.FontSize, v => e.FontSize = v, Pixels);
            Toggle("Fett", () => e.Bold, v => e.Bold = v);
            Toggle("Kursiv", () => e.Italic, v => e.Italic = v);
            if (e.Kind != ElementKind.Button) Choice("Ausrichtung", [(TextAlign.Left, "Links"), (TextAlign.Center, "Mitte"), (TextAlign.Right, "Rechts")], () => e.Align, v => e.Align = v);
        }

        Group("Aussehen");
        if (e.Kind is not (ElementKind.Image or ElementKind.Shape)) Color(e.Kind == ElementKind.Icon ? "Symbolfarbe" : "Textfarbe", () => e.Color, v => e.Color = v, "Automatisch");
        if (e.Kind is ElementKind.Button or ElementKind.Shape) Color("Füllung", () => e.Fill, v => e.Fill = v, "Akzentfarbe");
        if (e.Kind == ElementKind.Icon) Color("Hintergrund", () => e.Fill, v => e.Fill = v, "Ohne");
        if (e.Kind is ElementKind.Button or ElementKind.Image or ElementKind.Icon || e is { Kind: ElementKind.Shape, Shape: ShapeKind.Rectangle })
            Slider("Runde Ecken", 0, Math.Max(20, Math.Ceiling(Math.Min(e.Width, e.Height) / 2)), 1, () => e.Radius, v => e.Radius = v, Pixels);
        Slider("Deckkraft", 0.05, 1, 0.05, () => e.Opacity, v => e.Opacity = v, Percent);

        Group("Beim Anklicken");
        Choice("Aktion", ElementActions.All.Select(a => (a.Action, a.Name)).ToList(), () => e.Action, v => { e.Action = v; if (v == ElementAction.OpenUrl && e.Target.Length == 0) e.Target = "https://"; }, rebuild: true);
        ShowTarget(e);

        Group("Lage");
        Numbers(("X", () => e.X, v => e.X = v), ("Y", () => e.Y, v => e.Y = v));
        Numbers(("Breite", () => e.Width, v => e.Width = Math.Clamp(v, 4, CustomWidget.MaxSize)), ("Höhe", () => e.Height, v => e.Height = Math.Clamp(v, 2, CustomWidget.MaxSize)));
        Slider("Drehung", -180, 180, 1, () => e.Rotation, v => e.Rotation = v, v => $"{v:0}°");
        Arrange();
    }

    private void ShowTarget(CustomElement e)
    {
        switch (e.Action)
        {
            case ElementAction.OpenUrl:
                Text("Adresse", () => e.Target, v => e.Target = v.Trim(), check: v => WebAddress.Parse(v, out var problem) is null ? problem : null);
                if (e.Kind == ElementKind.Button) Actions(Ui.Button("Symbol der Seite holen", async () =>
                {
                    if (WebAddress.Parse(e.Target, out var problem) is not { } address) { VxDialog.Info("Adresse nicht möglich", problem); return; }
                    if (await WebIcons.GetAsync(address.Uri) is { } file && _host.CustomWidgets.AddImage(file) is { } name) { e.Image = name; _window.Apply(""); }
                    else VxDialog.Info("Kein Symbol gefunden", $"{address.Host} liefert kein lesbares Symbol. Du kannst stattdessen ein eigenes Bild wählen.");
                }, "CardButton"));
                break;
            case ElementAction.OpenPath:
                Text("Pfad", () => e.Target, v => e.Target = v.Trim().Trim('"'));
                void Take(string target, string name)
                {
                    e.Target = target;
                    if (e.Kind == ElementKind.Button && e.Text is "" or "Öffnen" or "Klick mich") e.Text = name;
                    _window.Apply("");
                }
                Actions(Ui.Button("Datei …", () => { var d = new OpenFileDialog { Title = "Datei oder Programm wählen", DereferenceLinks = false }; if (d.ShowDialog(_window) == true) Take(d.FileName, Path.GetFileNameWithoutExtension(d.FileName)); }, "CardButton"),
                    Ui.Button("Ordner …", () => { var d = new OpenFolderDialog { Title = "Ordner wählen" }; if (d.ShowDialog(_window) == true) Take(d.FolderName, Path.GetFileName(d.FolderName.TrimEnd('\\'))); }, "CardButton"));
                var apps = AppCatalog.Apps.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                if (apps.Count > 0) Choice("Oder installierte App", apps.Select(a => (a.ShellPath, a.Name)).ToList(), () => e.Target, v => Take(v, apps.First(a => a.ShellPath == v).Name), rebuild: true);
                break;
            case ElementAction.SteamGame:
                var games = _host.Steam.Data?.Games.Where(g => g.Name.Length > 0).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList() ?? [];
                if (games.Count > 0) Choice("Spiel", games.Select(g => (g.AppId.ToString(), g.Name)).ToList(), () => e.Target, v => { e.Target = v; if (e.Kind == ElementKind.Button && e.Text is "" or "Klick mich") e.Text = games.First(g => g.AppId.ToString() == v).Name; }, rebuild: true);
                else Text("Steam-App-ID", () => e.Target, v => e.Target = new string([.. v.Where(char.IsDigit)]));
                break;
            case ElementAction.StartTimer:
                Text("Dauer", () => e.Target, v => e.Target = v.Trim(), check: v => TimerItem.TryParseDuration(v, out _) ? null : "Beispiele: 5 (Minuten), 1:30, 90s");
                break;
            case ElementAction.CopyText:
                Text("Text", () => e.Target, v => e.Target = v, multiline: true);
                break;
        }
    }

    private string? PickImage()
    {
        if (Form.PickImage(_window) is not { } file) return null;
        if (_host.CustomWidgets.AddImage(file) is { } name) return name;
        VxDialog.Info("Bild nicht lesbar", "Diese Datei lässt sich nicht als Bild öffnen.");
        return null;
    }

    // ---------------------------------------------------------------- Bausteine

    private static string Percent(double v) => $"{v * 100:0} %";
    private static string Pixels(double v) => $"{v:0} px";

    private void Title(string text) => _root.Children.Add(Ui.Text(text, 17, weight: FontWeights.SemiBold).With(t => t.Margin = new Thickness(0, 6, 0, 10)));
    private void Group(string text) => _root.Children.Add(Ui.Text(text, 12.5, "TextDimBrush", FontWeights.SemiBold).With(t => t.Margin = new Thickness(0, 18, 0, 6)));
    private void Note(string text) => _root.Children.Add(Ui.Text(text, 12, "TextFaintBrush").With(t => { t.TextWrapping = TextWrapping.Wrap; t.Margin = new Thickness(0, 10, 0, 0); }));

    private void Row(string label, FrameworkElement control, UIElement? right = null)
    {
        System.Windows.Automation.AutomationProperties.SetName(control, label);
        var head = Ui.Columns((Ui.Star, Ui.Text(label, 12, "TextDimBrush")), (Ui.Auto, right));
        head.Margin = new Thickness(0, 8, 0, 4);
        _root.Children.Add(head);
        _root.Children.Add(control);
    }

    private void Actions(params UIElement[] buttons)
    {
        var panel = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var button in buttons) { ((FrameworkElement)button).Margin = new Thickness(0, 0, 8, 4); panel.Children.Add(button); }
        _root.Children.Add(panel);
    }

    private void Text(string label, Func<string> get, Action<string> set, bool multiline = false, Func<string, string?>? check = null)
    {
        var box = new TextBox { Text = get(), AcceptsReturn = multiline, TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap, MaxLength = 2000 };
        if (multiline) { box.MinHeight = 66; box.MaxHeight = 160; box.VerticalContentAlignment = VerticalAlignment.Top; box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; }
        _text ??= box;
        var hint = Ui.Text("", 11.5, "TextFaintBrush");
        hint.TextWrapping = TextWrapping.Wrap;
        void Check() { hint.Text = check?.Invoke(box.Text) ?? ""; hint.Visibility = hint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }
        box.TextChanged += (_, _) => { if (_loading) return; set(box.Text); Check(); _window.Apply("text:" + label); };
        Row(label, box);
        if (check is not null) { Check(); _root.Children.Add(hint); }
    }

    private void Slider(string label, double min, double max, double step, Func<double> get, Action<double> set, Func<double, string> format)
    {
        var value = Ui.Text(format(get()), 12);
        var slider = new Slider { Minimum = min, Maximum = max, SmallChange = step, LargeChange = step * 5, TickFrequency = step, IsSnapToTickEnabled = true, Value = get() };
        // Höchstens alle 30 ms neu zeichnen, damit der Regler auch bei vielen Elementen flüssig läuft.
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        timer.Tick += (_, _) => { timer.Stop(); set(slider.Value); _window.Apply("regler:" + label); };
        slider.ValueChanged += (_, _) => { value.Text = format(slider.Value); if (!_loading && !timer.IsEnabled) timer.Start(); };
        _numbers.Add(() => { slider.Value = get(); value.Text = format(slider.Value); });
        Row(label, slider, value);
    }

    private void Choice<T>(string label, IReadOnlyList<(T Value, string Name)> options, Func<T> get, Action<T> set, bool rebuild = false)
    {
        var box = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 380 };
        foreach (var (_, name) in options) box.Items.Add(name);
        box.SelectedIndex = options.ToList().FindIndex(o => EqualityComparer<T>.Default.Equals(o.Value, get()));
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex < 0) return; set(options[box.SelectedIndex].Value); _window.Apply(rebuild ? "" : "wahl:" + label); };
        Row(label, box);
    }

    private void Color(string label, Func<string> get, Action<string> set, string? auto = null) =>
        Row(label, new ColorField(get(), v => { set(v); _window.Apply("farbe:" + label); }, auto));

    private void Toggle(string label, Func<bool> get, Action<bool> set)
    {
        var box = new CheckBox { IsChecked = get(), HorizontalAlignment = HorizontalAlignment.Right }.Res(StyleProperty, "Switch");
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        box.Click += (_, _) => { set(box.IsChecked == true); _window.Apply("schalter:" + label); };
        var row = Ui.Columns((Ui.Star, Ui.Text(label, 12.5)), (Ui.Auto, box));
        row.Margin = new Thickness(0, 9, 0, 0);
        _root.Children.Add(row);
    }

    private void Numbers(params (string Label, Func<double> Get, Action<double> Set)[] fields)
    {
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var (label, get, set) in fields)
        {
            var box = new TextBox { Text = get().ToString("0.#", German), MaxLength = 7 };
            System.Windows.Automation.AutomationProperties.SetName(box, label);
            void Take()
            {
                if (double.TryParse(box.Text.Replace('.', ','), NumberStyles.Float, German, out var v) && Math.Abs(v) < 5000 && Math.Abs(v - get()) > 0.04) { set(v); _window.Apply("zahl:" + label); }
                box.Text = get().ToString("0.#", German);
            }
            box.LostFocus += (_, _) => Take();
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Take(); box.SelectAll(); } };
            _numbers.Add(() => { if (!box.IsKeyboardFocused) box.Text = get().ToString("0.#", German); });
            var cell = Ui.Columns((new GridLength(44), Ui.Text(label, 12, "TextDimBrush")), (Ui.Star, box));
            cell.Margin = new Thickness(grid.ColumnDefinitions.Count > 0 ? 12 : 0, 0, 0, 0);
            Grid.SetColumn(cell, grid.ColumnDefinitions.Count);
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.Children.Add(cell);
        }
        _root.Children.Add(grid);
    }

    private void Arrange()
    {
        Group("Ausrichten und Ebene");
        Actions(Ui.Row(2, Ui.Icon("\uE8E4", () => _window.Align(0, null), "Links", 14, 34), Ui.Icon("\uE8E3", () => _window.Align(0.5, null), "Waagerecht mittig", 14, 34), Ui.Icon("\uE8E2", () => _window.Align(1, null), "Rechts", 14, 34),
            Ui.Icon("\uE74A", () => _window.Align(null, 0), "Oben", 14, 34), Ui.Icon("\uECE9", () => _window.Align(null, 0.5), "Senkrecht mittig", 14, 34), Ui.Icon("\uE74B", () => _window.Align(null, 1), "Unten", 14, 34)));
        Actions(Ui.Row(2, Ui.Icon("\uE70E", () => _window.MoveLayer(1), "Eine Ebene nach vorn", 12, 34), Ui.Icon("\uE70D", () => _window.MoveLayer(-1), "Eine Ebene nach hinten", 12, 34),
            Ui.Icon("\uE8C8", _window.DuplicateSelection, $"Duplizieren ({Os.Control}+D)", 14, 34), Ui.Icon("\uE74D", _window.DeleteSelection, "Löschen (Entf)", 14, 34)));
    }
}

using System.Windows.Input;
using Microsoft.Win32;

namespace VortexUI.App;

/// <summary>Baukasten für Einstellungsseiten und Widget-Optionen: jede Zeile liest und schreibt direkt einen echten Wert.</summary>
public sealed class Form
{
    private StackPanel? _group;
    private readonly List<Action> _refresh = [];

    public StackPanel Root { get; } = new() { Margin = new Thickness(0, 0, 10, 20) };

    /// <summary>Liest alle Zeilen neu ein, z. B. nach einem Themenwechsel.</summary>
    public void Refresh() { foreach (var action in _refresh) action(); }

    public Form Title(string title, string? subtitle = null)
    {
        Root.Children.Add(Ui.Text(title, 26, weight: FontWeights.SemiBold));
        if (subtitle is not null)
        {
            var text = Ui.Text(subtitle, 13, "TextDimBrush");
            text.TextWrapping = TextWrapping.Wrap;
            text.Margin = new Thickness(0, 4, 0, 0);
            Root.Children.Add(text);
        }
        return this;
    }

    public Form Group(string? name = null)
    {
        if (name is not null)
        {
            var label = Ui.Text(name, 13, "TextDimBrush", FontWeights.SemiBold);
            label.Margin = new Thickness(2, 22, 0, 8);
            Root.Children.Add(label);
        }
        _group = new StackPanel();
        var card = Ui.Card(_group, 0);
        if (name is null) card.Margin = new Thickness(0, 16, 0, 0);
        Root.Children.Add(card);
        return this;
    }

    public Form Row(string label, string? hint, FrameworkElement control)
    {
        if (_group is null) Group();
        if (_group!.Children.Count > 0) _group.Children.Add(Ui.Divider(0));
        var text = Ui.Column(2, Ui.Text(label, 13.5));
        if (hint is not null)
        {
            var h = Ui.Text(hint, 12, "TextFaintBrush");
            h.TextWrapping = TextWrapping.Wrap;
            text.Children.Add(h);
        }
        text.VerticalAlignment = VerticalAlignment.Center;
        control.VerticalAlignment = VerticalAlignment.Center;
        control.HorizontalAlignment = HorizontalAlignment.Right;
        control.Margin = new Thickness(18, 0, 0, 0);
        System.Windows.Automation.AutomationProperties.SetName(control, label);
        var grid = Ui.Columns((Ui.Star, text), (Ui.Auto, control));
        grid.Margin = new Thickness(16, 11, 16, 11);
        grid.MinHeight = 34;
        _group.Children.Add(grid);
        return this;
    }

    /// <summary>Kennzeichnet die letzte Zeile: gesperrt mit Begründung oder nur mit einem ehrlichen Zusatz.</summary>
    public Form Limit(bool blocked, string? note)
    {
        if (_group?.Children.OfType<Grid>().LastOrDefault() is not { Children: [StackPanel text, FrameworkElement control] }) return this;
        if (blocked) (control.IsEnabled, control.Opacity, text.Opacity) = (false, 0.35, 0.75);
        if (note is null) return this;
        if (text.Children.Count > 1) text.Children.RemoveAt(1);
        var line = Ui.Text(blocked ? "Hier nicht möglich: " + note : note, 12, "TextFaintBrush");
        (line.TextWrapping, line.Margin) = (TextWrapping.Wrap, new Thickness(0, 2, 0, 0));
        text.Children.Add(line);
        return this;
    }

    public Form Custom(UIElement element, double margin = 12)
    {
        if (_group is null) Group();
        if (_group!.Children.Count > 0) _group.Children.Add(Ui.Divider(0));
        _group.Children.Add(new Border { Child = element, Margin = new Thickness(margin) });
        return this;
    }

    public Form Info(string text)
    {
        var block = Ui.Text(text, 12.5, "TextDimBrush");
        block.TextWrapping = TextWrapping.Wrap;
        block.LineHeight = 19;
        return Custom(block, 16);
    }

    public Form Toggle(string label, string? hint, Func<bool> get, Action<bool> set)
    {
        var box = new CheckBox().Res(FrameworkElement.StyleProperty, "Switch");
        var loading = false;
        void Load() { loading = true; box.IsChecked = get(); loading = false; }
        Load();
        _refresh.Add(Load);
        box.Checked += (_, _) => { if (!loading) set(true); };
        box.Unchecked += (_, _) => { if (!loading) set(false); };
        return Row(label, hint, box);
    }

    public Form Slider(string label, string? hint, double min, double max, double step, Func<double> get, Action<double> set, Func<double, string>? format = null)
    {
        format ??= v => v.ToString("0");
        var slider = new Slider { Minimum = min, Maximum = max, Width = 210, SmallChange = step, LargeChange = step * 5, TickFrequency = step, IsSnapToTickEnabled = true };
        var value = Ui.Text("", 12.5, "TextDimBrush");
        value.Width = 58;
        value.TextAlignment = TextAlignment.Right;
        var loading = false;
        void Load() { loading = true; slider.Value = get(); value.Text = format!(slider.Value); loading = false; }
        Load();
        _refresh.Add(Load);
        // Während des Ziehens höchstens alle 40 ms anwenden, damit die Vorschau flüssig bleibt.
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        timer.Tick += (_, _) => { timer.Stop(); set(slider.Value); };
        slider.ValueChanged += (_, _) =>
        {
            value.Text = format!(slider.Value);
            if (!loading && !timer.IsEnabled) timer.Start();
        };
        System.Windows.Automation.AutomationProperties.SetName(slider, label);
        return Row(label, hint, Ui.Row(6, slider, value));
    }

    public Form Choice<T>(string label, string? hint, IReadOnlyList<(T Value, string Name)> options, Func<T> get, Action<T> set)
    {
        var box = new ComboBox();
        foreach (var (_, name) in options) box.Items.Add(name);
        var loading = false;
        void Load()
        {
            loading = true;
            box.SelectedIndex = options.ToList().FindIndex(o => EqualityComparer<T>.Default.Equals(o.Value, get()));
            loading = false;
        }
        Load();
        _refresh.Add(Load);
        box.SelectionChanged += (_, _) => { if (!loading && box.SelectedIndex >= 0) set(options[box.SelectedIndex].Value); };
        return Row(label, hint, box);
    }

    private static int _segmentGroup;

    public Form Segments<T>(string label, string? hint, IReadOnlyList<(T Value, string Name)> options, Func<T> get, Action<T> set)
    {
        var panel = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var buttons = new List<RadioButton>();
        var group = $"seg{_segmentGroup++}";
        var loading = false;
        foreach (var (value, name) in options)
        {
            var button = new RadioButton { Content = name, GroupName = group }.Res(FrameworkElement.StyleProperty, "Segment");
            button.Checked += (_, _) => { if (!loading) set(value); };
            buttons.Add(button);
            panel.Children.Add(button);
        }
        void Load()
        {
            loading = true;
            for (var i = 0; i < options.Count; i++) buttons[i].IsChecked = EqualityComparer<T>.Default.Equals(options[i].Value, get());
            loading = false;
        }
        Load();
        _refresh.Add(Load);
        var frame = new Border { Child = panel, Padding = new Thickness(3), CornerRadius = new CornerRadius(10), MaxWidth = 460 }.Res(Border.BackgroundProperty, "CardBrush");
        return Row(label, hint, frame);
    }

    public Form Button(string label, string? hint, string text, Action click, string style = "CardButton") =>
        Row(label, hint, Ui.Button(text, click, style));

    public Form TextBox(string label, string? hint, Func<string> get, Action<string> set, double width = 240)
    {
        var box = new TextBox { Width = width, Text = get() };
        _refresh.Add(() => box.Text = get());
        box.LostFocus += (_, _) => { if (box.Text != get()) set(box.Text); };
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) set(box.Text); };
        return Row(label, hint, box);
    }

    public static readonly string[] Palette =
        ["#A63BFF", "#7C4DFF", "#4D8DFF", "#22B8F0", "#2FD6A3", "#8BD33F", "#FFC53D", "#FF8A3D", "#FF5B6E", "#FF5C9E", "#FF4FD8", "#C9B8FF"];

    /// <param name="auto">Bietet zusätzlich „Akzentfarbe“ an. Gespeichert wird dann ein leerer Wert, der dem Design folgt.</param>
    public Form Color(string label, string? hint, Func<string> get, Action<string> set, bool auto = false)
    {
        var panel = new WrapPanel { Width = auto ? 480 : 450, HorizontalAlignment = HorizontalAlignment.Right };
        var box = new TextBox { Width = 106, Margin = new Thickness(6, 0, 0, 0) };
        var swatches = new List<(Border Ring, string Hex)>();
        void Load()
        {
            box.Text = get() is { Length: > 0 } own ? own : "Akzent";
            foreach (var (ring, hex) in swatches)
                ring.BorderBrush = hex.Equals(get(), StringComparison.OrdinalIgnoreCase) ? Brushes.White : Brushes.Transparent;
        }
        foreach (var hex in auto ? Palette.Prepend("") : Palette)
        {
            var dot = new Border { CornerRadius = new CornerRadius(10), Margin = new Thickness(1.5), Background = ThemeService.Solid(ThemeService.Parse(hex, Colors.White)) };
            if (hex == "") { dot.Res(Border.BackgroundProperty, "AccentGradient"); dot.Child = Ui.Glyph("\uE790", 11); }
            var ring = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(2), Margin = new Thickness(1), Cursor = Cursors.Hand,
                ToolTip = hex == "" ? "Akzentfarbe des Designs" : hex, Child = dot,
            };
            ring.MouseLeftButtonUp += (_, _) => { set(hex); Load(); };
            swatches.Add((ring, hex));
            panel.Children.Add(ring);
        }
        void Commit()
        {
            var text = box.Text.Trim();
            if (auto && (text == "" || text.Equals("Akzent", StringComparison.OrdinalIgnoreCase))) { if (get() != "") set(""); Load(); return; }
            if (!text.StartsWith('#')) text = "#" + text;
            var valid = text.Length == 7 && text[1..].All(Uri.IsHexDigit);
            if (valid && !text.Equals(get(), StringComparison.OrdinalIgnoreCase)) set(text.ToUpperInvariant());
            Load();
        }
        box.LostFocus += (_, _) => Commit();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); };
        panel.Children.Add(box);
        Load();
        _refresh.Add(Load);
        return Row(label, hint, panel);
    }

    /// <summary>Feld zum Aufnehmen einer Tastenkombination. Unsichere oder doppelte Kombinationen werden abgelehnt.</summary>
    public Form HotkeyBox(string label, string? hint, Func<string> get, Action<string> set, Func<string, string?> validate, bool optional)
    {
        var button = new Button { MinWidth = 210 }.Res(FrameworkElement.StyleProperty, "CardButton");
        var recording = false;
        void Load() { recording = false; button.FontSize = 13; button.Content = Hotkey.TryParse(get(), out var h) ? h.ToDisplayString() : "Nicht belegt"; }
        Load();
        _refresh.Add(Load);
        button.Click += (_, _) => { recording = true; button.Content = "Tasten drücken …"; button.Focus(); };
        button.LostKeyboardFocus += (_, _) => { if (recording) Load(); };
        button.PreviewKeyDown += (_, e) =>
        {
            if (!recording) return;
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None) { Load(); return; }
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
            if (key is Key.Delete or Key.Back && Keyboard.Modifiers == ModifierKeys.None && optional) { set(""); Load(); return; }
            var m = Keyboard.Modifiers;
            var hotkey = new Hotkey(m.HasFlag(ModifierKeys.Control), m.HasFlag(ModifierKeys.Alt), m.HasFlag(ModifierKeys.Shift), m.HasFlag(ModifierKeys.Windows), KeyInterop.VirtualKeyFromKey(key));
            var problem = Hotkey.KeyName(hotkey.VirtualKey) is null ? "Diese Taste wird nicht unterstützt."
                : !hotkey.IsSafeGlobal ? $"Bitte eine Kombination wählen, die beim Tippen nicht stört, z. B. {Os.Pick("Strg+Alt", "Ctrl+Option")}+Umschalt+Taste."
                : validate(hotkey.ToString());
            if (problem is not null) { button.Content = problem; button.FontSize = 11; recording = true; return; }
            set(hotkey.ToString());
            Load();
        };
        return Row(label, hint, button);
    }

    public static string? PickImage(Window? owner)
    {
        var dialog = new OpenFileDialog { Title = "Bild auswählen", Filter = "Bilder|" + string.Join(';', WallpaperService.Extensions.Append(".ico").Select(e => "*" + e)) };
        return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
    }
}

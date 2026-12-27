using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace VortexUI.App;

/// <summary>Rechner mit Tastenfeld und Tastatur. Das Ergebnis steht schon während der Eingabe darunter.</summary>
public sealed class CalculatorWidget : Widget
{
    private static readonly string[] Keys = ["C", "( )", "%", "÷", "7", "8", "9", "×", "4", "5", "6", "−", "1", "2", "3", "+", "0", ",", "⌫", "="];
    private readonly TextBox _box = new() { FontSize = 27, TextAlignment = TextAlignment.Right, MaxLength = 200, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden };
    private readonly TextBlock _result = Ui.Text("", 14, "TextDimBrush");
    private readonly UniformGrid _pad = new() { Columns = 4, Margin = new Thickness(-3, 10, -3, -3) };
    private bool _finished;

    protected override void Build()
    {
        _box.Res(StyleProperty, "PlainTextBox");
        System.Windows.Automation.AutomationProperties.SetName(_box, "Rechnung");
        _box.Text = Option("text");
        _box.TextChanged += (_, _) => Preview();
        _box.PreviewKeyDown += OnKey;
        _box.PreviewTextInput += (_, e) => { if (_finished && e.Text.Length > 0) StartNew(e.Text[0]); };
        (_result.HorizontalAlignment, _result.Cursor, _result.ToolTip) = (HorizontalAlignment.Right, Cursors.Hand, "Klicken zum Kopieren");
        _result.MouseLeftButtonUp += (_, e) => { Copy(); e.Handled = true; };
        foreach (var key in Keys)
        {
            var button = Ui.Button(Ui.Text(key, 17, weight: FontWeights.Medium), () => Press(key), key == "=" ? "AccentButton" : "CardButton", key switch { "⌫" => "Letztes Zeichen löschen", "C" => "Alles löschen", _ => key });
            (button.Margin, button.Padding, button.Focusable, button.ToolTip) = (new Thickness(3), new Thickness(0), false, null);
            if ("÷×−+".Contains(key)) ((TextBlock)button.Content).Res(TextBlock.ForegroundProperty, "AccentBrightBrush");
            if (key == "=") ((TextBlock)button.Content).Foreground = Brushes.White;
            _pad.Children.Add(button);
        }
        Rows(16, (Ui.Auto, _box), (Ui.Auto, _result), (Ui.Star, _pad));
        // Flach aufgezogen bleibt nur die Eingabezeile, die Tastatur funktioniert weiter.
        SizeChanged += (_, _) => _pad.Visibility = ActualHeight < 190 ? Visibility.Collapsed : Visibility.Visible;
        Preview();
    }

    public override void Stop() => SetOption("text", _box.Text);

    private void Preview()
    {
        _finished = false;
        var ok = Calculator.TryEvaluate(_box.Text, out var value, out _);
        _result.Text = ok && Calculator.Format(value) != _box.Text ? "= " + Calculator.Format(value) : " ";
    }

    private void StartNew(char next)
    {
        // Nach "=" beginnt eine Ziffer eine neue Rechnung, ein Rechenzeichen rechnet mit dem Ergebnis weiter.
        if (char.IsDigit(next) || next is ',' or '(' or '√') _box.Text = "";
        _finished = false;
    }

    private void Press(string key)
    {
        switch (key)
        {
            case "C": _box.Text = ""; return;
            case "=": Evaluate(); return;
            case "⌫":
                if (_box.SelectionLength > 0) _box.SelectedText = "";
                else if (_box.CaretIndex is var at and > 0) { _box.Text = _box.Text.Remove(at - 1, 1); _box.CaretIndex = at - 1; }
                return;
            case "( )":
                var before = _box.Text[.._box.CaretIndex];
                key = before.Count(c => c == '(') > before.Count(c => c == ')') && before.Length > 0 && (char.IsDigit(before[^1]) || before[^1] is ')' or '%') ? ")" : "(";
                break;
        }
        if (_finished) StartNew(key[0]);
        var caret = _box.SelectionStart;
        _box.Text = _box.Text.Remove(caret, _box.SelectionLength).Insert(caret, key);
        _box.CaretIndex = caret + key.Length;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { Evaluate(); e.Handled = true; }
        else if (e.Key == Key.Escape) { _box.Text = ""; e.Handled = true; }
    }

    private void Evaluate()
    {
        if (_box.Text.Trim().Length == 0) return;
        var text = _box.Text;
        if (!Calculator.TryEvaluate(text, out var value, out var problem)) { _result.Text = problem; return; }
        // Ohne Tausenderpunkte, denn die würde die nächste Rechnung als Komma lesen.
        _box.Text = Calculator.Format(value).Replace(".", "");
        _box.CaretIndex = _box.Text.Length;
        _result.Text = text + " =";
        _finished = true;
    }

    private void Copy()
    {
        if (!Calculator.TryEvaluate(_box.Text, out var value, out _)) return;
        try { Clipboard.SetText(Calculator.Format(value).Replace(".", "")); App.Desktop.ShowToast("Ergebnis kopiert"); }
        catch (System.Runtime.InteropServices.COMException ex) { Log.Warn("Zwischenablage: " + ex.Message); }
    }

    public override IEnumerable<MenuItem> MenuItems() => [Ui.MenuItem("Ergebnis kopieren", "\uE8C8", Copy)];
}

using System.Windows.Input;

namespace VortexUI.App;

/// <summary>Eigene Dialoge im VortexUI-Design statt der Windows-MessageBox.</summary>
public sealed class VxDialog : Window
{
    private int _result = -1;

    private VxDialog(string title, UIElement content, IReadOnlyList<(string Text, string Style)> buttons, double width)
    {
        Title = title;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        Width = width + 40;
        MaxHeight = SystemParameters.WorkArea.Height;

        var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w is SettingsWindow or BuilderWindow);
        if (owner is not null) { Owner = owner; WindowStartupLocation = WindowStartupLocation.CenterOwner; }
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        for (var i = 0; i < buttons.Count; i++)
        {
            var index = i;
            var button = Ui.Button(buttons[i].Text, () => { _result = index; Close(); }, buttons[i].Style);
            button.Margin = new Thickness(8, 0, 0, 0);
            button.MinWidth = 92;
            button.IsDefault = i == buttons.Count - 1;
            row.Children.Add(button);
        }
        var heading = Ui.Text(title, 19, weight: FontWeights.SemiBold);
        heading.TextWrapping = TextWrapping.Wrap;
        heading.Margin = new Thickness(0, 0, 0, 10);
        var body = Ui.Column(0, heading, content, row);
        body.Margin = new Thickness(26, 22, 26, 22);
        var panel = new Border { Child = body, BorderThickness = new Thickness(1), Margin = new Thickness(20) }
            .Res(Border.BackgroundProperty, "PopupBrush").Res(Border.BorderBrushProperty, "StrokeBrush").Res(Border.CornerRadiusProperty, "PanelRadius");
        panel.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        Content = panel;
        this.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += (_, _) => { Anim.FadeIn(panel, 160); WindowActions.ForceForeground(new System.Windows.Interop.WindowInteropHelper(this).Handle); };
    }

    private static TextBlock Paragraph(string text)
    {
        var block = Ui.Text(text, 13.5, "TextDimBrush");
        block.TextWrapping = TextWrapping.Wrap;
        block.LineHeight = 20;
        return block;
    }

    public static void Info(string title, string text) => new VxDialog(title, Paragraph(text), [("OK", "AccentButton")], 420).ShowDialog();

    public static bool Confirm(string title, string text, string confirm, bool danger = false)
    {
        // Bei folgenreichen Aktionen liegt die Eingabetaste auf "Abbrechen".
        var dialog = danger
            ? new VxDialog(title, Paragraph(text), [(confirm, "DangerButton"), ("Abbrechen", "AccentButton")], 420)
            : new VxDialog(title, Paragraph(text), [("Abbrechen", "CardButton"), (confirm, "AccentButton")], 420);
        dialog.ShowDialog();
        return dialog._result == (danger ? 0 : 1);
    }

    /// <summary>Rückfrage mit vollständiger, bei Bedarf scrollbarer Liste. Nichts wird gekürzt, damit sich dort nichts verstecken kann.</summary>
    public static bool ConfirmList(string title, string text, IReadOnlyList<string> items, string ok, bool cancel = true)
    {
        var list = Ui.Text(string.Join("\n", items), 12.5);
        (list.TextWrapping, list.TextTrimming, list.LineHeight) = (TextWrapping.Wrap, TextTrimming.None, 20);
        var content = Ui.Column(12, Paragraph(text));
        if (items.Count > 0) content.Children.Add(Ui.Card(new Border { MaxHeight = 260, Child = Ui.Scroll(list) }, 12).With(c => c.Margin = new Thickness(0, 12, 0, 0)));
        var dialog = new VxDialog(title, content, cancel ? [("Abbrechen", "CardButton"), (ok, "AccentButton")] : [(ok, "AccentButton")], 460);
        dialog.ShowDialog();
        return dialog._result == (cancel ? 1 : 0);
    }

    /// <summary>Mehrere Antworten. Liefert den Index oder -1 bei Esc.</summary>
    public static int Choose(string title, string text, params (string Text, string Style)[] options)
    {
        var dialog = new VxDialog(title, Paragraph(text), options, 420);
        dialog.ShowDialog();
        return dialog._result;
    }

    public static string? Prompt(string title, string text, string initial = "")
    {
        var box = new TextBox { Text = initial, Margin = new Thickness(0, 12, 0, 0) };
        var dialog = new VxDialog(title, Ui.Column(0, Paragraph(text), box), [("Abbrechen", "CardButton"), ("Übernehmen", "AccentButton")], 420);
        dialog.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        dialog.ShowDialog();
        return dialog._result == 1 && box.Text.Trim().Length > 0 ? box.Text.Trim() : null;
    }

    public static void ShowForm(string title, UIElement content) =>
        new VxDialog(title, new Border { MaxHeight = 560, Child = Ui.Scroll(content) }, [("Fertig", "AccentButton")], 640).ShowDialog();
}

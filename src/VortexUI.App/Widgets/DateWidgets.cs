namespace VortexUI.App;

/// <summary>Uhrzeit an bis zu sechs Orten.</summary>
public sealed class WorldClockWidget : Widget
{
    private const int Most = 6;
    private readonly StackPanel _rows = new();
    private string _shown = "";

    private List<string> Places => [.. Option("places", "America/New_York,Europe/London,Asia/Tokyo").Split(',', StringSplitOptions.RemoveEmptyEntries)];

    protected override void Build() =>
        Rows(16, (Ui.Auto, Header("\uE909", "Weltuhr")), (Ui.Star, new Border { Margin = new Thickness(0, 8, 0, 0), Child = Ui.Scroll(_rows) }));

    public override void Start() { App.Ticker.Tick += Show; _shown = ""; Show(); }
    public override void Stop() => App.Ticker.Tick -= Show;

    private void Show()
    {
        var now = DateTime.Now;
        var key = now.ToString("yyyyMMddHHmm") + string.Join(',', Places);
        if (key == _shown) return;
        _shown = key;
        _rows.Children.Clear();
        foreach (var id in Places)
        {
            if (WorldClock.At(id, now.ToUniversalTime()) is not { } there) continue;
            var time = Ui.Text(there.ToString("HH:mm", German), 22, weight: FontWeights.SemiBold);
            System.Windows.Documents.Typography.SetNumeralAlignment(time, FontNumeralAlignment.Tabular);
            var text = Ui.Column(0, Ui.Text(WorldClock.Places.FirstOrDefault(p => p.Id == id).Name ?? id, 14), Ui.Text(WorldClock.Difference(there, now), 11.5, "TextFaintBrush"));
            text.Margin = new Thickness(12, 0, 8, 0);
            var sky = Ui.Glyph(there.Hour is >= 6 and < 18 ? "\uE706" : "\uE708", 16, "AccentBrightBrush");
            _rows.Children.Add(Ui.Columns((Ui.Auto, sky), (Ui.Star, text), (Ui.Auto, time)).With(r => r.Margin = new Thickness(0, 5, 4, 5)));
        }
        if (_rows.Children.Count == 0) _rows.Children.Add(Ui.Text("Orte wählst du per Rechtsklick unter „Konfigurieren“.", 13, "TextFaintBrush").With(t => t.TextWrapping = TextWrapping.Wrap));
    }

    public override void BuildConfig(Form form)
    {
        (string, string)[] places = [("", "Keiner"), .. WorldClock.Places];
        for (var i = 0; i < Most; i++)
        {
            var at = i;
            form.Choice($"Ort {i + 1}", null, places, () => Places.ElementAtOrDefault(at) ?? "", id =>
            {
                var list = Places;
                if (at < list.Count) list.RemoveAt(at);
                if (id.Length > 0) list.Insert(Math.Min(at, list.Count), id);
                SetOption("places", string.Join(',', list.Distinct()));
                Show();
                form.Refresh(); // Fällt ein Ort weg, rücken die übrigen nach.
            });
        }
    }
}

/// <summary>Zählt die Tage bis zu einem Anlass.</summary>
public sealed class DaysWidget : Widget
{
    private readonly TextBlock _title = Ui.Text("", 20, "TextDimBrush"), _number = Ui.Text("", 84, weight: FontWeights.SemiBold), _unit = Ui.Text("", 20), _date = Ui.Text("", 15, "TextFaintBrush");
    private DateOnly _shown;

    private bool Yearly => Flag("yearly", true);
    /// <summary>Ohne eigene Angabe zählt das Widget bis Neujahr.</summary>
    private DateOnly Date => DateOnly.TryParseExact(Option("date"), "yyyy-MM-dd", out var date) ? date : new(2000, 1, 1);

    protected override void Build()
    {
        foreach (var line in new[] { _title, _number, _unit, _date }) line.HorizontalAlignment = HorizontalAlignment.Center;
        Children.Add(new Viewbox { Child = Ui.Column(2, _title, _number, _unit, _date), Margin = new Thickness(18, 14, 18, 14), StretchDirection = StretchDirection.Both });
    }

    public override void Start() { App.Ticker.Tick += OnTick; Show(); }
    public override void Stop() => App.Ticker.Tick -= OnTick;
    private void OnTick() { if (_shown != DateOnly.FromDateTime(DateTime.Now)) Show(); }

    private void Show()
    {
        _shown = DateOnly.FromDateTime(DateTime.Now);
        var next = DayCount.Next(Date, Yearly, _shown);
        (_number.Text, _unit.Text) = DayCount.Text(next.DayNumber - _shown.DayNumber);
        (_title.Text, _date.Text) = (Option("title", "Neujahr"), next.ToString("dddd, d. MMMM yyyy", German));
        _unit.Visibility = _unit.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public override void BuildConfig(Form form)
    {
        form.TextBox("Anlass", null, () => Option("title", "Neujahr"), v => { SetOption("title", v.Trim()); Show(); });
        form.TextBox("Datum", "Zum Beispiel 24.12.2027", () => Date.ToString("dd.MM.yyyy", German), v =>
        {
            if (DateOnly.TryParse(v, German, out var date)) SetOption("date", date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            Show();
            form.Refresh(); // Ein unlesbares Datum macht wieder dem letzten gültigen Platz.
        }, 130);
        FlagRow(form, "Jedes Jahr wiederholen", "Für Geburtstage und Feiertage", "yearly", true, Show);
    }
}

/// <summary>Zuletzt kopierte Texte. Ein Klick kopiert sie wieder.</summary>
public sealed class ClipboardWidget : Widget
{
    private readonly StackPanel _rows = new();

    protected override void Build() =>
        Rows(16, (Ui.Auto, Header("\uE8C8", "Zwischenablage", Ui.Icon("\uE74D", () => App.Clips.Clear(), "Verlauf leeren", 13, 30))), (Ui.Star, new Border { Margin = new Thickness(-8, 8, -8, 0), Child = Ui.Scroll(_rows) }));

    public override void Start() { App.Clips.Changed += Show; Show(); }
    public override void Stop() => App.Clips.Changed -= Show;

    private void Show()
    {
        _rows.Children.Clear();
        foreach (var text in App.Clips.Items)
        {
            var label = Ui.Text(ClipHistory.Preview(text), 13);
            Ui.TwoLines(label);
            var row = Ui.Button(label, () => { if (App.Clips.Copy(text)) App.Desktop.ShowToast("Kopiert"); }, "GhostButton", ClipHistory.Preview(text));
            (row.HorizontalContentAlignment, row.Padding) = (HorizontalAlignment.Left, new Thickness(8, 6, 8, 6));
            row.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                var menu = new ContextMenu();
                menu.Items.Add(Ui.MenuItem("Aus dem Verlauf entfernen", "\uE74D", () => App.Clips.Remove(text)));
                Ui.OpenMenu(menu, row);
            };
            _rows.Children.Add(row);
        }
        if (_rows.Children.Count == 0) _rows.Children.Add(Ui.Text("Noch nichts kopiert.", 13, "TextFaintBrush").With(t => t.Margin = new Thickness(8, 4, 0, 0)));
    }

    public override void BuildConfig(Form form) => form.Group().Info("Der Verlauf umfasst die letzten 20 Texte. Er liegt nur im Arbeitsspeicher und ist nach dem Beenden weg. Was Passwortverwaltungen als vertraulich kennzeichnen, erscheint hier nicht.");
}

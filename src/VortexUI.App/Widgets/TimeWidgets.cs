using System.Globalization;
using System.Windows.Input;
using System.Windows.Media.Effects;

namespace VortexUI.App;

public abstract class ClockWidget : Widget
{
    private string _shown = "";

    protected bool Seconds => Flag("seconds", false);
    protected bool TwentyFour => Flag("24h", true);

    protected string TimeText(DateTime now) => now.ToString((TwentyFour ? "HH:mm" : "h:mm") + (Seconds ? ":ss" : ""), German);

    public override void Start() { App.Ticker.Tick += OnTick; Refresh(); }
    public override void Stop() => App.Ticker.Tick -= OnTick;

    private void OnTick()
    {
        var now = DateTime.Now;
        var key = TimeText(now) + now.Date.Ticks;
        if (key == _shown) return; // Ohne Sekundenanzeige wird nur einmal pro Minute neu gezeichnet.
        _shown = key;
        Show(now);
    }

    protected void Refresh() { _shown = ""; OnTick(); }
    protected abstract void Show(DateTime now);

    public override void BuildConfig(Form form)
    {
        FlagRow(form, "Sekunden anzeigen", null, "seconds", false, Refresh);
        FlagRow(form, "24-Stunden-Format", null, "24h", true, Refresh);
    }
}

public sealed class LargeClockWidget : ClockWidget
{
    private readonly TextBlock _time = Ui.Text("", 150, weight: FontWeights.SemiBold);
    private readonly TextBlock _date = Ui.Text("", 34, weight: FontWeights.Normal);
    private readonly Border _bar = new() { Height = 4, Width = 130, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 14, 0, 0) };

    protected override bool PanelByDefault => false;

    protected override void Build()
    {
        _time.HorizontalAlignment = _date.HorizontalAlignment = HorizontalAlignment.Center;
        _time.TextTrimming = TextTrimming.None;
        _time.LineHeight = 150;
        _time.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        Typography(_time);
        _bar.Res(Border.BackgroundProperty, "AccentGradient");
        Children.Add(new Viewbox { Child = Ui.Column(0, _time, _date, _bar), Margin = new Thickness(6) });
        OnThemeChanged();
    }

    private static void Typography(TextBlock text) => System.Windows.Documents.Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);

    public override void OnThemeChanged()
    {
        var theme = App.Theme;
        // Auf hellen Bildern schaltet die Farbanpassung auf dunkle Schrift um, der Verlauf muss mitziehen.
        var ink = (TryFindResource("TextBrush") as SolidColorBrush)?.Color ?? Colors.White;
        var dark = ink.R + ink.G + ink.B < 384;
        var fill = new LinearGradientBrush(ink, dark ? ThemeService.Mix(theme.Accent, ink, 0.55) : ThemeService.Mix(theme.Accent, Colors.White, 0.68), 90);
        fill.Freeze();
        _time.Foreground = fill;
        var glow = dark ? 0 : App.Settings.Current.Theme.Glow;
        _time.Effect = glow > 0 ? new DropShadowEffect { Color = theme.Accent, BlurRadius = 34, ShadowDepth = 0, Opacity = glow * 0.75 } : null;
        // Ohne Glasfläche braucht das Datum einen Schatten, damit es auf hellen Bildern lesbar bleibt.
        _date.Effect = HasPanel || dark ? null : new DropShadowEffect { Color = Colors.Black, BlurRadius = 10, ShadowDepth = 0, Opacity = 0.75 };
        ApplyParts();
    }

    private void ApplyParts()
    {
        _date.Visibility = Flag("date", true) ? Visibility.Visible : Visibility.Collapsed;
        _bar.Visibility = Flag("bar", true) ? Visibility.Visible : Visibility.Collapsed;
    }

    protected override void Show(DateTime now)
    {
        _time.Text = TimeText(now);
        _date.Text = now.ToString("dddd, d. MMMM yyyy", German);
    }

    public override void BuildConfig(Form form)
    {
        base.BuildConfig(form);
        FlagRow(form, "Datum anzeigen", null, "date", true, ApplyParts);
        FlagRow(form, "Akzentlinie anzeigen", null, "bar", true, ApplyParts);
    }
}

public sealed class SmallClockWidget : ClockWidget
{
    private readonly TextBlock _time = Ui.Text("", 40, weight: FontWeights.SemiBold);
    private readonly TextBlock _day = Ui.Text("", 15, weight: FontWeights.SemiBold);
    private readonly TextBlock _date = Ui.Text("", 13, "TextDimBrush");

    protected override void Build()
    {
        var line = new Border { Width = 3, CornerRadius = new CornerRadius(2), Margin = new Thickness(14, 7, 14, 7) }.Res(Border.BackgroundProperty, "AccentGradient");
        var right = Ui.Column(1, _day, _date);
        right.VerticalAlignment = VerticalAlignment.Center;
        Children.Add(new Viewbox { Child = Ui.Row(0, _time, line, right), Margin = new Thickness(16, 10, 16, 10) });
    }

    protected override void Show(DateTime now)
    {
        _time.Text = TimeText(now);
        _day.Text = now.ToString("dddd", German);
        _date.Text = now.ToString("d. MMM yyyy", German);
    }
}

public sealed class CalendarWidget : Widget
{
    private readonly CalendarView _view = new();
    private DateTime _today;

    protected override void Build() { Margin = new Thickness(16); Children.Add(_view); }
    public override void Start() { App.Ticker.Tick += OnTick; OnTick(); }
    public override void Stop() => App.Ticker.Tick -= OnTick;

    private void OnTick()
    {
        if (_today == DateTime.Today) return;
        _today = DateTime.Today;
        _view.GoToday();
    }

    public override void BuildConfig(Form form) =>
        FlagRow(form, "Kalenderwochen anzeigen", null, "weeks", true, () => { _view.ShowWeeks = Flag("weeks", true); _view.Render(); });

    public override void OnThemeChanged() { _view.ShowWeeks = Flag("weeks", true); _view.Render(); }
}

/// <summary>Monatsansicht. Wird im Kalender-Widget und im Uhr-Menü der Taskleiste benutzt.</summary>
public sealed class CalendarView : DockPanel
{
    private readonly Grid _grid = new();
    private readonly TextBlock _title = Ui.Text("", 15, weight: FontWeights.SemiBold, display: true);
    private DateTime _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    public bool ShowWeeks { get; set; } = true;

    public CalendarView()
    {
        var head = new DockPanel { Height = 32, Margin = new Thickness(0, 0, 0, 6) };
        head.Children.Add(Ui.Row(0, Ui.Icon("\uE76B", () => Move(-1), "Vorheriger Monat", 11, 30), Ui.Icon("\uE8BF", GoToday, "Heute", 13, 30), Ui.Icon("\uE76C", () => Move(1), "Nächster Monat", 11, 30)).Dock(Dock.Right));
        head.Children.Add(_title);
        Children.Add(head.Dock(Dock.Top));
        Children.Add(_grid);
        MouseWheel += (_, e) => { Move(e.Delta > 0 ? -1 : 1); e.Handled = true; };
        Background = Brushes.Transparent;
        Render();
    }

    public void GoToday() { _month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1); Render(); }
    private void Move(int months) { _month = _month.AddMonths(months); Render(); Anim.FadeIn(_grid, 160, months > 0 ? 8 : -8); }

    public void Render()
    {
        var culture = CultureInfo.GetCultureInfo("de-DE");
        _title.Text = _month.ToString("MMMM yyyy", culture);
        _grid.Children.Clear(); _grid.RowDefinitions.Clear(); _grid.ColumnDefinitions.Clear();
        var offset = ShowWeeks ? 1 : 0;
        if (ShowWeeks) _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        for (var i = 0; i < 7; i++) _grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (var i = 0; i < 7; i++) _grid.RowDefinitions.Add(new RowDefinition());

        TextBlock Cell(string text, int row, int column, string brush, double size = 12.5)
        {
            var cell = Ui.Text(text, size, brush);
            cell.HorizontalAlignment = HorizontalAlignment.Center;
            _grid.Children.Add(cell.At(row, column));
            return cell;
        }

        string[] names = ["Mo", "Di", "Mi", "Do", "Fr", "Sa", "So"];
        for (var i = 0; i < 7; i++) Cell(names[i], 0, i + offset, "TextFaintBrush", 11.5);
        var first = _month.AddDays(-(((int)_month.DayOfWeek + 6) % 7));
        for (var i = 0; i < 42; i++)
        {
            var day = first.AddDays(i);
            int row = i / 7 + 1, column = i % 7 + offset;
            if (ShowWeeks && i % 7 == 0) Cell(ISOWeek.GetWeekOfYear(day).ToString(), row, 0, "TextFaintBrush", 10);
            if (day == DateTime.Today)
                _grid.Children.Add(new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15) }.Res(Border.BackgroundProperty, "AccentGradient").At(row, column));
            var cell = Cell(day.Day.ToString(), row, column, day.Month != _month.Month ? "TextFaintBrush" : i % 7 >= 5 ? "AccentBrightBrush" : "TextBrush");
            if (day.Month != _month.Month) cell.Opacity = 0.5;
            if (day == DateTime.Today) { cell.Foreground = Brushes.White; cell.FontWeight = FontWeights.Bold; }
        }
    }
}

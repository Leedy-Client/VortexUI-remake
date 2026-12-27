using System.Text.RegularExpressions;
using System.Windows.Input;
using System.Windows.Threading;

namespace VortexUI.App;

/// <summary>Gemeinsames Verhalten: Die Zeitanzeige aktualisiert sich nur, solange etwas läuft und der Desktop sichtbar ist.</summary>
public abstract class TimerWidgetBase : Widget
{
    private readonly DispatcherTimer _pulse = new(DispatcherPriority.Render);
    private bool _running;

    protected static DateTime Now => DateTime.UtcNow;
    protected virtual int PulseMs => 200;
    protected abstract bool NeedsPulse { get; }
    /// <summary>Aufbau, Farben und Knöpfe an den Zustand anpassen.</summary>
    protected abstract void Render();
    /// <summary>Nur die laufende Zeit neu zeichnen.</summary>
    protected abstract void Tick();

    public override void Start()
    {
        _running = true;
        _pulse.Interval = TimeSpan.FromMilliseconds(PulseMs);
        _pulse.Tick += OnPulse;
        App.Timers.Changed += Sync;
        Sync();
    }

    public override void Stop()
    {
        _running = false;
        App.Timers.Changed -= Sync;
        _pulse.Tick -= OnPulse;
        _pulse.Stop();
    }

    private void OnPulse(object? sender, EventArgs e) => Tick();
    protected override void OnCovered(bool covered) => Sync();
    public override void OnThemeChanged() { if (_running) Sync(); }

    protected void Sync()
    {
        if (!_running) return;
        Render();
        Tick();
        _pulse.IsEnabled = NeedsPulse && !Covered;
    }

    /// <summary>Der Timer dieses Widgets. Wird beim ersten Mal angelegt und mit dem Widget gespeichert.</summary>
    protected TimerItem Own(Func<TimerItem> create)
    {
        if (App.Timers.Find(Option("timer")) is { } found) return found;
        var item = create();
        App.Timers.Timers.Items.Add(item);
        SetOption("timer", item.Id);
        return item;
    }

    protected void PlayPause(TimerItem t) => App.Timers.Update(() => { if (t.IsRunning) t.Pause(Now); else t.Start(Now); });
    protected static string PlayGlyph(TimerItem t) => t.IsRunning ? "\uE769" : "\uE768";
    protected static void SetText(TextBlock block, string text) { if (block.Text != text) block.Text = text; }

    protected static void SoundRow(VortexHost app, Form form, TimerItem t)
    {
        form.Toggle("Benachrichtigung", "Hinweis unten rechts, auch über anderen Fenstern", () => t.Notify, v => app.Timers.Update(() => t.Notify = v));
        form.Choice("Alarmton", null, [("", "Wie in den Einstellungen"), .. AlarmTones.All], () => t.Tone, v => { app.Timers.Update(() => t.Tone = v); app.Timers.Play(v); });
    }

    protected static void RepeatRow(VortexHost app, Form form, TimerItem t) =>
        form.Choice("Wiederholen", null, [(0, "Nicht"), (1, "1×"), (2, "2×"), (3, "3×"), (5, "5×"), (10, "10×"), (-1, "Endlos")], () => t.Repeat, v => app.Timers.Update(() => t.Repeat = v));

    protected static void NameRow(VortexHost app, Form form, TimerItem t, string fallback) =>
        form.TextBox("Name", null, () => t.Name, v => app.Timers.Update(() => t.Name = v.Trim().Length > 0 ? v.Trim() : fallback), 180);

    protected static void DurationRow(Form form, string label, Func<double> get, Action<double> set) =>
        form.TextBox(label, "Zum Beispiel 5, 1:30, 90s oder 1h 20m. Eine Zahl allein sind Minuten.", () => TimerItem.Format(get()), v =>
        {
            if (TimerItem.TryParseDuration(v, out var s)) set(s);
            else VxDialog.Info("Dauer nicht verstanden", "Beispiele: 5 (Minuten), 1:30, 90s, 1h 20m. Möglich sind 1 Sekunde bis 99 Stunden.");
        }, 130);
}

public sealed class CountdownWidget : TimerWidgetBase
{
    private readonly ProgressRing _ring = new();
    private readonly TextBlock _time = Ui.Text("", 40, weight: FontWeights.Light, display: true);
    private readonly TextBlock _name = Ui.Text("", 13.5, "TextDimBrush", FontWeights.SemiBold);
    private readonly TextBlock _round = Ui.Text("", 11.5, "TextFaintBrush");
    private readonly WrapPanel _presets = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
    private Button _play = null!;
    private TimerItem _timer = null!;
    private TextBox? _edit;

    protected override bool NeedsPulse => _timer.IsRunning;

    protected override void Build()
    {
        _timer = Own(() => new TimerItem { Name = "Countdown", Seconds = 300, Color = "" });
        _play = Ui.Icon("\uE768", () => PlayPause(_timer), "Start/Pause", 18, 42);
        var reset = Ui.Icon("\uE72C", () => App.Timers.Update(_timer.Reset), "Zurücksetzen", 14, 34);
        var more = Ui.Button(Ui.Text("+1", 13), () => App.Timers.Update(() => _timer.AddTime(60, Now)), "GhostButton", "Eine Minute mehr");
        (more.Width, more.Height, more.Padding) = (38, 34, new Thickness(0));
        var controls = Ui.Row(4, reset, _play, more);
        controls.HorizontalAlignment = HorizontalAlignment.Center;
        _time.HorizontalAlignment = _name.HorizontalAlignment = _round.HorizontalAlignment = HorizontalAlignment.Center;
        _time.Cursor = Cursors.IBeam;
        _time.ToolTip = "Klicken, um die Dauer zu ändern";
        _time.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (!_timer.IsRunning) BeginEdit(); };
        var center = Ui.Column(0, _name, _time, _round, controls);
        center.VerticalAlignment = VerticalAlignment.Center;
        Rows(14, (Ui.Star, new Grid { Children = { _ring, center } }), (Ui.Auto, _presets));
        SizeChanged += (_, _) => Fit();
    }

    private void Fit()
    {
        var presets = ActualHeight > 250 && Flag("presets", true);
        _presets.Visibility = presets ? Visibility.Visible : Visibility.Collapsed;
        var side = Math.Min(ActualWidth, ActualHeight - (presets ? 40 : 0));
        if (side <= 0) return;
        _time.FontSize = Math.Clamp(side * (_timer.Length >= 3600 ? 0.155 : 0.21), 20, 84);
        _ring.Thickness = Math.Clamp(side * 0.035, 4, 11);
        _round.Visibility = side > 180 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BeginEdit()
    {
        if (_edit is not null) return;
        var parent = (Panel)_time.Parent;
        _edit = new TextBox { Text = TimerItem.Format(_timer.Seconds), Width = 120, FontSize = 20, HorizontalAlignment = HorizontalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center };
        parent.Children.Insert(parent.Children.IndexOf(_time), _edit);
        _time.Visibility = Visibility.Collapsed;
        void Finish(bool save)
        {
            if (_edit is not { } box) return;
            _edit = null;
            parent.Children.Remove(box);
            _time.Visibility = Visibility.Visible;
            if (save && TimerItem.TryParseDuration(box.Text, out var s)) App.Timers.Update(() => { _timer.Reset(); _timer.Seconds = s; });
        }
        _edit.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Finish(true); App.Timers.Update(() => _timer.Start(Now)); }
            else if (e.Key == Key.Escape) Finish(false);
        };
        _edit.LostKeyboardFocus += (_, _) => Finish(true);
        _edit.Focus();
        _edit.SelectAll();
    }

    protected override void Render()
    {
        _ring.Color = ThemeService.Parse(_timer.Color, App.Theme.Accent);
        SetText(_name, _timer.Name);
        SetText(_round, _timer.IsFinished ? "Abgelaufen" : _timer.Repeat != 0 ? $"Runde {_timer.Round}{(_timer.Repeat > 0 ? $" von {_timer.Repeat + 1}" : "")}" : _timer.DueUtc is { } due ? $"bis {due.ToLocalTime():HH:mm} Uhr" : " ");
        _play.Content = PlayGlyph(_timer);
        _presets.Children.Clear();
        foreach (var preset in App.Settings.Current.Timers.Presets.Take(5))
        {
            var chip = Ui.Button($"{preset.Name} {preset.Seconds / 60.0:0.#}′", () => App.Timers.Update(() =>
            {
                _timer.Reset();
                (_timer.Name, _timer.Seconds, _timer.Color) = (preset.Name, preset.Seconds, preset.Color);
                _timer.Start(Now);
            }), "GhostButton");
            (chip.FontSize, chip.Padding, chip.MinHeight) = (11.5, new Thickness(8, 4, 8, 4), 26);
            _presets.Children.Add(chip);
        }
        Fit();
    }

    protected override void Tick()
    {
        SetText(_time, TimerItem.Format(_timer.Remaining(Now)));
        _ring.Value = _timer.IsFinished ? 1 : 1 - _timer.Progress(Now);
    }

    public override void BuildConfig(Form form)
    {
        form.Group("Countdown");
        NameRow(App, form, _timer, "Countdown");
        DurationRow(form, "Dauer", () => _timer.Seconds, s => App.Timers.Update(() => { _timer.Reset(); _timer.Seconds = s; }));
        form.Color("Farbe", null, () => _timer.Color, v => App.Timers.Update(() => _timer.Color = v), auto: true);
        RepeatRow(App, form, _timer);
        SoundRow(App, form, _timer);
        FlagRow(form, "Vorlagen anzeigen", "Bearbeiten unter Einstellungen > Dienste", "presets", true, Sync);
    }
}

public sealed class StopwatchWidget : TimerWidgetBase
{
    private readonly TextBlock _time = Ui.Text("0:00,0", 44, weight: FontWeights.Light, display: true);
    private readonly TextBlock _name = Ui.Text("", 13.5, "TextDimBrush", FontWeights.SemiBold);
    private readonly StackPanel _laps = new();
    private Button _play = null!, _lap = null!;
    private TimerItem _timer = null!;

    protected override int PulseMs => 100;
    protected override bool NeedsPulse => _timer.IsRunning;

    protected override void Build()
    {
        _timer = Own(() => new TimerItem { Kind = TimerKind.Stopwatch, Name = "Stoppuhr", Color = "" });
        _play = Ui.Icon("\uE768", () => PlayPause(_timer), "Start/Pause", 18, 42);
        _lap = Ui.Icon("\uE7C1", () => App.Timers.Update(() => _timer.AddLap(Now)), "Runde", 14, 34);
        var controls = Ui.Row(4, Ui.Icon("\uE72C", () => App.Timers.Update(_timer.Reset), "Zurücksetzen", 14, 34), _play, _lap);
        controls.HorizontalAlignment = _time.HorizontalAlignment = _name.HorizontalAlignment = HorizontalAlignment.Center;
        // Ziffern gleicher Breite, sonst zittert die Anzeige.
        System.Windows.Documents.Typography.SetNumeralAlignment(_time, FontNumeralAlignment.Tabular);
        var scroll = Ui.Scroll(_laps);
        scroll.Margin = new Thickness(6, 8, 0, 0);
        Rows(16, (Ui.Auto, Ui.Column(0, _name, _time, controls)), (Ui.Star, scroll));
        SizeChanged += (_, e) =>
        {
            _time.FontSize = Math.Clamp(Math.Min(e.NewSize.Width * 0.17, e.NewSize.Height * 0.38), 22, 80);
            scroll.Visibility = e.NewSize.Height < 170 ? Visibility.Collapsed : Visibility.Visible;
        };
    }

    protected override void Render()
    {
        SetText(_name, _timer.Name);
        _play.Content = PlayGlyph(_timer);
        _lap.IsEnabled = _timer.IsRunning;
        if (_laps.Children.Count == _timer.Laps.Count) return;
        _laps.Children.Clear();
        for (var i = _timer.Laps.Count - 1; i >= 0; i--)
        {
            var total = Ui.Text(TimerItem.Format(_timer.Laps[i], true), 12.5, "TextFaintBrush");
            total.Margin = new Thickness(14, 0, 0, 0);
            var row = Ui.Columns((Ui.Star, Ui.Text($"Runde {i + 1}", 12.5, "TextDimBrush")),
                (Ui.Auto, Ui.Text(TimerItem.Format(_timer.Laps[i] - (i > 0 ? _timer.Laps[i - 1] : 0), true), 12.5, weight: FontWeights.SemiBold)), (Ui.Auto, total));
            row.Margin = new Thickness(0, 3, 8, 3);
            _laps.Children.Add(row);
        }
    }

    protected override void Tick() => SetText(_time, TimerItem.Format(_timer.Elapsed(Now), true));

    public override void BuildConfig(Form form) => NameRow(App, form.Group("Stoppuhr"), _timer, "Stoppuhr");
}

public sealed class PomodoroWidget : TimerWidgetBase
{
    private static readonly Color BreakColor = Color.FromRgb(0x2F, 0xD6, 0xA3);
    private readonly ProgressRing _ring = new();
    private readonly TextBlock _time = Ui.Text("", 40, weight: FontWeights.Light, display: true);
    private readonly TextBlock _phase = Ui.Text("", 14, weight: FontWeights.SemiBold);
    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
    private Button _play = null!;
    private TimerItem _timer = null!;

    protected override bool NeedsPulse => _timer.IsRunning;

    protected override void Build()
    {
        _timer = Own(() => new TimerItem { Kind = TimerKind.Pomodoro, Name = "Pomodoro", Color = "" });
        _play = Ui.Icon("\uE768", () => PlayPause(_timer), "Start/Pause", 18, 42);
        var controls = Ui.Row(4, Ui.Icon("\uE72C", () => App.Timers.Update(_timer.Reset), "Zurücksetzen", 14, 34), _play, Ui.Icon("\uE893", Skip, "Abschnitt überspringen", 14, 34));
        controls.HorizontalAlignment = _time.HorizontalAlignment = _phase.HorizontalAlignment = HorizontalAlignment.Center;
        var center = Ui.Column(0, _phase, _time, _dots, controls);
        center.VerticalAlignment = VerticalAlignment.Center;
        Margin = new Thickness(14);
        Children.Add(_ring);
        Children.Add(center);
        SizeChanged += (_, e) =>
        {
            var side = Math.Min(e.NewSize.Width, e.NewSize.Height);
            _time.FontSize = Math.Clamp(side * 0.2, 20, 84);
            _ring.Thickness = Math.Clamp(side * 0.035, 4, 11);
        };
    }

    private void Skip() => App.Timers.Update(() =>
    {
        // Den Rest des Abschnitts als erledigt werten, ohne Alarm.
        var running = _timer.IsRunning;
        _timer.ElapsedBefore = _timer.Length;
        _timer.StartedUtc = Now;
        _timer.Advance(Now);
        (_timer.StartedUtc, _timer.ElapsedBefore) = (running ? Now : null, 0);
    });

    protected override void Render()
    {
        var color = ThemeService.Parse(_timer.Color, App.Theme.Accent);
        _ring.Color = _timer.Phase == PomodoroPhase.Focus ? color : BreakColor;
        SetText(_phase, TimerItem.PhaseName(_timer.Phase));
        _play.Content = PlayGlyph(_timer);
        _dots.Children.Clear();
        var every = Math.Max(1, _timer.LongBreakEvery);
        var done = _timer.Phase == PomodoroPhase.LongBreak ? every : _timer.FocusDone % every;
        for (var i = 0; i < every; i++)
            _dots.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Margin = new Thickness(3, 0, 3, 0), Background = i < done ? ThemeService.Solid(color) : this.Brush("TrackBrush") });
        _dots.ToolTip = $"{_timer.FocusDone} Fokusabschnitte geschafft";
    }

    protected override void Tick()
    {
        SetText(_time, TimerItem.Format(_timer.Remaining(Now)));
        _ring.Value = 1 - _timer.Progress(Now);
    }

    public override void BuildConfig(Form form)
    {
        form.Group("Pomodoro");
        form.Slider("Fokus", null, 5, 90, 5, () => _timer.FocusMinutes, v => App.Timers.Update(() => _timer.FocusMinutes = v), v => $"{v:0} Min");
        form.Slider("Kurze Pause", null, 1, 30, 1, () => _timer.BreakMinutes, v => App.Timers.Update(() => _timer.BreakMinutes = v), v => $"{v:0} Min");
        form.Slider("Lange Pause", null, 5, 60, 5, () => _timer.LongBreakMinutes, v => App.Timers.Update(() => _timer.LongBreakMinutes = v), v => $"{v:0} Min");
        form.Slider("Lange Pause nach", null, 2, 8, 1, () => _timer.LongBreakEvery, v => App.Timers.Update(() => _timer.LongBreakEvery = (int)v), v => $"{v:0} Runden");
        form.Toggle("Automatisch weiterlaufen", "Aus: Jeder Abschnitt wartet auf deinen Start", () => _timer.AutoContinue, v => App.Timers.Update(() => _timer.AutoContinue = v));
        form.Color("Farbe", null, () => _timer.Color, v => App.Timers.Update(() => _timer.Color = v), auto: true);
        SoundRow(App, form, _timer);
    }
}

/// <summary>Beliebig viele benannte Timer nebeneinander.</summary>
public sealed partial class TimerListWidget : TimerWidgetBase
{
    private static readonly string[] Colors = ["#A63BFF", "#FF5C9E", "#2FD6A3", "#4D8DFF", "#FF8A3D", "#FFC53D"];
    private readonly StackPanel _list = new();
    private readonly TextBlock _empty = Ui.Text("Noch kein Timer. Unten zum Beispiel „Pizza 12“ eintippen.", 12.5, "TextFaintBrush");
    private readonly List<(TimerItem Timer, TextBlock Time, ProgressLine Bar)> _rows = [];
    private readonly TextBox _input = new() { ToolTip = "Name und Dauer, zum Beispiel „Pizza 12“ oder „Meeting 1h 30m“" };
    private string _shape = "-";

    private IEnumerable<TimerItem> Items => App.Timers.Timers.Items.Where(t => t.Listed);
    protected override bool NeedsPulse => Items.Any(t => t.IsRunning);

    // Die Dauer steht am Ende: "Pizza 12", "Meeting 1h 30m", "Tee 3:30".
    [GeneratedRegex(@"^(.*?)\s*((?:\d+(?:[:.,]\d+)*\s*(?:h|std|stunden?|m|min|minuten?|s|sek|sekunden?)?\s*)+)$", RegexOptions.IgnoreCase)]
    private static partial Regex Entry();

    protected override void Build()
    {
        _empty.TextWrapping = TextWrapping.Wrap;
        var add = Ui.Icon("\uE710", AddFromInput, "Timer starten", 13, 32);
        _input.KeyDown += (_, e) => { if (e.Key == Key.Enter) AddFromInput(); };
        System.Windows.Automation.AutomationProperties.SetName(_input, "Neuer Timer");
        add.Margin = new Thickness(6, 0, 0, 0);
        var line = Ui.Columns((Ui.Star, Ui.WithHint(_input, "Neuer Timer, z. B. Pizza 12")), (Ui.Auto, add));
        line.Margin = new Thickness(0, 8, 0, 0);
        var scroll = Ui.Scroll(_list);
        scroll.Margin = new Thickness(0, 8, 0, 0);
        Rows(16, (Ui.Auto, Header("\uE916", "Timer", Ui.Icon("\uE8FD", OpenPresets, "Vorlagen", 13, 30))), (Ui.Star, scroll), (Ui.Auto, line));
    }

    private void AddFromInput()
    {
        var text = _input.Text.Trim();
        if (text.Length == 0) return;
        var match = Entry().Match(text);
        if (!match.Success || !TimerItem.TryParseDuration(match.Groups[2].Value, out var seconds))
        {
            App.Desktop.ShowToast("Bitte Name und Dauer eingeben, zum Beispiel „Pizza 12“ oder „Tee 3:30“.", 4);
            return;
        }
        Create(match.Groups[1].Value.Trim() is { Length: > 0 } name ? name : "Timer", seconds, null);
        _input.Text = "";
    }

    private void Create(string name, double seconds, string? color)
    {
        var timer = new TimerItem { Name = name, Seconds = seconds, Color = color ?? Colors[Items.Count() % Colors.Length], Listed = true };
        timer.Start(Now);
        App.Timers.Add(timer);
    }

    private void OpenPresets()
    {
        var menu = new ContextMenu();
        foreach (var p in App.Settings.Current.Timers.Presets) menu.Items.Add(Ui.MenuItem(p.Name, "\uE916", () => Create(p.Name, p.Seconds, p.Color), TimerItem.Format(p.Seconds)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.MenuItem("Vorlagen bearbeiten …", "\uE713", () => App.ShowSettings("services")));
        Ui.OpenMenu(menu, this);
    }

    protected override void Render()
    {
        // Nur bei echten Änderungen neu aufbauen, sonst verlöre eine Zeile unter der Maus ihren Zustand.
        var shape = string.Join('|', Items.Select(t => $"{t.Id}{t.Name}{t.Color}{t.IsRunning}{t.IsFinished}{t.Repeat}"));
        if (shape == _shape) return;
        _shape = shape;
        _list.Children.Clear();
        _rows.Clear();
        foreach (var t in Items.ToList())
        {
            var color = ThemeService.Parse(t.Color, App.Theme.Accent);
            var time = Ui.Text("", 16, weight: FontWeights.SemiBold, display: true);
            var bar = new ProgressLine { Height = 8 };
            bar.Resources["AccentGradient"] = ThemeService.Solid(color);
            var dot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = ThemeService.Solid(color), Margin = new Thickness(0, 0, 10, 0) };
            time.Margin = new Thickness(8, 0, 6, 0);
            var row = Ui.Column(2, Ui.Columns((Ui.Auto, dot), (Ui.Star, Ui.Text(t.Name + (t.Repeat != 0 ? "  ↻" : ""), 13.5)), (Ui.Auto, time),
                (Ui.Auto, Ui.Icon(PlayGlyph(t), () => PlayPause(t), $"{t.Name} {(t.IsRunning ? "anhalten" : "starten")}", 13, 30)),
                (Ui.Auto, Ui.Icon("\uE70F", () => Edit(t), $"{t.Name} bearbeiten", 12, 30)),
                (Ui.Auto, Ui.Icon("\uE711", () => App.Timers.Remove(t.Id), $"{t.Name} entfernen", 11, 30))), bar);
            row.Margin = new Thickness(0, 0, 6, 6);
            _list.Children.Add(row);
            _rows.Add((t, time, bar));
        }
        if (_rows.Count == 0) _list.Children.Add(_empty);
    }

    protected override void Tick()
    {
        foreach (var (t, time, bar) in _rows)
        {
            SetText(time, t.IsFinished ? "Fertig" : TimerItem.Format(t.Remaining(Now)));
            bar.Value = t.IsFinished ? 1 : t.Progress(Now);
        }
    }

    private void Edit(TimerItem t)
    {
        var form = new Form();
        NameRow(App, form, t, "Timer");
        DurationRow(form, "Dauer", () => t.Seconds, s => App.Timers.Update(() => { var run = t.IsRunning; t.Reset(); t.Seconds = s; if (run) t.Start(Now); }));
        form.Color("Farbe", null, () => t.Color, v => App.Timers.Update(() => t.Color = v), auto: true);
        RepeatRow(App, form, t);
        SoundRow(App, form, t);
        VxDialog.ShowForm(t.Name, form.Root);
    }
}

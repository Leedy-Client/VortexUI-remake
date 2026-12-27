using System.Media;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace VortexUI.App;

/// <summary>
/// Hält alle Timer. Statt ständig nachzusehen, wartet ein einziger Wecker auf den nächsten Ablauf.
/// Timer laufen unabhängig von Widgets und Layouts weiter und überstehen einen Neustart.
/// </summary>
public sealed class TimerService : IDisposable
{
    private readonly VortexHost _host;
    private readonly DispatcherTimer _wake = new(DispatcherPriority.Normal);
    private readonly DispatcherTimer _save = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(700) };
    private readonly List<TimerToast> _toasts = [];
    private SoundPlayer? _player;
    private bool _started;

    public TimerCollection Timers { get; }
    public event Action? Changed;

    public TimerService(VortexHost host)
    {
        _host = host;
        Timers = JsonStore.Load<TimerCollection>(VortexPaths.Timers);
        Timers.Normalize();
        _wake.Tick += (_, _) => Check();
        _save.Tick += (_, _) => Flush();
    }

    public void Start()
    {
        if (_started) return;
        _started = true;
        // Timer gelöschter Widgets aufräumen, laufende behalten.
        var used = _host.Settings.Layouts.Layouts.SelectMany(l => l.Widgets).Select(w => w.Options.GetValueOrDefault("timer")).ToHashSet();
        Timers.Items.RemoveAll(t => !t.Listed && !t.IsRunning && !used.Contains(t.Id));
        SystemEvents.PowerModeChanged += OnPower;
        SystemEvents.TimeChanged += OnTime;
        Check();
    }

    private void OnPower(object sender, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Resume) _host.Ui(Check); }
    private void OnTime(object? sender, EventArgs e) => _host.Ui(Check);

    public TimerItem? Find(string id) => Timers.Items.FirstOrDefault(t => t.Id == id);

    public void Update(Action change)
    {
        change();
        Changed?.Invoke();
        _save.Stop();
        _save.Start();
        Schedule();
    }

    public TimerItem Add(TimerItem item) { Update(() => Timers.Items.Add(item)); return item; }
    public void Remove(string? id) { if (id is not null && Timers.Items.Any(t => t.Id == id)) Update(() => Timers.Items.RemoveAll(t => t.Id == id)); }

    private void Schedule()
    {
        _wake.Stop();
        if (!_started || Timers.NextDue is not { } due) return;
        // Lange Wartezeiten werden gestückelt, damit eine verstellte Uhr nicht unbemerkt bleibt.
        var wait = due - DateTime.UtcNow;
        _wake.Interval = wait <= TimeSpan.Zero ? TimeSpan.FromMilliseconds(1) : wait > TimeSpan.FromMinutes(10) ? TimeSpan.FromMinutes(10) : wait + TimeSpan.FromMilliseconds(5);
        _wake.Start();
    }

    private void Check()
    {
        var events = Timers.Advance(DateTime.UtcNow);
        if (events.Count > 0)
        {
            Changed?.Invoke();
            Flush();
            var shown = events.Where(e => e.Timer.Notify).ToList();
            foreach (var e in shown.TakeLast(4)) Notify(e);
            if (shown.LastOrDefault(e => e.Timer.Tone != AlarmTones.Off) is { } loud) Play(loud.Timer.Tone);
        }
        Schedule();
    }

    private void Notify(TimerEvent e)
    {
        Log.Info($"Timer abgelaufen, Abweichung {(DateTime.UtcNow - e.DueUtc).TotalMilliseconds:0} ms.");
        foreach (var old in _toasts.Where(t => t.TimerId == e.Timer.Id).ToList()) old.Close();
        var toast = new TimerToast(_host, e);
        _toasts.Add(toast);
        toast.Closed += (_, _) => { _toasts.Remove(toast); if (_toasts.Count == 0) StopSound(); Arrange(); };
        toast.Present();
        Arrange();
    }

    private void Arrange()
    {
        var bottom = SystemParameters.WorkArea.Bottom - 10;
        foreach (var toast in _toasts)
        {
            bottom -= toast.ActualHeight > 0 ? toast.ActualHeight : 128;
            toast.Top = bottom;
            toast.Left = SystemParameters.WorkArea.Right - toast.Width - 6;
        }
    }

    public void Play(string tone)
    {
        StopSound();
        var config = _host.Settings.Current.Timers;
        var name = tone.Length > 0 ? tone : config.Tone;
        if (name == AlarmTones.Off || config.Volume <= 0) return;
        try
        {
            _player = new SoundPlayer(new MemoryStream(AlarmTones.Create(name, config.Volume)));
            _player.Play();
        }
        catch (Exception ex) { Log.Warn("Alarmton: " + ex.Message); }
    }

    public void StopSound() { _player?.Stop(); _player?.Dispose(); _player = null; }

    private void Flush()
    {
        _save.Stop();
        try { JsonStore.Save(VortexPaths.Timers, Timers); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Timer speichern", ex); }
    }

    public void Dispose()
    {
        if (_save.IsEnabled) Flush();
        _wake.Stop();
        StopSound();
        foreach (var toast in _toasts.ToList()) toast.Close();
        SystemEvents.PowerModeChanged -= OnPower;
        SystemEvents.TimeChanged -= OnTime;
    }
}

/// <summary>Alarmtöne, beim Abspielen berechnet. Keine fremden Klangdateien nötig.</summary>
public static class AlarmTones
{
    public const string Off = "aus";
    public static readonly IReadOnlyList<(string Id, string Name)> All =
        [("glocke", "Tempelglocke"), ("harfe", "Harfe"), ("klang", "Klangschale"), ("digital", "Digital"), ("wecker", "Wecker"), (Off, "Kein Ton")];

    private const int Rate = 44_100;

    public static byte[] Create(string id, double volume)
    {
        var samples = new double[Rate * 6];
        void Note(double at, double frequency, double length, double level, params (double Ratio, double Level, double Decay)[] partials)
        {
            var start = (int)(at * Rate);
            var count = Math.Min(samples.Length - start, (int)(length * Rate));
            for (var i = 0; i < count; i++)
            {
                var t = (double)i / Rate;
                var attack = Math.Min(1, t / 0.006);
                var release = Math.Min(1, (length - t) / 0.03);
                foreach (var (ratio, part, decay) in partials)
                    samples[start + i] += Math.Sin(2 * Math.PI * frequency * ratio * t) * part * Math.Exp(-t * decay) * attack * release * level;
            }
        }
        switch (id)
        {
            case "harfe":
                double[] scale = [523.25, 659.25, 783.99, 1046.5, 1318.5];
                for (var r = 0; r < 3; r++) for (var i = 0; i < scale.Length; i++) Note(r * 1.8 + i * 0.13, scale[i], 1.6, 0.34, (1, 1, 3.2), (2, 0.3, 5), (3, 0.12, 8));
                break;
            case "klang":
                for (var r = 0; r < 2; r++) Note(r * 2.9, 293.66, 3.1, 0.5, (1, 1, 0.9), (1.004, 0.8, 0.9), (2.71, 0.4, 1.8), (5.1, 0.14, 3.4));
                break;
            case "digital":
                for (var r = 0; r < 4; r++) for (var i = 0; i < 3; i++) Note(r * 1.2 + i * 0.17, i == 2 ? 1318.5 : 987.77, 0.13, 0.36, (1, 1, 2), (3, 0.18, 3));
                break;
            case "wecker":
                for (var i = 0; i < 44; i++) Note(i / 11 * 1.35 + i % 11 * 0.09, i % 2 == 0 ? 1567.98 : 1318.5, 0.085, 0.34, (1, 1, 6), (2.4, 0.4, 12));
                break;
            default:
                for (var r = 0; r < 3; r++) Note(r * 1.9, 440, 2.4, 0.42, (1, 1, 1.5), (2.0, 0.55, 2.2), (2.76, 0.42, 2.8), (5.4, 0.2, 5), (8.9, 0.08, 9));
                break;
        }
        var peak = Math.Max(0.001, samples.Max(Math.Abs));
        // Wahrnehmung ist logarithmisch: Das Quadrat fühlt sich beim Regler gleichmäßig an.
        var gain = Math.Clamp(volume, 0, 1) * Math.Clamp(volume, 0, 1) * 0.89 / peak * short.MaxValue;

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8); writer.Write(36 + samples.Length * 2); writer.Write("WAVEfmt "u8);
        writer.Write(16); writer.Write((short)1); writer.Write((short)1); writer.Write(Rate); writer.Write(Rate * 2); writer.Write((short)2); writer.Write((short)16);
        writer.Write("data"u8); writer.Write(samples.Length * 2);
        foreach (var s in samples) writer.Write((short)(s * gain));
        return stream.ToArray();
    }
}

/// <summary>Hinweis unten rechts, wenn ein Timer abläuft. Nimmt dem aktiven Programm nicht den Fokus.</summary>
public sealed class TimerToast : Window
{
    public string TimerId { get; }

    public TimerToast(VortexHost host, TimerEvent e)
    {
        TimerId = e.Timer.Id;
        (WindowStyle, AllowsTransparency, Background, ShowInTaskbar, ShowActivated, Topmost, ResizeMode) = (WindowStyle.None, true, Brushes.Transparent, false, false, true, ResizeMode.NoResize);
        (Width, SizeToContent, Title) = (396, SizeToContent.Height, "VortexUI Timer");
        var color = ThemeService.Parse(e.Timer.Color, host.Theme.Accent);
        var glyph = Ui.Glyph(e.Timer.Kind == TimerKind.Pomodoro ? "\uE823" : "\uEA8F", 19);
        glyph.Foreground = ThemeService.Solid(ThemeService.Mix(color, Colors.White, 0.4));
        var badge = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(22), Background = ThemeService.Solid(ThemeService.WithAlpha(color, 0x38)), Child = glyph, VerticalAlignment = VerticalAlignment.Top };
        var late = DateTime.UtcNow - e.DueUtc;
        var detail = late > TimeSpan.FromMinutes(1) ? $"{e.Detail}, um {e.DueUtc.ToLocalTime():HH:mm} Uhr" : e.Detail;
        var title = Ui.Text(e.Title, 15, weight: FontWeights.SemiBold);
        title.TextWrapping = TextWrapping.Wrap;
        var buttons = Ui.Row(0);
        void Action(string text, Action click, string style = "CardButton")
        {
            var button = Ui.Button(text, () => { click(); Close(); }, style);
            button.Margin = new Thickness(0, 0, 8, 0);
            buttons.Children.Add(button);
        }
        Action("OK", () => { }, "AccentButton");
        if (e.Timer.Kind == TimerKind.Countdown && e.Timer.IsFinished)
        {
            Action("+5 Min", () => host.Timers.Update(() => e.Timer.AddTime(300, DateTime.UtcNow)));
            Action("Neu starten", () => host.Timers.Update(() => e.Timer.Start(DateTime.UtcNow)));
        }
        else if (e.Timer.IsRunning) Action("Anhalten", () => host.Timers.Update(() => e.Timer.Pause(DateTime.UtcNow)));
        else Action("Weiter", () => host.Timers.Update(() => e.Timer.Start(DateTime.UtcNow)));
        buttons.Margin = new Thickness(0, 10, 0, 0);
        var text = Ui.Column(2, title, Ui.Text(detail, 13, "TextDimBrush"), buttons);
        text.Margin = new Thickness(14, 0, 0, 0);
        var strip = new Border { Width = 4, CornerRadius = new CornerRadius(2), Background = ThemeService.Solid(color), Margin = new Thickness(0, 0, 14, 0) };
        var panel = new Border { Child = Ui.Columns((Ui.Auto, strip), (Ui.Auto, badge), (Ui.Star, text)), Padding = new Thickness(14), Margin = new Thickness(8), BorderThickness = new Thickness(1) }
            .Res(Border.BackgroundProperty, "PopupBrush").Res(Border.BorderBrushProperty, "StrokeBrush").Res(Border.CornerRadiusProperty, "PanelRadius");
        Content = panel;
        var life = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        life.Tick += (_, _) => { if (IsMouseOver) return; life.Stop(); Close(); };
        Loaded += (_, _) => { Anim.FadeIn(panel, 260, 26); life.Start(); };
        Closed += (_, _) => life.Stop();
    }

    public void Present()
    {
        var handle = new WindowInteropHelper(this).EnsureHandle();
        Native.AddExStyle(handle, Native.WS_EX_TOOLWINDOW | 0x08000000 /* NOACTIVATE */, Native.WS_EX_APPWINDOW);
        Show();
    }
}

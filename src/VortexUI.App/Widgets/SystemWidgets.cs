using System.Windows.Threading;

namespace VortexUI.App;

public sealed class SystemWidget : Widget
{
    private readonly Sparkline _graph = new() { Margin = new Thickness(0, 8, 0, 8) };
    private readonly Dictionary<string, (TextBlock Value, ProgressLine Bar)> _rows = [];

    protected override void Build()
    {
        var list = new StackPanel();
        foreach (var name in new[] { "CPU", "RAM", "GPU" })
        {
            var value = Ui.Text("–", 13, weight: FontWeights.SemiBold);
            value.TextAlignment = TextAlignment.Right;
            var bar = new ProgressLine { Margin = new Thickness(14, 0, 14, 0) };
            _rows[name] = (value, bar);
            var row = Ui.Columns((new GridLength(38), Ui.Text(name, 13, "TextDimBrush")), (Ui.Star, bar), (new GridLength(46), value));
            row.Height = 27;
            list.Children.Add(row);
        }
        Rows(16, (Ui.Auto, Header("\uE9D9", "System", Ui.Icon("\uE712", () => SystemLinks.TaskManager.Open(), $"{Os.TaskManager} öffnen", 14, 30))), (Ui.Star, _graph), (Ui.Auto, list));
    }

    public override void Start() => App.Metrics.Updated += OnMetrics;
    public override void Stop() => App.Metrics.Updated -= OnMetrics;

    private void OnMetrics(Metrics m) => App.Ui(() =>
    {
        _graph.Push(Option("graph", "cpu") switch { "ram" => m.Ram, "gpu" => m.Gpu ?? 0, _ => m.Cpu });
        Set("CPU", m.Cpu);
        Set("RAM", m.Ram);
        Set("GPU", m.Gpu);
        _rows["RAM"].Value.ToolTip = $"{Size(m.RamUsed)} von {Size(m.RamTotal)}";
    });

    private void Set(string name, double? value)
    {
        _rows[name].Value.Text = value is { } v ? $"{v:0} %" : "n. v.";
        _rows[name].Bar.Value = (value ?? 0) / 100;
    }

    public override void BuildConfig(Form form) => form.Segments("Verlaufskurve", null, [("cpu", "CPU"), ("ram", "RAM"), ("gpu", "GPU")], () => Option("graph", "cpu"), v => SetOption("graph", v));
}

public sealed class SystemInfoWidget : Widget
{
    private readonly StackPanel _list = new();
    private readonly TextBlock _uptime = Ui.Text("", 12.5);
    private readonly StackPanel _drives = new();
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };

    protected override void Build()
    {
        var info = MachineInfo.Read();
        void Row(string label, TextBlock value)
        {
            value.TextAlignment = TextAlignment.Right;
            value.ToolTip = value.Text;
            var row = Ui.Columns((new GridLength(82), Ui.Text(label, 12.5, "TextFaintBrush")), (Ui.Star, value));
            row.Margin = new Thickness(0, 3, 0, 3);
            _list.Children.Add(row);
        }
        Row("Computer", Ui.Text(info.ComputerName, 12.5));
        Row(Os.Name, Ui.Text(info.Windows, 12.5));
        Row("Prozessor", Ui.Text(info.Cpu, 12.5));
        Row("Grafik", Ui.Text(info.Gpu, 12.5));
        Row("Speicher", Ui.Text(info.Memory, 12.5));
        Row("Laufzeit", _uptime);
        _list.Children.Add(_drives);
        Rows(16, (Ui.Auto, Header("\uE946", $"Dieser {Os.Machine}")), (Ui.Star, new Border { Margin = new Thickness(0, 8, 0, 0), Child = Ui.Scroll(_list) }));
        _timer.Tick += (_, _) => Update();
    }

    public override void Start() { Update(); _timer.Start(); }
    public override void Stop() => _timer.Stop();

    private async void Update()
    {
        var up = MachineInfo.Uptime;
        _uptime.Text = up.TotalDays >= 1 ? $"{(int)up.TotalDays} T {up.Hours} Std" : $"{up.Hours} Std {up.Minutes} Min";
        try
        {
            // Schlafende Festplatten können sekundenlang blockieren, daher nicht im UI-Thread.
            var drives = await Task.Run(() => Volumes.All().Where(d => d is { DriveType: DriveType.Fixed, IsReady: true })
                .Select(d => (Name: d.Name[0] == '/' ? Volumes.Label(d) : $"Laufwerk {d.Name.TrimEnd('\\')}", Free: (double)d.AvailableFreeSpace, Total: (double)d.TotalSize)).ToList());
            _drives.Children.Clear();
            foreach (var (name, free, total) in drives)
            {
                var row = Ui.Columns((new GridLength(82), Ui.Text(name, 12.5, "TextFaintBrush")),
                    (Ui.Star, new ProgressLine { Value = 1 - free / total, Margin = new Thickness(6, 0, 10, 0) }), (Ui.Auto, Ui.Text($"{Size(free)} frei", 12.5)));
                row.Margin = new Thickness(0, 3, 0, 3);
                _drives.Children.Add(row);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Laufwerke: " + ex.Message); }
    }
}

public sealed class BatteryWidget : Widget
{
    private readonly TextBlock _glyph = Ui.Glyph("", 34, "AccentBrightBrush");
    private readonly TextBlock _value = Ui.Text("", 26, weight: FontWeights.SemiBold);
    private readonly TextBlock _detail = Ui.Text("", 12.5, "TextDimBrush");
    private readonly ProgressLine _bar = new();
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(15) };

    protected override void Build()
    {
        Margin = new Thickness(18, 12, 18, 12);
        var text = Ui.Column(1, _value, _detail, _bar);
        text.VerticalAlignment = VerticalAlignment.Center;
        text.Margin = new Thickness(18, 0, 0, 0);
        Children.Add(Ui.Columns((Ui.Auto, _glyph), (Ui.Star, text)));
        _timer.Tick += (_, _) => Update();
    }

    public override void Start() { Update(); _timer.Start(); }
    public override void Stop() => _timer.Stop();

    // Die Symbolreihen laufen nicht durch: Laden endet bei Stufe 8, Entladen bei 9, die letzten Stufen liegen davor.
    public static string Glyph(BatteryState b) => !b.Present || b.Charging && b.Percent >= 90 ? "\uE83E" : b.Percent >= 100 ? "\uE83F"
        : ((char)((b.Charging ? 0xE85A : 0xE850) + Math.Max(0, b.Percent / 10))).ToString();

    public static string Describe(BatteryState b) => !b.Present ? $"Dieser {Os.Machine} hat keinen Akku"
        : b.Charging ? "Wird geladen" : b.OnAc ? "Netzbetrieb"
        : b.Remaining is { } r ? $"Noch etwa {(int)r.TotalHours} Std {r.Minutes} Min" : "Akkubetrieb";

    private void Update()
    {
        var b = BatteryState.Read();
        _glyph.Text = Glyph(b);
        _value.Text = b.Present ? $"{b.Percent} %" : "Netzbetrieb";
        _value.FontSize = b.Present ? 26 : 19;
        _detail.Text = Describe(b);
        _bar.Visibility = b.Present ? Visibility.Visible : Visibility.Collapsed;
        _bar.Value = b.Percent / 100.0;
    }
}

public sealed class VolumeWidget : Widget
{
    private readonly VolumeControl _control = new();
    protected override void Build() { Margin = new Thickness(16, 10, 16, 10); Children.Add(_control); }
    public override void Start() => _control.Start(App);
    public override void Stop() => _control.Stop();
}

/// <summary>Lautstärkeregler, gemeinsam genutzt von Widget und Taskleisten-Menü.</summary>
public sealed class VolumeControl : StackPanel
{
    private readonly TextBlock _device = Ui.Text("", 12.5, "TextDimBrush");
    private readonly TextBlock _value = Ui.Text("", 14, weight: FontWeights.SemiBold);
    private readonly Slider _slider = new() { Maximum = 100, SmallChange = 2, LargeChange = 10 };
    private readonly Button _mute;
    private VortexHost? _app;
    private bool _loading;

    public VolumeControl()
    {
        VerticalAlignment = VerticalAlignment.Center;
        _mute = Ui.Icon("\uE767", () => _app?.Audio.ToggleMute(), "Stummschalten", 18, 38);
        _value.Width = 48;
        _value.TextAlignment = TextAlignment.Right;
        Children.Add(_device);
        _slider.Margin = new Thickness(8, 0, 4, 0);
        var row = Ui.Columns((Ui.Auto, _mute), (Ui.Star, _slider), (Ui.Auto, _value));
        row.Margin = new Thickness(-6, 4, 0, 0);
        Children.Add(row);
        System.Windows.Automation.AutomationProperties.SetName(_slider, "Hauptlautstärke");
        _slider.ValueChanged += (_, _) => { if (!_loading) _app?.Audio.SetLevel(_slider.Value / 100); };
        Background = Brushes.Transparent;
        this.MouseWheel += (_, e) => { _app?.Audio.SetLevel(_slider.Value / 100 + Math.Sign(e.Delta) * 0.02); e.Handled = true; };
    }

    public void Start(VortexHost app) { _app = app; app.Audio.Changed += OnChanged; Update(); }
    public void Stop() { if (_app is not null) _app.Audio.Changed -= OnChanged; }
    private void OnChanged() => _app?.Ui(Update);

    public static string Glyph(VolumeState s) => !s.Available || s.Muted ? "\uE74F" : s.Level < 0.01 ? "\uE992" : s.Level < 0.34 ? "\uE993" : s.Level < 0.67 ? "\uE994" : "\uE995";

    private void Update()
    {
        var s = _app!.Audio.State;
        _loading = true;
        if (!_slider.IsMouseCaptureWithin) _slider.Value = Math.Round(s.Level * 100);
        _loading = false;
        _device.Text = s.Device;
        _value.Text = !s.Available ? "–" : s.Muted ? "Stumm" : $"{Math.Round(s.Level * 100)} %";
        _mute.Content = Glyph(s);
        _slider.IsEnabled = _mute.IsEnabled = s.Available;
    }
}

public sealed class NetworkWidget : Widget
{
    private readonly TextBlock _glyph = Ui.Glyph("", 26, "AccentBrightBrush");
    private readonly TextBlock _name = Ui.Text("", 15, weight: FontWeights.SemiBold, display: true);
    private readonly TextBlock _detail = Ui.Text("", 12.5, "TextDimBrush");
    private readonly TextBlock _down = Ui.Text("–", 14, weight: FontWeights.SemiBold);
    private readonly TextBlock _up = Ui.Text("–", 14, weight: FontWeights.SemiBold);
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
    private NetworkState? _last;
    private long _lastTime;
    private bool _busy;

    protected override void Build()
    {
        var text = Ui.Column(2, _name, _detail);
        text.VerticalAlignment = VerticalAlignment.Center;
        text.Margin = new Thickness(16, 0, 0, 0);
        var head = Ui.Columns((Ui.Auto, _glyph), (Ui.Star, text), (Ui.Auto, Ui.Icon("\uE713", () => Launcher.Open("ms-settings:network-status"), "Netzwerkeinstellungen", 14, 30)));
        var rates = Ui.Columns(
            (Ui.Star, Ui.Row(8, Ui.Glyph("\uE896", 13, "AccentBrightBrush"), Ui.Column(0, Ui.Text("Download", 11, "TextFaintBrush"), _down))),
            (Ui.Star, Ui.Row(8, Ui.Glyph("\uE898", 13, "Accent2Brush"), Ui.Column(0, Ui.Text("Upload", 11, "TextFaintBrush"), _up))));
        rates.VerticalAlignment = VerticalAlignment.Bottom;
        Rows(16, (Ui.Star, head), (Ui.Auto, rates));
        _timer.Tick += (_, _) => Update();
    }

    public override void Start() { Update(); _timer.Start(); }
    public override void Stop() => _timer.Stop();

    public static string Glyph(NetworkState n) => n.Kind switch
    {
        NetworkKind.None => "\uF384",
        NetworkKind.Wifi => n.Bars switch { <= 1 => "\uE872", 2 => "\uE873", 3 => "\uE874", _ => "\uE701" },
        NetworkKind.Mobile => "\uEC3B",
        _ => "\uE839",
    };

    public static string Describe(NetworkState n) => n.Kind == NetworkKind.None ? "Keine Internetverbindung"
        : (n.Kind switch { NetworkKind.Wifi => "WLAN", NetworkKind.Mobile => "Mobilfunk", _ => "Ethernet" }) + (n.Internet ? "" : " · kein Internet") + (n.Address is { } ip ? $" · {ip}" : "");

    private async void Update()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var now = await Task.Run(NetworkState.Read);
            var time = Environment.TickCount64;
            if (_last is { } last && time > _lastTime && now.BytesReceived >= last.BytesReceived && now.BytesSent >= last.BytesSent)
            {
                var seconds = (time - _lastTime) / 1000.0;
                _down.Text = Size((now.BytesReceived - last.BytesReceived) / seconds) + "/s";
                _up.Text = Size((now.BytesSent - last.BytesSent) / seconds) + "/s";
            }
            (_last, _lastTime) = (now, time);
            _glyph.Text = Glyph(now);
            _name.Text = now.Name;
            _detail.Text = Describe(now);
        }
        finally { _busy = false; }
    }
}

using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace VortexUI.App;

/// <summary>CPU, RAM und GPU als Ringe. Passt sich breit, hoch oder klein an.</summary>
public sealed class SystemRingsWidget : Widget
{
    private readonly UniformGrid _grid = new() { Rows = 1 };
    private readonly List<(string Name, Grid Cell, ProgressRing Ring, TextBlock Value, TextBlock Label)> _rings = [];

    protected override void Build()
    {
        Margin = new Thickness(12);
        foreach (var name in new[] { "CPU", "RAM", "GPU" })
        {
            var value = Ui.Text("–", 20, weight: FontWeights.SemiBold, display: true);
            var label = Ui.Text(name, 11.5, "TextDimBrush");
            value.HorizontalAlignment = label.HorizontalAlignment = HorizontalAlignment.Center;
            var text = Ui.Column(0, value, label);
            text.VerticalAlignment = VerticalAlignment.Center;
            var ring = new ProgressRing { Thickness = 8 };
            var cell = new Grid { Margin = new Thickness(5), Children = { ring, text }, Background = Brushes.Transparent };
            _rings.Add((name, cell, ring, value, label));
            _grid.Children.Add(cell);
        }
        Children.Add(_grid);
        SizeChanged += (_, _) => Fit();
        Apply();
    }

    public override void Start() => App.Metrics.Updated += OnMetrics;
    public override void Stop() => App.Metrics.Updated -= OnMetrics;
    public override void OnThemeChanged() => Apply();

    private void Fit()
    {
        var shown = _rings.Count(r => r.Cell.Visibility == Visibility.Visible);
        if (shown == 0 || ActualWidth < 1) return;
        var wide = ActualWidth >= ActualHeight;
        (_grid.Rows, _grid.Columns) = wide ? (1, shown) : (shown, 1);
        var size = Math.Min(ActualWidth / _grid.Columns, ActualHeight / _grid.Rows) - 10;
        foreach (var r in _rings) { r.Value.FontSize = Math.Clamp(size * 0.21, 10, 40); r.Label.FontSize = Math.Clamp(size * 0.115, 8, 18); }
    }

    private void Apply()
    {
        var accent = (Color)Application.Current.FindResource("AccentColor");
        var second = (Color)Application.Current.FindResource("Accent2Color");
        Color[] colors = [accent, second, ThemeService.Mix(accent, Color.FromRgb(0x4F, 0xC3, 0xFF), 0.75)];
        for (var i = 0; i < _rings.Count; i++)
        {
            _rings[i].Ring.Color = colors[i];
            _rings[i].Cell.Visibility = Flag(_rings[i].Name.ToLowerInvariant(), true) ? Visibility.Visible : Visibility.Collapsed;
        }
        Fit();
    }

    private void OnMetrics(Metrics m) => App.Ui(() =>
    {
        foreach (var (name, cell, ring, value, _) in _rings)
        {
            double? now = name switch { "CPU" => m.Cpu, "RAM" => m.Ram, _ => m.Gpu };
            ring.Value = (now ?? 0) / 100;
            value.Text = now is { } v ? $"{v:0} %" : "n. v.";
            if (name == "RAM") cell.ToolTip = $"{Size(m.RamUsed)} von {Size(m.RamTotal)}";
        }
    });

    public override void BuildConfig(Form form)
    {
        FlagRow(form, "CPU", null, "cpu", true, Apply);
        FlagRow(form, "RAM", null, "ram", true, Apply);
        FlagRow(form, "GPU", null, "gpu", true, Apply);
    }
}

/// <summary>Speicherplatz aller Laufwerke. Klick öffnet das Laufwerk im Explorer.</summary>
public sealed class DrivesWidget : Widget
{
    private sealed record Drive(string Root, string Label, DriveType Type, double Free, double Total);
    private readonly StackPanel _list = new();
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };
    private bool _busy;

    protected override void Build()
    {
        Rows(16, (Ui.Auto, Header("\uEDA2", "Laufwerke", Ui.Icon("\uE713", () => Launcher.Open("ms-settings:storagesense"), "Speichereinstellungen", 14, 30))), (Ui.Star, new Border { Margin = new Thickness(0, 8, 0, 0), Child = Ui.Scroll(_list) }));
        _timer.Tick += (_, _) => Update();
    }

    public override void Start() { Update(); _timer.Start(); }
    public override void Stop() => _timer.Stop();
    protected override void OnCovered(bool covered) { _timer.IsEnabled = !covered; if (!covered) Update(); }

    private async void Update()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var external = Flag("external", true);
            // Schlafende Festplatten können sekundenlang blockieren, daher nicht im UI-Thread.
            var drives = await Task.Run(() => Read(external));
            _list.Children.Clear();
            foreach (var d in drives) _list.Children.Add(Row(d));
        }
        finally { _busy = false; }
    }

    private static List<Drive> Read(bool external)
    {
        var found = new List<Drive>();
        foreach (var d in Volumes.All())
            try
            {
                if (d.IsReady && (d.DriveType == DriveType.Fixed || external && d.DriveType is DriveType.Removable or DriveType.Network) && d.TotalSize > 0)
                    found.Add(new(d.Name, Volumes.Label(d), d.DriveType, d.AvailableFreeSpace, d.TotalSize));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Laufwerk {d.Name}: {ex.Message}"); }
        return found;
    }

    private static Button Row(Drive d)
    {
        var used = 1 - d.Free / d.Total;
        var letter = d.Root.TrimEnd('\\');
        var name = Ui.Text(d.Root[0] == '/' ? d.Label : d.Label.Length > 0 ? $"{d.Label} ({letter})" : $"Laufwerk {letter}", 13, weight: FontWeights.SemiBold);
        var free = Ui.Text(d.Free / d.Total < 0.1 ? $"Nur noch {Size(d.Free)}" : $"{Size(d.Free)} frei", 12, d.Free / d.Total < 0.1 ? "DangerBrush" : "TextDimBrush");
        var bar = new ProgressLine { Value = used, Margin = new Thickness(0, 6, 0, 0), Height = 6 };
        var text = Ui.Column(0, Ui.Columns((Ui.Star, name), (Ui.Auto, free)), bar);
        text.Margin = new Thickness(12, 0, 0, 0);
        var row = Ui.Button(Ui.Columns((Ui.Auto, Ui.Glyph(d.Type switch { DriveType.Removable => "\uE88E", DriveType.Network => "\uE8CE", _ => "\uEDA2" }, 20, "AccentBrightBrush")), (Ui.Star, text)), () => Launcher.Open(d.Root), "GhostButton", $"{letter} öffnen");
        (row.HorizontalContentAlignment, row.Padding, row.Margin) = (HorizontalAlignment.Stretch, new Thickness(8, 9, 8, 9), new Thickness(-8, 0, -4, 0));
        row.ToolTip = $"{Size(d.Total - d.Free)} von {Size(d.Total)} belegt, {used * 100:0} %";
        return row;
    }

    public override void BuildConfig(Form form) => FlagRow(form, "USB- und Netzlaufwerke", null, "external", true, Update);
}

/// <summary>Laufwerke, die man selbst kennt. macOS bindet daneben interne Bereiche ein, etwa für Ruhezustand und Updates, alle auf demselben Speicher.</summary>
public static class Volumes
{
    public static IEnumerable<DriveInfo> All() => DriveInfo.GetDrives().Where(d => IsShown(d.Name));

    public static bool IsShown(string root) => root[0] != '/' || root == "/"
        || root.StartsWith("/Volumes/", StringComparison.Ordinal) && !root.StartsWith("/Volumes/.", StringComparison.Ordinal) && !root.StartsWith("/Volumes/com.apple.", StringComparison.Ordinal);

    /// <summary>Unter macOS heißt ein Laufwerk wie sein Ordner. Das Startvolume steht dort als Verknüpfung auf „/“.</summary>
    public static string Label(DriveInfo d) => d.Name[0] != '/' ? d.VolumeLabel : d.Name != "/" ? Path.GetFileName(d.Name)
        : Path.GetFileName(Directory.EnumerateFileSystemEntries("/Volumes").FirstOrDefault(v => new FileInfo(v).LinkTarget == "/")) ?? "Macintosh HD";
}

/// <summary>Programme mit der höchsten Last. Mehrere Prozesse eines Programms zählen zusammen.</summary>
public sealed class ProcessesWidget : Widget
{
    private readonly StackPanel _list = new();
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(4) };
    private Dictionary<int, TimeSpan> _last = [];
    private long _lastTime;
    private bool _busy;

    protected override void Build()
    {
        Rows(16, (Ui.Auto, Header("\uE9D9", "Aktivste Programme", Ui.Icon("\uE712", () => SystemLinks.TaskManager.Open(), $"{Os.TaskManager} öffnen", 14, 30))), (Ui.Star, new Border { Margin = new Thickness(0, 8, 0, 0), Child = _list, ClipToBounds = true }));
        _timer.Tick += (_, _) => Update();
    }

    public override void Start() { Update(); _timer.Start(); }
    public override void Stop() => _timer.Stop();
    protected override void OnCovered(bool covered) { _timer.IsEnabled = !covered; if (!covered) Update(); }

    private async void Update()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var last = _last;
            var before = _lastTime;
            var (rows, next, time) = await Task.Run(() => Read(last, before));
            (_last, _lastTime) = (next, time);
            var memory = Option("sort", "cpu") == "ram";
            if (!memory && before == 0) { Later(); return; }
            var count = Math.Clamp((int)((ActualHeight - 38) / 31), 3, 12);
            var top = rows.OrderByDescending(r => memory ? r.Memory : r.Cpu).ThenByDescending(r => r.Memory).Take(count).ToList();
            var most = Math.Max(memory ? 1 : 5, top.Count > 0 ? top.Max(r => memory ? r.Memory : r.Cpu) : 1);
            _list.Children.Clear();
            foreach (var r in top)
            {
                var name = Ui.Text(r.Name, 13);
                var value = Ui.Text(memory ? Size(r.Memory) : $"{r.Cpu:0.0} %", 12.5, "TextDimBrush");
                value.TextAlignment = TextAlignment.Right;
                var row = Ui.Columns((Ui.Star, name), (new GridLength(74), new ProgressLine { Value = (memory ? r.Memory : r.Cpu) / most, Margin = new Thickness(8, 0, 8, 0) }), (new GridLength(62), value));
                (row.Height, row.ToolTip) = (31, $"{r.Cpu:0.0} % CPU, {Size(r.Memory)} RAM" + (r.Count > 1 ? $", {r.Count} Prozesse" : ""));
                _list.Children.Add(row);
            }
        }
        finally { _busy = false; }
    }

    /// <summary>Die CPU-Last ergibt sich erst aus zwei Messungen, die zweite folgt kurz nach dem Start.</summary>
    private async void Later() { await Task.Delay(900); if (IsLoaded) Update(); }

    private static (List<(string Name, double Cpu, double Memory, int Count)> Rows, Dictionary<int, TimeSpan> Times, long Time) Read(Dictionary<int, TimeSpan> last, long before)
    {
        var now = Environment.TickCount64;
        var span = Math.Max(1, now - before) * Environment.ProcessorCount;
        var times = new Dictionary<int, TimeSpan>();
        var sums = new Dictionary<string, (double Cpu, double Memory, int Count)>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
            using (process)
            {
                if (process.Id <= 4) continue;
                double cpu = 0;
                try
                {
                    var used = times[process.Id] = process.TotalProcessorTime;
                    if (last.TryGetValue(process.Id, out var old) && used > old) cpu = (used - old).TotalMilliseconds / span * 100;
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { } // Geschützter oder gerade beendeter Prozess.
                double memory;
                try { memory = process.WorkingSet64; } catch (InvalidOperationException) { continue; }
                var sum = sums.GetValueOrDefault(process.ProcessName);
                sums[process.ProcessName] = (sum.Cpu + cpu, sum.Memory + memory, sum.Count + 1);
            }
        return ([.. sums.Select(s => (s.Key, s.Value.Cpu, s.Value.Memory, s.Value.Count))], times, now);
    }

    public override void BuildConfig(Form form) => form.Segments("Sortieren nach", null, [("cpu", "CPU"), ("ram", "RAM")], () => Option("sort", "cpu"), v => { SetOption("sort", v); Update(); });
}

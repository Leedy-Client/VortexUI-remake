using System.Windows.Automation;
using System.Windows.Input;

namespace VortexUI.App;

/// <summary>Regler für jede App mit Ton. Liest nur, solange er zu sehen ist.</summary>
public sealed class MixerControl : StackPanel
{
    private readonly StackPanel _list = new();
    private readonly ScrollViewer _scroll;
    private readonly TextBlock _empty = Ui.Text("Gerade gibt keine App Ton aus. Sobald eine loslegt, steht sie hier.", 12.5, "TextFaintBrush");
    private readonly Dictionary<string, MixerRow> _rows = [];
    private AppMixer? _mixer;
    private VortexHost? _host;
    private int _drawing;

    /// <summary>Die Liste ist länger oder kürzer geworden.</summary>
    public event Action? Resized;
    public double MaxListHeight { set => _scroll.MaxHeight = value; }

    public MixerControl()
    {
        var title = Ui.Text("Apps", 13, "TextDimBrush", FontWeights.SemiBold);
        title.Margin = new Thickness(0, 2, 0, 6);
        _scroll = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        _empty.TextWrapping = TextWrapping.Wrap;
        Children.Add(Ui.Divider(0));
        Children.Add(title);
        Children.Add(_empty);
        Children.Add(_scroll);
        title.Margin = new Thickness(0, 12, 0, 6);
    }

    public void Begin(VortexHost host)
    {
        _host = host;
        _mixer = new AppMixer();
        _mixer.Changed += OnChanged;
        _mixer.PeaksChanged += OnPeaks;
        _mixer.Start();
        Update();
    }

    public void End()
    {
        if (_mixer is not { } mixer) return;
        _mixer = null;
        mixer.Changed -= OnChanged;
        mixer.PeaksChanged -= OnPeaks;
        mixer.Dispose();
    }

    private void OnChanged() => _host?.Ui(Update);

    private void OnPeaks()
    {
        if (Interlocked.Exchange(ref _drawing, 1) == 1) return; // Die Oberfläche ist noch beim vorigen Pegel.
        _host?.Ui(() =>
        {
            Volatile.Write(ref _drawing, 0);
            if (_mixer is not { } mixer) return;
            foreach (var (key, row) in _rows) row.ShowPeak(mixer.Peak(key));
        });
    }

    private void Update()
    {
        if (_mixer is not { } mixer) return;
        var apps = mixer.Apps;
        // Wer gerade einen Regler zieht, dem darf die Liste nicht unter der Maus wegrutschen.
        if (_list.IsMouseCaptureWithin && !apps.Select(a => a.Key).SequenceEqual(_rows.Keys)) { foreach (var app in apps) if (_rows.TryGetValue(app.Key, out var row)) row.Show(app); return; }
        var keys = _list.Children.OfType<MixerRow>().Select(r => r.Key).ToList();
        if (!keys.SequenceEqual(apps.Select(a => a.Key)))
        {
            foreach (var gone in keys.Except(apps.Select(a => a.Key)).ToList()) _rows.Remove(gone);
            _list.Children.Clear();
            foreach (var app in apps)
            {
                if (!_rows.TryGetValue(app.Key, out var row)) _rows[app.Key] = row = new MixerRow(app, mixer, _host!);
                _list.Children.Add(row);
            }
            keys = [];
        }
        foreach (var app in apps) _rows[app.Key].Show(app);
        _empty.Visibility = apps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (keys.Count > 0) return;
        UpdateLayout(); // Sonst würde das Fenster noch die alte Höhe messen.
        Resized?.Invoke();
    }
}

internal sealed class MixerRow : Grid
{
    private readonly AppMixer _mixer;
    private readonly Slider _slider = new() { Maximum = 100, SmallChange = 2, LargeChange = 10, Height = 22 };
    private readonly ProgressLine _peak = new() { Height = 2, Thickness = 1.5, Margin = new Thickness(9, -3, 9, 1), Opacity = 0.6 };
    private readonly TextBlock _value = Ui.Text("", 12.5, "TextDimBrush");
    private readonly Button _mute;
    private AppVolume _app;
    private bool _loading;
    private long _touched;

    public string Key => _app.Key;

    public MixerRow(AppVolume app, AppMixer mixer, VortexHost host)
    {
        (_app, _mixer) = (app, mixer);
        Margin = new Thickness(0, 5, 0, 5);
        Background = Brushes.Transparent;

        FrameworkElement icon;
        if (app.SystemSounds) icon = Ui.Glyph("\uE7F4", 20, "AccentBrightBrush");
        else
        {
            var image = new Image { Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            IconService.Assign(image, Load(app, host));
            icon = image;
        }
        (icon.Width, icon.Height, icon.Margin, icon.VerticalAlignment) = (26, app.SystemSounds ? double.NaN : 26, new Thickness(2, 0, 12, 0), VerticalAlignment.Center);

        var name = Ui.Text(app.Name, 13);
        name.ToolTip = app.Name;
        _slider.Margin = new Thickness(0, -1, 0, 0);
        AutomationProperties.SetName(_slider, "Lautstärke von " + app.Name);
        _slider.ValueChanged += (_, _) => { if (_loading) return; _touched = Environment.TickCount64; _mixer.SetLevel(Key, _slider.Value / 100); };
        MouseWheel += (_, e) => { if (_slider.IsMouseOver) { _slider.Value += Math.Sign(e.Delta) * 2; e.Handled = true; } };

        (_value.Width, _value.TextAlignment) = (46, TextAlignment.Right);
        _mute = Ui.Icon("\uE767", () => { _touched = Environment.TickCount64; _mixer.SetMuted(Key, !_app.Muted); }, app.Name + " stummschalten", 14, 32);
        _mute.Margin = new Thickness(6, 0, 0, 0);
        Children.Add(Ui.Columns((Ui.Auto, icon), (Ui.Star, Ui.Column(0, name, _slider, _peak)), (Ui.Auto, _value), (Ui.Auto, _mute)));
        Show(app);
    }

    private static async Task<ImageSource?> Load(AppVolume app, VortexHost host)
    {
        if (app.AppId is not null && await host.Icons.GetAsync(AppEntry.ToShellPath(app.AppId), 64) is { } store) return store;
        return app.ExePath is null ? null : await host.Icons.GetAsync(app.ExePath, 64);
    }

    public void Show(AppVolume app)
    {
        _app = app;
        _loading = true;
        // Kurz nach einer eigenen Änderung kann noch ein älterer Stand eintreffen. Er soll den Regler nicht zurückziehen.
        if (!_slider.IsMouseCaptureWithin && Environment.TickCount64 - _touched > 350) _slider.Value = Math.Round(app.Level * 100);
        _loading = false;
        _value.Text = app.Muted ? "Stumm" : $"{Math.Round(app.Level * 100)} %";
        _mute.Content = VolumeControl.Glyph(new VolumeState(true, app.Level, app.Muted, ""));
        _mute.SetResourceReference(Control.ForegroundProperty, app.Muted ? "AccentBrightBrush" : "TextBrush");
        _slider.Opacity = app.Muted ? 0.45 : 1;
    }

    /// <summary>Der Pegel steigt sofort und fällt weich, damit er nicht flackert.</summary>
    public void ShowPeak(double peak) => _peak.Value = Math.Max(peak, _peak.Value * 0.8 - 0.004);
}

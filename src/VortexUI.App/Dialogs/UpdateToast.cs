using System.Windows.Interop;
using System.Windows.Threading;

namespace VortexUI.App;

/// <summary>Hinweis unten rechts. Nimmt nie den Fokus und stört daher weder Tippen noch Spiele.</summary>
public sealed class UpdateToast : Window
{
    private const double ToastWidth = 444, Gap = 18;

    private readonly VortexHost _host;
    private readonly GlassPanel _glass = new() { Tint = 0.88, ShowShadow = true };
    private readonly ProgressLine _line = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBlock _percent = Ui.Text("", 12, "TextDimBrush");
    private readonly DispatcherTimer _dismiss;
    private readonly Action _build;
    private bool _answered;
    private WallpaperFrame? _frame;

    private UpdateToast(VortexHost host, Func<UpdateToast, UIElement> content, bool followsState, double seconds)
    {
        _host = host;
        Title = "VortexUI Update";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SizeToContent = SizeToContent.Height;
        Width = ToastWidth;
        Content = _glass;
        _build = () => { _glass.Child = new Border { Child = content(this), Padding = new Thickness(20, 18, 20, 18) }; };
        _build();
        _dismiss = new DispatcherTimer(TimeSpan.FromSeconds(seconds), DispatcherPriority.Background, (_, _) => OnDismiss(), Dispatcher);
        MouseEnter += (_, _) => _dismiss.Stop();
        MouseLeave += (_, _) => _dismiss.Start();
        SizeChanged += (_, _) => Place();
        if (followsState) host.Updates.Changed += OnState;
        host.Updates.ProgressChanged += OnProgress;
        Closed += (_, _) => { _dismiss.Stop(); host.Updates.Changed -= OnState; host.Updates.ProgressChanged -= OnProgress; };
        SourceInitialized += (_, _) => Native.AddExStyle(new WindowInteropHelper(this).Handle, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE, Native.WS_EX_APPWINDOW);
    }

    public async void Present()
    {
        Place();
        Show();
        Anim.FadeIn(_glass, 260, 16);
        _frame = await _host.Wallpaper.GetAsync(_host.Desktop.Windows.FirstOrDefault()?.Monitor ?? Monitors.GetAll().First());
        Place();
    }

    private void Place()
    {
        var area = SystemParameters.WorkArea;
        // Eine VortexUI-Leiste am unteren Rand reserviert nicht immer Platz, etwa wenn sie schwebt oder sich ausblendet.
        var bar = _host.Settings.Current.Taskbar;
        var below = _host.IsActive && bar.Edge == DockEdge.Bottom && area.Bottom > SystemParameters.PrimaryScreenHeight - 1 ? bar.Size + bar.Margin : 0;
        Left = area.Right - ToastWidth - Gap;
        Top = area.Bottom - Math.Max(ActualHeight, 120) - Gap - below;
        _glass.SetBackdrop(_frame, new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight), new Point(Left, Top));
    }

    private void OnState()
    {
        if (_answered && _host.Updates.Phase == UpdatePhase.Idle && _host.Updates.Error.Length == 0) return;
        if (_host.Updates.Available is null) { Close(); return; }
        _build();
    }

    private void OnProgress() { _line.Value = _host.Updates.Progress; _percent.Text = $"{_host.Updates.Progress * 100:0} %"; }

    private void OnDismiss()
    {
        _dismiss.Stop();
        if (_host.Updates.Phase == UpdatePhase.Downloading) return;
        if (!_answered) _host.Updates.RemindLater(TimeSpan.FromHours(6));
        Close();
    }

    private Button Button(string text, Action click, string style = "CardButton")
    {
        var button = Ui.Button(text, () => { _answered = true; click(); }, style);
        (button.Focusable, button.Margin, button.Padding) = (false, new Thickness(0, 8, 8, 0), new Thickness(12, 8, 12, 8));
        return button;
    }

    private static UIElement Head(string over, string title, string? detail, bool strong = false)
    {
        var small = Ui.Text(over, 11, "AccentBrightBrush", FontWeights.Bold);
        var big = Ui.Text(title, 17, weight: FontWeights.SemiBold, display: true);
        (big.TextWrapping, big.Margin) = (TextWrapping.Wrap, new Thickness(0, 2, 0, 0));
        var text = Ui.Column(0, small, big);
        if (detail is not null) text.Children.Add(Ui.Row(10, Ui.Text(detail, 12.5, "TextDimBrush")).With(p => p.Margin = new Thickness(0, 5, 0, 0)));
        return Ui.Columns((Ui.Auto, Ui.Logo(40).With(l => (l.VerticalAlignment, l.Margin) = (VerticalAlignment.Top, new Thickness(0, 2, 16, 0)))), (Ui.Star, text));
    }

    private static TextBlock Paragraph(string text, string brush = "TextDimBrush")
    {
        var block = Ui.Text(text, 13, brush);
        (block.TextWrapping, block.TextTrimming, block.LineHeight, block.Margin) = (TextWrapping.Wrap, TextTrimming.None, 19, new Thickness(0, 12, 0, 0));
        return block;
    }

    /// <summary>„Neue Version verfügbar“, mit Fortschritt und Abschluss im selben Fenster.</summary>
    public static UpdateToast Offer(VortexHost host) => new(host, toast => toast.OfferContent(), followsState: true, seconds: 75);

    private UIElement OfferContent()
    {
        var updates = _host.Updates;
        var release = updates.Available!;
        var panel = new StackPanel();
        switch (updates.Phase)
        {
            case UpdatePhase.Downloading:
                panel.Children.Add(Head("VORTEXUI UPDATE", $"Version {release.Version} wird geladen", null));
                panel.Children.Add(Ui.Columns((Ui.Star, _line.Detach()), (Ui.Auto, _percent.Detach().With(p => p.Margin = new Thickness(12, 0, 0, 0)))).With(g => g.Margin = new Thickness(0, 14, 0, 0)));
                panel.Children.Add(Button("Abbrechen", updates.CancelDownload).With(b => b.HorizontalAlignment = HorizontalAlignment.Left));
                OnProgress();
                return panel;
            case UpdatePhase.Ready:
                panel.Children.Add(Head("VORTEXUI UPDATE", $"Version {release.Version} ist bereit", null));
                panel.Children.Add(Paragraph(_host.Settings.Current.Updates.AskBeforeInstall
                    ? "Die Datei ist geladen und geprüft. Zum Installieren startet VortexUI neu, deine Einstellungen bleiben erhalten."
                    : "Du musst nichts tun: Installiert wird von selbst, sobald du fünf Minuten nicht am PC bist. Wenn du magst, geht es auch sofort."));
                var ready = new WrapPanel { Margin = new Thickness(0, 6, 0, 0), Children = { Button("Neu starten und installieren", Update, "AccentButton"), Button("Später erinnern", Later), Button("Änderungen", Changes) } };
                if (_host.Settings.Current.Updates.AskBeforeInstall) ready.Children.Add(Button("Künftig automatisch", Always));
                panel.Children.Add(ready);
                return panel;
        }
        panel.Children.Add(Head("VORTEXUI UPDATE AVAILABLE", "Eine neue Version ist verfügbar!", $"Version {release.Version} · {ReleaseNotes.Date(release)} · {ReleaseNotes.Name(release.Kind)}"));
        if (updates.Error.Length > 0) panel.Children.Add(Paragraph(updates.Error, "TextBrush"));
        else
        {
            panel.Children.Add(ReleaseNotes.Groups(release.Changes, 12.5, 2).With<UIElement>(e => ((FrameworkElement)e).Margin = new Thickness(0, 14, 0, 0)));
            if (updates.DownloadText.Length > 0) panel.Children.Add(Paragraph("Download: " + updates.DownloadText, "TextFaintBrush"));
        }
        panel.Children.Add(new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0, 8, -8, 0), Children = { Button("Jetzt aktualisieren", Update, "AccentButton"), Button("Später erinnern", Later), Button("Dieses Update überspringen", Skip), Button("Änderungsübersicht anzeigen", Changes) } });
        return panel;

        async void Update() { _dismiss.Stop(); await updates.UpdateNowAsync(); if (updates.Phase is not (UpdatePhase.Idle or UpdatePhase.Installing) || updates.Error.Length > 0) return; Close(); }
        void Later() { updates.RemindLater(TimeSpan.FromDays(1)); Close(); }
        void Always() { _dismiss.Stop(); _answered = false; if (updates.AgreeToAutomatic()) Close(); else _dismiss.Start(); }
        void Skip() { updates.Skip(release.Version); Close(); }
        void Changes() { _answered = false; updates.ShowChanges(updates.Newer); }
    }

    /// <summary>Nach einem gelungenen Update.</summary>
    public static UpdateToast Updated(VortexHost host, string from) => new(host, toast =>
    {
        var release = ReleaseNotes.History.FirstOrDefault(r => r.Number == UpdateService.Current);
        var panel = Ui.Column(0, Head("VORTEXUI UPDATE", $"VortexUI ist jetzt auf Version {UpdateService.Current}", from == UpdateService.Current.ToString() ? null : $"Vorher: {from}"));
        if (release is not null) panel.Children.Add(ReleaseNotes.List(release.Changes.Take(3), 12.5).With<UIElement>(e => ((FrameworkElement)e).Margin = new Thickness(0, 12, 0, 0)));
        panel.Children.Add(new WrapPanel { Margin = new Thickness(0, 8, 0, 0), Children = { toast.Button("Alles klar", toast.Close, "AccentButton"), toast.Button("Updates & Versionen", () => { toast.Close(); host.ShowSettings("updates"); }) } });
        return panel;
    }, followsState: false, seconds: 40);

    /// <summary>Ergebnis eines fehlgeschlagenen Updates oder einer Wiederherstellung der Einstellungen.</summary>
    public static UpdateToast Result(VortexHost host, UpdateOutcome outcome) => new(host, toast =>
    {
        var restored = outcome.Kind == "config";
        var panel = Ui.Column(0, Head(outcome.Success ? "VORTEXUI" : "UPDATE NICHT INSTALLIERT", restored ? outcome.Success ? "Einstellungen wiederhergestellt" : "Wiederherstellen nicht möglich" : $"Du nutzt weiter Version {UpdateService.Current}", null),
            Paragraph(outcome.Message + (!host.Updates.State.Failed.Contains(outcome.To) ? "" : $" Version {outcome.To} wird nicht noch einmal von selbst angeboten.")));
        panel.Children.Add(new WrapPanel { Margin = new Thickness(0, 6, 0, 0), Children = { toast.Button("Alles klar", toast.Close, "AccentButton"), toast.Button("Updates & Versionen", () => { toast.Close(); host.ShowSettings("updates"); }) } });
        return panel;
    }, followsState: false, seconds: 120);
}

internal static class ElementExtensions
{
    /// <summary>Löst ein Element aus seinem bisherigen Platz, damit es in einem neu gebauten Inhalt weiterverwendet werden kann.</summary>
    public static T Detach<T>(this T element) where T : FrameworkElement
    {
        if (element.Parent is Panel panel) panel.Children.Remove(element);
        return element;
    }
}

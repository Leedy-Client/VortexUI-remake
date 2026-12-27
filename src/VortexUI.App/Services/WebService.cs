using System.Diagnostics;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace VortexUI.App;

/// <summary>
/// Gemeinsame WebView2-Umgebungen. Cookies und Anmeldungen liegen in eigenen Ordnern, getrennt vom normalen Browser.
/// Webseiten bekommen keinerlei Zugriff auf VortexUI oder Windows.
/// </summary>
public sealed class WebService(VortexHost host)
{
    public const string LocalHost = "vortexui.example"; // Reservierte Domain, kann nie auf eine fremde Seite zeigen.

    private Task<CoreWebView2Environment>? _pages, _stream;
    private readonly List<WeakReference<WebView2CompositionControl>> _open = [];
    private static readonly DependencyProperty? FpsDivider = typeof(WebView2CompositionControl).GetField("FpsDividerProperty",
        System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)?.GetValue(null) as DependencyProperty;

    public static string? RuntimeVersion
    {
        get
        {
            try { return CoreWebView2Environment.GetAvailableBrowserVersionString(); }
            catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or DllNotFoundException or BadImageFormatException) { return null; }
        }
    }

   private static Task<CoreWebView2Environment> Create(string folder, string arguments) =>
        CoreWebView2Environment.CreateAsync(null, folder, new CoreWebView2EnvironmentOptions(arguments, "de")
        {
            AreBrowserExtensionsEnabled = false,
            IsCustomCrashReportingEnabled = true, // Absturzberichte bleiben lokal, statt an Microsoft zu gehen.
        });

    private Task<CoreWebView2Environment> Environment(bool stream) => stream
        ? _stream ??= Create(Path.Combine(VortexPaths.Web, "video"), "--autoplay-policy=no-user-gesture-required")
        : _pages ??= Create(Path.Combine(VortexPaths.Web, "widgets"), "");

    /// <summary>Startet die Engine in einem Steuerelement und verriegelt sie. Wirft eine verständliche Meldung, wenn das nicht geht.</summary>
    public async Task<CoreWebView2> PrepareAsync(WebView2CompositionControl view, bool stream)
    {
        if (RuntimeVersion is null) throw new InvalidOperationException("Die WebView2-Laufzeit von Microsoft fehlt. Sie gehört zu Windows 11 und lässt sich über microsoft.com/edge/webview2 nachinstallieren.");
        await view.EnsureCoreWebView2Async(await Environment(stream));
        _open.Add(new(view));
        var core = view.CoreWebView2;
        var s = core.Settings;
        s.AreDevToolsEnabled = false;
        s.AreHostObjectsAllowed = false;
        s.IsWebMessageEnabled = stream; // Nur die eigene lokale Seite darf Nachrichten schicken.
        s.IsStatusBarEnabled = false;
        s.IsPasswordAutosaveEnabled = false;
        s.IsGeneralAutofillEnabled = false;
        s.AreDefaultContextMenusEnabled = !stream;
        s.AreBrowserAcceleratorKeysEnabled = !stream;
        core.PermissionRequested += (_, e) =>
        {
            // Kamera, Mikrofon, Standort, Benachrichtigungen, Zwischenablage: ein Desktop-Widget braucht nichts davon.
            e.State = CoreWebView2PermissionState.Deny;
            e.SavesInProfile = false;
            e.Handled = true;
        };
        core.LaunchingExternalUriScheme += (_, e) => { e.Cancel = true; Log.Info("Web: Aufruf eines externen Programms verhindert."); };
        core.NavigationStarting += (_, e) =>
        {
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "about" or "data" or "blob") return;
            e.Cancel = true;
        };
        core.DownloadStarting += (_, e) =>
        {
            e.Cancel = true;
            e.Handled = true;
            host.Desktop.ShowToast("Downloads sind in Widgets aus. Öffne die Seite dafür im Browser.", 4);
        };
        core.NewWindowRequested += (_, e) => OnNewWindow(e, stream);
        core.NavigationCompleted += Settle;
        return core;

        // Die Aufnahmefläche des Steuerelements übernimmt ihre Größe erst bei einer Änderung nach dem ersten Bild.
        // Ohne diesen Anstoß erscheint die Seite gelegentlich verkleinert in einer Ecke.
        async void Settle(object? sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            core.NavigationCompleted -= Settle;
            foreach (var wait in new[] { 250, 1500 })
            {
                await Task.Delay(wait);
                var margin = view.Margin;
                view.Margin = new Thickness(margin.Left, margin.Top, margin.Right + 1, margin.Bottom + 1);
                await Task.Delay(100);
                view.Margin = margin;
            }
        }
    }

    /// <summary>
    /// Neue Fenster gehen in den normalen Browser. Ausnahme sind kleine Anmeldefenster, die eine Seite nach einem Klick
    /// mit fester Größe öffnet: Sie müssen in derselben Sitzung bleiben, sonst käme die Anmeldung nie im Widget an.
    /// </summary>
    private async void OnNewWindow(CoreWebView2NewWindowRequestedEventArgs e, bool stream)
    {
        if (!stream && e.IsUserInitiated && e.WindowFeatures.HasSize)
        {
            var deferral = e.GetDeferral();
            try { e.NewWindow = await new WebPopup(host).OpenAsync(e.WindowFeatures); e.Handled = true; }
            catch (Exception ex) { Log.Error("Anmeldefenster", ex); e.Handled = true; }
            finally { deferral.Complete(); }
            return;
        }
        e.Handled = true;
        if (e.IsUserInitiated) OpenInBrowser(e.Uri);
    }

    /// <summary>
    /// Begrenzt, wie oft das Bild einer Seite übernommen wird. Ohne Grenze geschieht das mit der vollen Rate des Monitors,
    /// bei 164 Hz kostet eine einzige Seite dann über ein Zehntel eines Kerns. "FpsDivider" ist im Paket dokumentiert, aber
    /// nicht öffentlich, daher der Weg über das Feld. Fehlt die Eigenschaft einmal, laufen Seiten ungebremst.
    /// Achtung: Der Teiler verwirft Bilder ersatzlos, auch das letzte nach einer einzelnen Änderung. 0 bedeutet ohne Grenze.
    /// </summary>
    public static void SetFrameRate(WebView2CompositionControl view, int framesPerSecond)
    {
        if (PresentationSource.FromVisual(view) is not System.Windows.Interop.HwndSource source) return;
        var divider = framesPerSecond <= 0 ? 1 : Math.Max(1, (int)Math.Round(Monitors.RefreshRate(source.Handle) / (double)framesPerSecond));
        if (FpsDivider is not null && !Equals(view.GetValue(FpsDivider), divider)) view.SetValue(FpsDivider, divider);
    }

    public static int GetFrameDivider(WebView2CompositionControl view) => FpsDivider is null ? 1 : (int)view.GetValue(FpsDivider);

    public static void OpenInBrowser(string url)
    {
        if (WebAddress.Parse(url, out _) is { } address) Launcher.Open(address.Uri.AbsoluteUri, address.Host);
    }

    public long StoredBytes()
    {
        try { return Directory.Exists(VortexPaths.Web) ? new DirectoryInfo(VortexPaths.Web).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => { try { return f.Length; } catch (IOException) { return 0; } }) : 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// <summary>Löscht Cookies, Anmeldungen, Cache und lokalen Speicher aller Website-Widgets und des Web-Videos.</summary>
    public async Task<bool> ClearAsync()
    {
        try
        {
            var cleared = new HashSet<string>();
            foreach (var reference in _open)
                if (reference.TryGetTarget(out var view) && view.CoreWebView2 is { } core && cleared.Add(core.Environment.UserDataFolder))
                    await core.Profile.ClearBrowsingDataAsync();
            foreach (var folder in new[] { "widgets", "video" }.Select(n => Path.Combine(VortexPaths.Web, n)))
                if (!cleared.Contains(folder) && Directory.Exists(folder) && (folder.EndsWith("video") ? _stream : _pages) is null) Directory.Delete(folder, true);
            foreach (var reference in _open) if (reference.TryGetTarget(out var view) && view.CoreWebView2 is { } core) core.Reload();
            return true;
        }
        catch (Exception ex) { Log.Error("Webdaten löschen", ex); return false; }
    }
}

/// <summary>Kleines Fenster für Anmeldungen, die eine Seite in einem Widget anstößt. Zeigt immer den Namen der geöffneten Seite.</summary>
public sealed class WebPopup : Window
{
    private readonly VortexHost _host;
    private readonly WebView2CompositionControl _view = new();
    private readonly TextBlock _address = Ui.Text("", 12.5);
    private readonly TextBlock _lock = Ui.Glyph("\uE72E", 12, "AccentBrightBrush");

    public WebPopup(VortexHost host)
    {
        _host = host;
        Title = "Anmeldung";
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = ThemeService.Solid(host.Theme.Panel);
        var bar = new Border { Padding = new Thickness(14, 8, 14, 8), Child = Ui.Row(8, _lock, _address) }.Res(Border.BackgroundProperty, "PopupBrush");
        var root = new DockPanel();
        root.Children.Add(bar.Dock(Dock.Top));
        root.Children.Add(_view);
        Content = root;
        Closed += (_, _) => _view.Dispose();
        SourceInitialized += (_, _) =>
        {
            var dark = 1;
            Native.DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(this).Handle, 20 /* IMMERSIVE_DARK_MODE */, ref dark, 4);
        };
    }

    public async Task<CoreWebView2> OpenAsync(CoreWebView2WindowFeatures features)
    {
        Width = Math.Clamp(features.HasSize ? features.Width : 520, 420, 1000);
        Height = Math.Clamp(features.HasSize ? features.Height : 680, 420, 900) + 60;
        Show();
        Activate();
        var core = await _host.Web.PrepareAsync(_view, stream: false);
        core.WindowCloseRequested += (_, _) => Close();
        core.SourceChanged += (_, _) =>
        {
            if (!Uri.TryCreate(core.Source, UriKind.Absolute, out var uri)) return;
            var secure = uri.Scheme == "https";
            _address.Text = secure ? uri.Host : $"Unverschlüsselt: {uri.Host}";
            _lock.Text = secure ? "\uE72E" : "\uE7BA";
            _lock.Res(TextBlock.ForegroundProperty, secure ? "AccentBrightBrush" : "DangerBrush");
        };
        return core;
    }
}
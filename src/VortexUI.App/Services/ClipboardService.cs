using System.Windows.Threading;

namespace VortexUI.App;

/// <summary>Merkt sich kopierte Texte, solange ein Widget sie zeigt. Nichts davon wird gespeichert.</summary>
public sealed class ClipboardService
{
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(700) };
    private readonly ClipHistory _history = new();
    private Action? _changed;
    private long _version = -1;

    public IReadOnlyList<string> Items => _history.Items;

    public event Action? Changed
    {
        add { _changed += value; if (_timer.IsEnabled) return; _timer.Start(); Look(); }
        remove { _changed -= value; if (_changed is null) _timer.Stop(); }
    }

    public ClipboardService() => _timer.Tick += (_, _) => Look();

    private void Look()
    {
        var version = ClipboardReader.Version;
        if (version == _version) return;
        _version = version;
        if (_history.Add(ClipboardReader.Text())) _changed?.Invoke();
    }

    public bool Copy(string text)
    {
        try { Clipboard.SetText(text); return true; }
        catch (System.Runtime.InteropServices.COMException ex) { Log.Warn("Zwischenablage: " + ex.Message); return false; }
    }

    public void Remove(string text) { _history.Remove(text); _changed?.Invoke(); }
    public void Clear() { _history.Clear(); _changed?.Invoke(); }
}

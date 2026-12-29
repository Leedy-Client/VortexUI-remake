using System.Windows.Threading;

namespace VortexUI.App;

/// <summary>Ein gemeinsamer Sekundentakt für Uhren und Fortschrittsanzeigen, ausgerichtet auf den Sekundenwechsel.</summary>
public sealed class Ticker
{
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background);
    private Action? _tick;

    public Ticker() => _timer.Tick += (_, _) =>
    {
        Align();
        _tick?.Invoke();
    };

    public event Action Tick
    {
        add { _tick += value; if (!_timer.IsEnabled) { Align(); _timer.Start(); } }
        remove { _tick -= value; if (_tick is null) _timer.Stop(); }
    }

    private void Align() => _timer.Interval = TimeSpan.FromMilliseconds(1005 - DateTime.Now.Millisecond);
}

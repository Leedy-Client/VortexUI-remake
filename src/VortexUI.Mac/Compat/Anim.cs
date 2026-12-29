using System.Diagnostics;
using Avalonia.Threading;

namespace VortexUI.App;

/// <summary>Kurze Bewegungen mit denselben Aufrufen wie unter Windows. Ein einziger Takt bedient alle, ohne Bewegung ruht er.</summary>
public static class Anim
{
    private sealed record Run(AvaloniaObject Target, AvaloniaProperty Property, double From, double To, TimeSpan Start, TimeSpan Length, Func<double, double> Ease, Action? Done, bool Endless = false);

    private static readonly List<Run> Running = [];
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static bool _waiting;

    private static AnimationSettings Config => VortexHost.Current.Settings.Current.Animations;
    public static bool Enabled => Config.Enabled && SystemParameters.ClientAreaAnimation;
    public static readonly Func<double, double> Out = t => 1 - Math.Pow(1 - t, 3);
    /// <summary>Schießt leicht über das Ziel hinaus und kommt zurück.</summary>
    public static readonly Func<double, double> Spring = t => { var r = 1 - t; return 1 - (r * r * r - r * 0.35 * Math.Sin(r * Math.PI)); };

    public static TimeSpan Time(double ms) => TimeSpan.FromMilliseconds(ms / Config.Speed);

    /// <summary>Bewegt zum Zielwert. Sind Animationen aus, wird der Wert sofort gesetzt.</summary>
    public static void To(AvaloniaObject target, AvaloniaProperty property, double value, double ms, Func<double, double>? ease = null, Action? done = null, double? from = null)
    {
        Stop(target, property);
        if (!Enabled) { target.SetValue(property, value); done?.Invoke(); return; }
        var start = from ?? (double)target.GetValue(property)!;
        target.SetValue(property, start);
        Running.Add(new Run(target, property, start, value, Clock.Elapsed, Time(ms), ease ?? Out, done));
        Wait();
    }

    public static void FadeIn(Control element, double ms = 180, double slideY = 10)
    {
        if (!Enabled) { Stop(element, Visual.OpacityProperty); element.Opacity = 1; return; }
        To(element, Visual.OpacityProperty, 1, ms, from: 0);
        if (slideY == 0) return;
        var move = new TranslateTransform();
        element.RenderTransform = move;
        To(move, TranslateTransform.YProperty, 0, ms * 1.4, from: slideY);
    }

    /// <summary>Pendelt endlos zwischen zwei Winkeln.</summary>
    internal static void Swing(RotateTransform turn, double angle, double seconds)
    {
        Stop(turn, RotateTransform.AngleProperty);
        Running.Add(new Run(turn, RotateTransform.AngleProperty, -angle, angle, Clock.Elapsed, TimeSpan.FromSeconds(seconds), t => (1 - Math.Cos(t * Math.PI)) / 2, null, Endless: true));
        Wait();
    }

    /// <summary>Hält eine Bewegung an. Der gemeinsame Quelltext übergibt hier immer null und setzt den Wert danach selbst.</summary>
    public static void BeginAnimation(this AvaloniaObject target, AvaloniaProperty property, object? animation) => Stop(target, property);

    private static void Stop(AvaloniaObject target, AvaloniaProperty property)
    {
        var index = Running.FindIndex(r => ReferenceEquals(r.Target, target) && r.Property == property);
        if (index < 0) return;
        var endless = Running[index].Endless;
        Running.RemoveAt(index);
        if (endless) target.SetValue(property, 0.0);
    }

    private static void Frame()
    {
        _waiting = false;
        var now = Clock.Elapsed;
        try
        {
            foreach (var run in Running.ToArray())
            {
                if (!Running.Contains(run)) continue; // Eine andere Bewegung hat sie gerade beendet.
                var t = (now - run.Start) / run.Length;
                if (run.Endless) t = t % 2 is var u && u > 1 ? 2 - u : u;
                run.Target.SetValue(run.Property, t >= 1 ? run.To : run.From + (run.To - run.From) * run.Ease(t));
                if (t < 1 || run.Endless) continue;
                Running.Remove(run);
                run.Done?.Invoke();
            }
        }
        finally { Wait(); }
    }

    private static void Wait()
    {
        if (_waiting || Running.Count == 0) return;
        _waiting = true;
        // Zum Pendeln genügen 24 Bilder je Sekunde, das schont den Akku.
        if (Running.TrueForAll(r => r.Endless)) DispatcherTimer.RunOnce(Frame, TimeSpan.FromMilliseconds(41));
        else if (Window.All.Find(w => w.IsVisible) is { } window) window.RequestAnimationFrame(_ => Frame());
        else DispatcherTimer.RunOnce(Frame, TimeSpan.FromMilliseconds(16));
    }
}

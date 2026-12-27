using System.Text.Json.Serialization;

namespace VortexUI.Core;

public enum TimerKind { Countdown, Stopwatch, Pomodoro }
public enum PomodoroPhase { Focus, Break, LongBreak }

/// <summary>
/// Ein Timer. Gespeichert wird nur, wann er zuletzt gestartet wurde und wie viel davor schon abgelaufen war.
/// Dadurch läuft er ohne Takt im Hintergrund weiter und übersteht auch einen Neustart des Programms.
/// </summary>
public sealed class TimerItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Timer";
    public TimerKind Kind { get; set; }
    public string Color { get; set; } = "#A63BFF";
    public double Seconds { get; set; } = 300;
    /// <summary>Zusätzliche Durchläufe nach dem ersten. -1 = endlos.</summary>
    public int Repeat { get; set; }
    public int Round { get; set; } = 1;
    public bool Notify { get; set; } = true;
    /// <summary>Alarmton. Leer = Vorgabe, "aus" = stumm.</summary>
    public string Tone { get; set; } = "";
    public DateTime? StartedUtc { get; set; }
    public double ElapsedBefore { get; set; }
    /// <summary>Nachträgliche Verlängerung des laufenden Abschnitts in Sekunden.</summary>
    public double Extra { get; set; }
    public DateTime? FinishedUtc { get; set; }
    /// <summary>In der Mehrfach-Liste angelegt und dort sichtbar.</summary>
    public bool Listed { get; set; }
    public List<double> Laps { get; set; } = [];

    public PomodoroPhase Phase { get; set; }
    public double FocusMinutes { get; set; } = 25;
    public double BreakMinutes { get; set; } = 5;
    public double LongBreakMinutes { get; set; } = 15;
    public int LongBreakEvery { get; set; } = 4;
    public int FocusDone { get; set; }
    public bool AutoContinue { get; set; } = true;

    [JsonIgnore] public bool IsRunning => StartedUtc is not null;
    [JsonIgnore] public bool IsFinished => FinishedUtc is not null;

    /// <summary>Länge des laufenden Abschnitts in Sekunden. Eine Stoppuhr hat keine.</summary>
    [JsonIgnore] public double Length => Kind switch
    {
        TimerKind.Pomodoro => 60 * Phase switch { PomodoroPhase.Focus => FocusMinutes, PomodoroPhase.Break => BreakMinutes, _ => LongBreakMinutes } + Extra,
        TimerKind.Stopwatch => double.PositiveInfinity,
        _ => Seconds + Extra,
    };

    public double Elapsed(DateTime nowUtc) => Math.Max(0, ElapsedBefore + (StartedUtc is { } s ? (nowUtc - s).TotalSeconds : 0));
    public double Remaining(DateTime nowUtc) => Math.Max(0, Length - Elapsed(nowUtc));
    public double Progress(DateTime nowUtc) => Kind == TimerKind.Stopwatch || Length <= 0 ? 0 : Math.Clamp(Elapsed(nowUtc) / Length, 0, 1);
    /// <summary>Zeitpunkt des Ablaufs oder null, wenn der Timer steht.</summary>
    public DateTime? DueUtc => StartedUtc is { } s && Kind != TimerKind.Stopwatch ? s.AddSeconds(Length - ElapsedBefore) : null;

    public void Start(DateTime nowUtc)
    {
        if (IsRunning) return;
        if (IsFinished || Kind != TimerKind.Stopwatch && Remaining(nowUtc) <= 0) Reset();
        StartedUtc = nowUtc;
    }

    public void Pause(DateTime nowUtc)
    {
        if (!IsRunning) return;
        ElapsedBefore = Elapsed(nowUtc);
        StartedUtc = null;
    }

    public void Reset()
    {
        (StartedUtc, FinishedUtc, ElapsedBefore, Extra, Round) = (null, null, 0, 0, 1);
        Laps.Clear();
        if (Kind == TimerKind.Pomodoro) (Phase, FocusDone) = (PomodoroPhase.Focus, 0);
    }

    public void AddTime(double seconds, DateTime nowUtc)
    {
        if (Kind == TimerKind.Stopwatch) return;
        if (IsFinished) { Reset(); (ElapsedBefore, Extra) = (Math.Max(0, Length - seconds), Math.Max(0, seconds - Length)); StartedUtc = nowUtc; return; }
        Extra += seconds;
    }

    public void AddLap(DateTime nowUtc) { if (Kind == TimerKind.Stopwatch && IsRunning) Laps.Add(Elapsed(nowUtc)); }

    /// <summary>
    /// Schließt fällige Abschnitte ab und gibt zurück, was abgelaufen ist. Wurde der PC zwischendurch ausgeschaltet,
    /// zählt der tatsächliche Ablaufzeitpunkt, nicht der Moment des Nachholens.
    /// </summary>
    public TimerEvent? Advance(DateTime nowUtc)
    {
        if (DueUtc is not { } due || due > nowUtc) return null;
        var length = Length;
        Extra = 0;
        if (Kind == TimerKind.Pomodoro)
        {
            var ended = Phase;
            if (ended == PomodoroPhase.Focus) FocusDone++;
            Phase = ended != PomodoroPhase.Focus ? PomodoroPhase.Focus : LongBreakEvery > 0 && FocusDone % LongBreakEvery == 0 ? PomodoroPhase.LongBreak : PomodoroPhase.Break;
            ElapsedBefore = 0;
            // Nach langer Abwesenheit nicht rückwirkend Dutzende Runden abspielen.
            StartedUtc = !AutoContinue ? null : (nowUtc - due).TotalSeconds < Length ? due : nowUtc;
            return new(this, due, ended == PomodoroPhase.Focus ? "Fokuszeit geschafft" : "Pause vorbei", $"Jetzt: {PhaseName(Phase)}");
        }
        if (Repeat < 0 || Round <= Repeat)
        {
            var missed = Length > 0 ? (int)Math.Min(100_000, Math.Floor((nowUtc - due).TotalSeconds / Length)) : 0;
            if (Repeat >= 0) missed = Math.Min(missed, Repeat - Round);
            missed = Math.Max(0, missed);
            Round += 1 + missed;
            ElapsedBefore = 0;
            StartedUtc = due.AddSeconds(missed * Length);
            return new(this, due, $"{Name} ist abgelaufen", Repeat < 0 ? $"Runde {Round} läuft" : $"Runde {Round} von {Repeat + 1} läuft");
        }
        (StartedUtc, ElapsedBefore, FinishedUtc) = (null, Length, due); // Ohne Verlängerung gilt wieder die eingestellte Dauer.
        return new(this, due, $"{Name} ist abgelaufen", Format(length));
    }

    public static string PhaseName(PomodoroPhase phase) => phase switch { PomodoroPhase.Focus => "Fokus", PomodoroPhase.Break => "Kurze Pause", _ => "Lange Pause" };

    public static string Format(double seconds, bool tenths = false)
    {
        // Countdown zeigt die angebrochene Sekunde noch an: 0:01, bis wirklich null erreicht ist.
        var t = TimeSpan.FromSeconds(tenths ? Math.Floor(seconds * 10) / 10 : Math.Ceiling(seconds - 0.0005));
        var text = t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
        return tenths ? $"{text},{t.Milliseconds / 100}" : text;
    }

    /// <summary>Liest "5", "5:30", "1:20:00", "90s", "1h 30m" oder "25 min". Eine Zahl allein sind Minuten.</summary>
    public static bool TryParseDuration(string? text, out double seconds)
    {
        seconds = 0;
        text = (text ?? "").Trim().ToLowerInvariant().Replace(',', '.');
        if (text.Length == 0) return false;
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        if (text.Contains(':'))
        {
            var parts = text.Split(':');
            if (parts.Length > 3) return false;
            foreach (var part in parts)
            {
                if (!int.TryParse(part, System.Globalization.NumberStyles.None, culture, out var n) || n > 99_999) return false;
                seconds = seconds * 60 + n;
            }
        }
        else
        {
            var matches = System.Text.RegularExpressions.Regex.Matches(text, @"(\d+(?:\.\d+)?)\s*([a-z]*)");
            if (matches.Count == 0 || matches.Sum(m => m.Length) + text.Count(char.IsWhiteSpace) < text.Length) return false;
            foreach (System.Text.RegularExpressions.Match m in matches)
            {
                double? unit = m.Groups[2].Value switch { "s" or "sek" or "sekunde" or "sekunden" => 1, "" or "m" or "min" or "minute" or "minuten" => 60, "h" or "std" or "stunde" or "stunden" => 3600, _ => null };
                if (unit is null) return false;
                seconds += double.Parse(m.Groups[1].Value, culture) * unit.Value;
            }
        }
        return seconds is >= 1 and <= 359_999;
    }
}

public sealed record TimerEvent(TimerItem Timer, DateTime DueUtc, string Title, string Detail);

public sealed class TimerCollection
{
    public List<TimerItem> Items { get; set; } = [];

    public void Normalize()
    {
        Items ??= [];
        Items.RemoveAll(t => t is null || string.IsNullOrEmpty(t.Id));
        foreach (var t in Items)
        {
            t.Name ??= "Timer"; t.Color ??= "#A63BFF"; t.Tone ??= ""; t.Laps ??= [];
            if (!double.IsFinite(t.Seconds) || t.Seconds < 1) t.Seconds = 300;
            if (!double.IsFinite(t.ElapsedBefore)) t.ElapsedBefore = 0;
            if (!double.IsFinite(t.Extra)) t.Extra = 0;
            t.FocusMinutes = Math.Clamp(double.IsFinite(t.FocusMinutes) ? t.FocusMinutes : 25, 1, 180);
            t.BreakMinutes = Math.Clamp(double.IsFinite(t.BreakMinutes) ? t.BreakMinutes : 5, 1, 120);
            t.LongBreakMinutes = Math.Clamp(double.IsFinite(t.LongBreakMinutes) ? t.LongBreakMinutes : 15, 1, 180);
        }
    }

    public DateTime? NextDue => Items.Select(t => t.DueUtc).Where(d => d is not null).Min();

    public List<TimerEvent> Advance(DateTime nowUtc) => [.. Items.Select(t => t.Advance(nowUtc)).OfType<TimerEvent>().OrderBy(e => e.DueUtc)];
}

using System.Net.Http;
using System.Text;
using System.Windows.Threading;

namespace VortexUI.App;

/// <summary>
/// Zählt VortexUI für die öffentlichen Nutzerzahlen auf vortextools.de mit. Ohne ein Ja wird nichts gesendet.
/// Was eine Meldung enthält, steht in <see cref="UsageState.Report"/>.
/// </summary>
public sealed class UsageService : IDisposable
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };

    private readonly VortexHost _host;
    private readonly DispatcherTimer _timer;
    private bool _busy, _ended;

    internal UsageState State { get; } = UsageState.Load();
    public bool Allowed => State.Allowed == true;
    /// <summary>Die Frage nach dem Start wurde beantwortet.</summary>
    public event Action? Answered;

    public UsageService(VortexHost host)
    {
        _host = host;
        _timer = new DispatcherTimer(TimeSpan.FromHours(1), DispatcherPriority.Background, (_, _) => OnTimer(), host.Dispatcher) { IsEnabled = false };
    }

    /// <summary>Zum ersten Mal einige Sekunden nach dem Start, wenn die Oberfläche steht. Danach jede Stunde, denn VortexUI läuft oft tagelang.</summary>
    public void Begin()
    {
        _timer.Interval = TimeSpan.FromSeconds(5);
        _timer.Start();
    }

    private void OnTimer()
    {
        _timer.Interval = TimeSpan.FromHours(1);
        _ = CheckAsync();
    }

    public void Allow(bool allowed)
    {
        State.Allowed = allowed;
        State.Save();
        if (allowed) _ = CheckAsync();
    }

    /// <summary>Fragt, falls noch keine Antwort da ist, und meldet sich, falls es erlaubt und heute noch nicht geschehen ist.</summary>
    internal async Task CheckAsync()
    {
        if (_busy || UsageState.Address(_host.Preview, Environment.GetEnvironmentVariable("VORTEXUI_TEST_USAGE")) is not { } address) return;
        _busy = true;
        try
        {
            if (State.Allowed is null) Ask();
            var today = DateOnly.FromDateTime(DateTime.Now);
            if (State.Report(today, UpdateService.Current.ToString(), Os.Pick("windows", "mac")) is not { } report) return;
            using var response = await Task.Run(() => Http.PostAsync(address, new StringContent(report, Encoding.UTF8, "application/json")));
            response.EnsureSuccessStatusCode();
            State.LastReport = today;
            State.Save();
            Log.Info("Für die Nutzerzahlen gemeldet: " + report);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException) { Log.Info("Die Meldung für die Nutzerzahlen kam nicht an, der nächste Versuch folgt in einer Stunde. " + ex.Message); }
        finally { _busy = false; }
    }

    /// <summary>„Ja“ und „Nein“ sehen gleich aus. Esc und die Eingabetaste bedeuten Nein, damit niemand beim Tippen aus Versehen zustimmt.</summary>
    private void Ask()
    {
        if (_host.Updates.HasMessage || _host.Updates.IsBusy() || Application.Current.Windows.OfType<VxDialog>().Any()) { _timer.Interval = TimeSpan.FromMinutes(1); return; }
        var answer = VxDialog.Choose("Darf VortexUI dich mitzählen?",
            "Auf vortextools.de steht, wie viele Leute VortexUI nutzen. Wenn du Ja sagst, meldet sich VortexUI dort höchstens einmal am Tag. Übertragen werden Programm, Version, Windows oder Mac und ob es die erste Meldung überhaupt oder in diesem Monat ist, dazu wie bei jedem Abruf deine IP-Adresse. Gespeichert werden nur Summen je Tag.\n\n" +
            "Ohne dein Ja wird nichts gesendet. Ändern kannst du das jederzeit in den Einstellungen unter „Allgemein“. Mehr dazu steht auf vortextools.de/datenschutz.",
            ("Ja", "CardButton"), ("Nein", "CardButton"));
        if (_ended) return; // VortexUI wurde währenddessen beendet. Das ist keine Antwort, die Frage kommt beim nächsten Start wieder.
        State.Allowed = answer == 0;
        State.Save();
        Answered?.Invoke();
    }

    public void Dispose()
    {
        _ended = true;
        _timer.Stop();
    }
}

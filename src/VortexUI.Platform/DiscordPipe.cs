using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using VortexUI.Core;

namespace VortexUI.Platform;

public sealed class DiscordException(int code, string message) : Exception(message)
{
    /// <summary>Der Zugang gilt nicht (mehr).</summary>
    public const int NotAuthenticated = 4006, InvalidToken = 4009, InvalidClientId = 4000;
    public int Code { get; } = code;
}

/// <summary>
/// Verbindung zur offiziellen lokalen Schnittstelle von Discord (RPC über eine benannte Leitung).
/// Es wird nichts eingeschleust und kein Fenster ferngesteuert: Discord beantwortet Anfragen, für die der Benutzer dort zugestimmt hat.
/// </summary>
public sealed class DiscordPipe : IDisposable
{
    private const string Prefix = "discord-ipc-";

    private readonly NamedPipeClientStream _stream;
    private readonly SemaphoreSlim _write = new(1, 1);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonElement>> _open = new();
    private readonly TaskCompletionSource<JsonElement> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<Exception> _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Kommt aus einem Hintergrundthread und darf ihn nicht aufhalten.</summary>
    public event Action<string, JsonElement>? Event;
    /// <summary>Endet, sobald die Verbindung weg ist.</summary>
    public Task<Exception> Closed => _closed.Task;

    private DiscordPipe(NamedPipeClientStream stream) => _stream = stream;

#if MAC
    [DllImport("libc")] private static extern int getsockopt(int socket, int level, int option, out uint value, ref uint length);
    /// <summary>LOCAL_PEERPID aus sys/un.h.</summary>
    private static bool ServerProcess(NamedPipeClientStream stream, out uint pid) { uint size = 4; return getsockopt((int)stream.SafePipeHandle.DangerousGetHandle(), 0, 2, out pid, ref size) == 0; }
    /// <summary>Discord legt seine Leitung als Datei im Ordner für vorübergehende Dateien an.</summary>
    private static readonly string Place = Path.GetTempPath();
#else
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetNamedPipeServerProcessId(IntPtr pipe, out uint pid);
    private static bool ServerProcess(NamedPipeClientStream stream, out uint pid) => GetNamedPipeServerProcessId(stream.SafePipeHandle.DangerousGetHandle(), out pid);
    private const string Place = @"\\.\pipe\";
#endif

    /// <summary>Läuft Discord und nimmt es Verbindungen an?</summary>
    public static bool IsAvailable(string? testPipe = null) => Names(testPipe).Count > 0;

    public static bool IsDiscord(string processName) => processName.StartsWith("Discord", StringComparison.OrdinalIgnoreCase);

    private static List<string> Names(string? testPipe)
    {
        try
        {
            // Aufzählen statt probieren: Ein Verbindungsversuch ins Leere würde jedes Mal warten.
            return [.. Directory.EnumerateFileSystemEntries(Place).Select(p => Path.GetFileName(p)).Where(n => testPipe is not null ? n == testPipe : n.StartsWith(Prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>macOS erwartet den vollen Pfad, sonst sucht .NET unter einem eigenen Namen.</summary>
    private static string Address(string name) => OperatingSystem.IsWindows() ? name : Path.Combine(Place, name);

    /// <param name="testPipe">Nur für Tests in der Vorschau: Name einer nachgestellten Leitung.</param>
    public static async Task<DiscordPipe?> ConnectAsync(string? testPipe, CancellationToken token)
    {
        foreach (var name in Names(testPipe))
        {
            var stream = new NamedPipeClientStream(".", Address(name), PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try
            {
                await stream.ConnectAsync(800, token);
                // Den Zugang bekommt nur Discord selbst, nicht irgendein Programm, das sich unter diesem Namen anbietet.
                if (testPipe is null && !(ServerProcess(stream, out var pid) && Native.ProcessPath(pid) is { } path && IsDiscord(Path.GetFileName(path)))) { stream.Dispose(); continue; }
                var pipe = new DiscordPipe(stream);
                _ = Task.Run(pipe.ReadAsync, CancellationToken.None);
                return pipe;
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException) { stream.Dispose(); Log.Info($"Discord-Leitung {name}: {ex.Message}"); }
            catch { stream.Dispose(); throw; }
        }
        return null;
    }

    public async Task HandshakeAsync(string clientId, CancellationToken token)
    {
        await SendAsync(DiscordFrame.Handshake, new { v = 1, client_id = clientId }, token);
        await _ready.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
    }

    /// <summary>Schickt einen Befehl und wartet auf die Antwort mit derselben Kennung.</summary>
    public async Task<JsonElement> RequestAsync(string command, object? args = null, string? evt = null, TimeSpan? timeout = null, CancellationToken token = default)
    {
        var nonce = Guid.NewGuid().ToString();
        var answer = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _open[nonce] = answer;
        try
        {
            var message = new Dictionary<string, object> { ["cmd"] = command, ["nonce"] = nonce, ["args"] = args ?? new { } };
            if (evt is not null) message["evt"] = evt;
            await SendAsync(DiscordFrame.Message, message, token);
            return await answer.Task.WaitAsync(timeout ?? TimeSpan.FromSeconds(10), token);
        }
        finally { _open.TryRemove(nonce, out _); }
    }

    private async Task SendAsync(int kind, object content, CancellationToken token)
    {
        if (_closed.Task.IsCompleted) throw new IOException("Die Verbindung zu Discord ist beendet.");
        var frame = DiscordFrame.Encode(kind, JsonSerializer.SerializeToUtf8Bytes(content));
        await _write.WaitAsync(token);
        try { await _stream.WriteAsync(frame, token); }
        catch (ObjectDisposedException) { throw new IOException("Die Verbindung zu Discord ist beendet."); }
        finally { _write.Release(); }
    }

    private async Task ReadAsync()
    {
        Exception reason = new IOException("Discord wurde beendet.");
        try
        {
            var header = new byte[DiscordFrame.HeaderSize];
            while (true)
            {
                await _stream.ReadExactlyAsync(header);
                var (kind, length) = DiscordFrame.ReadHeader(header);
                var body = new byte[length];
                await _stream.ReadExactlyAsync(body);
                if (kind == DiscordFrame.Ping) { await _write.WaitAsync(); try { await _stream.WriteAsync(DiscordFrame.Encode(DiscordFrame.Pong, body)); } finally { _write.Release(); } continue; }
                if (kind is not (DiscordFrame.Message or DiscordFrame.Close)) continue;
                using var document = JsonDocument.Parse(body);
                var root = document.RootElement.Clone();
                if (kind == DiscordFrame.Close) { reason = new DiscordException((int)root.Number("code"), root.Text("message")); break; }
                Dispatch(root);
            }
        }
        catch (Exception ex) when (ex is EndOfStreamException or IOException or ObjectDisposedException or OperationCanceledException) { }
        catch (Exception ex) when (ex is JsonException or InvalidDataException) { reason = ex; }
        _stream.Dispose();
        _closed.TrySetResult(reason);
        _ready.TrySetException(reason);
        _ = _ready.Task.Exception; // Gilt damit als beachtet, auch wenn gerade niemand wartet.
        foreach (var waiting in _open.Values) waiting.TrySetException(reason);
    }

    private void Dispatch(JsonElement root)
    {
        root.Child("data", out var data);
        var evt = root.Text("evt");
        if (root.Text("nonce") is { Length: > 0 } nonce && _open.TryRemove(nonce, out var answer))
        {
            if (evt == "ERROR") answer.TrySetException(new DiscordException((int)data.Number("code"), data.Text("message")));
            else answer.TrySetResult(data);
            return;
        }
        if (root.Text("cmd") != "DISPATCH") return;
        if (evt == "READY") _ready.TrySetResult(data); else Event?.Invoke(evt, data);
    }

    public void Dispose()
    {
        _closed.TrySetResult(new ObjectDisposedException(nameof(DiscordPipe))); // Zuerst: Der Lesevorgang soll das nicht als Abbruch durch Discord melden.
        _stream.Dispose();
    }
}

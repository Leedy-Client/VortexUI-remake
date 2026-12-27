using System.Collections.Concurrent;
using VortexUI.Core;

namespace VortexUI.Platform;

/// <summary>
/// Eigener Thread mit Windows-Nachrichtenschleife. Hooks und der Infobereich laufen hier statt im UI-Thread:
/// Windows entfernt Tastatur-Hooks, die zu langsam antworten, und eine belegte Oberfläche darf Tasten nicht verzögern.
/// </summary>
public sealed class MessageThread : IDisposable
{
    private const uint WmRun = Native.WM_APP + 77;
    private readonly ConcurrentQueue<Action> _queue = new();
    private readonly ManualResetEventSlim _ready = new();
    private readonly Thread _thread;
    private uint _threadId;

    public MessageThread(string name, ThreadPriority priority = ThreadPriority.Normal)
    {
        _thread = new Thread(Loop) { Name = name, IsBackground = true, Priority = priority };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait();
    }

    public void Post(Action action)
    {
        _queue.Enqueue(action);
        Native.PostThreadMessage(_threadId, WmRun, 0, 0);
    }

    public void Invoke(Action action, int timeoutMs = 4000)
    {
        if (Native.GetCurrentThreadId() == _threadId) { action(); return; }
        using var done = new ManualResetEventSlim();
        Exception? error = null;
        Post(() =>
        {
            try { action(); } catch (Exception ex) { error = ex; }
            try { done.Set(); } catch (ObjectDisposedException) { }
        });
        if (!done.Wait(timeoutMs)) Log.Warn($"Thread '{_thread.Name}' antwortet nicht.");
        else if (error is not null) throw new InvalidOperationException(error.Message, error);
    }

    private void Loop()
    {
        _threadId = Native.GetCurrentThreadId();
        Native.PeekMessage(out _, 0, 0, 0, 0); // Legt die Nachrichtenwarteschlange an.
        _ready.Set();
        while (Native.GetMessage(out var msg, 0, 0, 0) > 0)
        {
            if (msg.Hwnd == 0 && msg.Message == WmRun)
            {
                while (_queue.TryDequeue(out var action))
                {
                    try { action(); } catch (Exception ex) { Log.Error($"Fehler im Thread '{_thread.Name}'", ex); }
                }
                continue;
            }
            Native.TranslateMessage(ref msg);
            Native.DispatchMessage(ref msg);
        }
    }

    public void Dispose()
    {
        Native.PostThreadMessage(_threadId, Native.WM_QUIT, 0, 0);
        if (Native.GetCurrentThreadId() != _threadId) _thread.Join(2000);
        _ready.Dispose();
    }
}

/// <summary>STA-Arbeitsthread für Shell-Aufrufe (Symbole, App-Liste), die die Oberfläche nicht blockieren dürfen.</summary>
public sealed class ShellWorker : IDisposable
{
    public static ShellWorker Shared { get; } = new();

    private readonly BlockingCollection<Action> _queue = [];

    private ShellWorker()
    {
        for (var i = 0; i < 2; i++)
        {
            var thread = new Thread(() =>
            {
                foreach (var action in _queue.GetConsumingEnumerable()) action();
            }) { IsBackground = true, Name = $"VortexUI Shell {i}", Priority = ThreadPriority.BelowNormal };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
    }

    public Task<T> Run<T>(Func<T> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Add(() =>
        {
            try { tcs.SetResult(work()); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        return tcs.Task;
    }

    public void Dispose() => _queue.CompleteAdding();
}

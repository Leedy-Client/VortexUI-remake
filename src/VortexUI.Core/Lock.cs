#if !NET9_0_OR_GREATER
namespace System.Threading;

/// <summary>Ersatz für die Sperre aus .NET 9, damit derselbe Quelltext auch für macOS 11 mit .NET 8 übersetzt.</summary>
public sealed class Lock
{
    private readonly object _gate = new();
    public Scope EnterScope() { Monitor.Enter(_gate); return new Scope(_gate); }
    public readonly ref struct Scope(object gate) { public void Dispose() => Monitor.Exit(gate); }
}
#endif

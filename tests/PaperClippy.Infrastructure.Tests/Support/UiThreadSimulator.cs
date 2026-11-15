using System.Collections.Concurrent;

namespace PaperClippy.Infrastructure.Tests.Support;

/// <summary>
/// A dedicated thread with a message loop and a SynchronizationContext, standing in for a WPF UI thread: work posted to it
/// runs one item at a time, so anything that blocks it makes every later item wait.
/// </summary>
public sealed class UiThreadSimulator : IDisposable
{
    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = [];
    private readonly Thread _thread;

    public UiThreadSimulator()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "simulated UI thread" };
        _thread.Start();
    }

    public int ThreadId => _thread.ManagedThreadId;

    public void Post(Action action) => _queue.Add((_ => action(), null));

    private void Loop()
    {
        SynchronizationContext.SetSynchronizationContext(new Context(this));
        foreach (var (callback, state) in _queue.GetConsumingEnumerable())
            callback(state);
    }

    public void Dispose() => _queue.CompleteAdding();

    private sealed class Context(UiThreadSimulator owner) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => owner._queue.Add((d, state));

        public override void Send(SendOrPostCallback d, object? state) => d(state);
    }
}

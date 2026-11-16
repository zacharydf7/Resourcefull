using System.Threading.Channels;

namespace Resourcefull.Testing;

/// <summary>
/// A synchronization context that runs what's posted to it one item at a time on a thread of its own, as a UI thread or
/// a Blazor Server circuit does. Code that blocks that thread while it waits for work posted back to it deadlocks.
/// </summary>
internal sealed class SingleThreadedContext : SynchronizationContext, IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly Channel<(SendOrPostCallback Callback, object? State)> _queue =
        Channel.CreateUnbounded<(SendOrPostCallback, object?)>(new UnboundedChannelOptions { SingleReader = true });

    private SingleThreadedContext() =>
        new Thread(() =>
        {
            SetSynchronizationContext(this);
            while (_queue.Reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult())
            {
                while (_queue.Reader.TryRead(out (SendOrPostCallback Callback, object? State) item)) item.Callback(item.State);
            }
        }) { IsBackground = true }.Start();

    public override void Post(SendOrPostCallback d, object? state) => _queue.Writer.TryWrite((d, state));

    public void Dispose() => _queue.Writer.TryComplete();

    /// <summary>
    /// Runs <paramref name="work"/> on a new context's thread, and throws <see cref="TimeoutException"/> when it doesn't
    /// finish within 30 seconds, as when it deadlocks.
    /// </summary>
    public static async Task<T> RunAsync<T>(Func<Task<T>> work)
    {
        using var context = new SingleThreadedContext();
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Post(async _ =>
        {
            try
            {
                done.SetResult(await work());
            }
            catch (Exception exception)
            {
                done.SetException(exception);
            }
        }, null);
        return await done.Task.WaitAsync(Timeout);
    }
}

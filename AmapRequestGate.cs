using System.Diagnostics;

namespace DjiMinimap;

internal sealed class AmapRequestGate
{
    private static readonly TimeSpan MinimumInterval = TimeSpan.FromSeconds(1.1);
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)];
    private readonly SemaphoreSlim gate = new(1, 1);
    private long? lastStart;

    public async Task<byte[]> Run(Func<CancellationToken, Task<byte[]>> send, CancellationToken ct, Action? retrying = null)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                if (lastStart is long previous)
                {
                    var remaining = MinimumInterval - Stopwatch.GetElapsedTime(previous);
                    if (remaining > TimeSpan.Zero) await Task.Delay(remaining, ct).ConfigureAwait(false);
                }
                ct.ThrowIfCancellationRequested();
                lastStart = Stopwatch.GetTimestamp();
                try { return await send(ct).ConfigureAwait(false); }
                catch (AmapException ex) when (ex.IsQpsLimit && attempt < RetryDelays.Length)
                {
                    retrying?.Invoke();
                    await Task.Delay(RetryDelays[attempt], ct).ConfigureAwait(false);
                }
            }
        }
        finally { gate.Release(); }
    }
}

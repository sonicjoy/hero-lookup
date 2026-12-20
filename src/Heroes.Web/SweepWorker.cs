using Heroes.Core.Services;
using Heroes.Core.Storage;

namespace Heroes.Web;

/// <summary>Runs the sweep: once at start, then after each step's delay. Exits when the sweep stops.</summary>
public sealed class SweepWorker(CatalogueSweep sweep, SweepStore store, SweepOptions options, TimeProvider time, ILogger<SweepWorker> logger) : BackgroundService
{
    public static readonly TimeSpan CallSpacing = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var errors = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan delay;
            try
            {
                var now = time.GetUtcNow();
                var step = await sweep.RunOnceAsync(now, stoppingToken);
                if (step is SweepStep.Stopped)
                {
                    logger.LogWarning("Sweep stopped; restart Heroes.Web after fixing the token to resume");
                    return;
                }
                errors = 0;
                delay = DelayFor(step, store.Read(options.InitialMaxKnownId).SweepCompletedAtMs, now, options.Ttl);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                logger.LogError("Sweep iteration failed: {ErrorType}", e.GetType().Name);
                delay = DelayAfterError(++errors);
            }
            await Task.Delay(delay, time, stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
        }
    }

    /// <summary>After an unexpected error (the database, say), 1 minute doubling to 30, like an API failure's pause.</summary>
    public static TimeSpan DelayAfterError(int consecutiveErrors) =>
        TimeSpan.FromMinutes(Math.Min(30, Math.Pow(2, Math.Min(consecutiveErrors, 6) - 1)));

    /// <summary>
    /// The longest single wait, just under what Task.Delay with a TimeProvider takes (about 49.7 days), so a long Ttl
    /// doesn't throw. Waking early is harmless: a catalogue that is still fresh makes no calls, and the worker waits again.
    /// </summary>
    public static readonly TimeSpan MaxWait = TimeSpan.FromDays(49);

    /// <summary>Called → 10 s; Waiting → until then; Done → until sweep_completed_at + Ttl; never more than <see cref="MaxWait"/>.</summary>
    public static TimeSpan DelayFor(SweepStep step, long? sweepCompletedAtMs, DateTimeOffset now, TimeSpan ttl)
    {
        var delay = step switch
        {
            SweepStep.Waiting w => w.Until - now,
            SweepStep.Done when sweepCompletedAtMs is { } done => DateTimeOffset.FromUnixTimeMilliseconds(done) + ttl - now,
            _ => CallSpacing,
        };
        return delay < TimeSpan.Zero ? TimeSpan.Zero : delay > MaxWait ? MaxWait : delay;
    }
}

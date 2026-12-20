using Heroes.Core.Services;
using Heroes.Web;

namespace Heroes.Web.Tests;

public class SweepWorkerTests
{
    static readonly DateTimeOffset Now = new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);
    static readonly TimeSpan Ttl = TimeSpan.FromDays(7);

    [Fact]
    public void R1_2_Called_WaitsTenSeconds() =>
        Assert.Equal(TimeSpan.FromSeconds(10), SweepWorker.DelayFor(new SweepStep.Called(), null, Now, Ttl));

    [Fact]
    public void R1_2_Waiting_WaitsUntilThen() =>
        Assert.Equal(TimeSpan.FromMinutes(4), SweepWorker.DelayFor(new SweepStep.Waiting(Now.AddMinutes(4)), null, Now, Ttl));

    [Fact]
    public void R1_1_Done_WaitsUntilTheCatalogueIsStale() =>
        Assert.Equal(TimeSpan.FromDays(5), SweepWorker.DelayFor(new SweepStep.Done(), Now.AddDays(-2).ToUnixTimeMilliseconds(), Now, Ttl));

    [Fact]
    public void R1_2_ADelayInThePast_IsZero() =>
        Assert.Equal(TimeSpan.Zero, SweepWorker.DelayFor(new SweepStep.Waiting(Now.AddMinutes(-1)), null, Now, Ttl));

    [Fact]
    public void R1_5_RepeatedErrors_DoubleTheDelay_FromOneToThirtyMinutes() =>
        Assert.Equal([1, 2, 4, 8, 16, 30, 30], Enumerable.Range(1, 7).Select(n => SweepWorker.DelayAfterError(n).TotalMinutes));

    // Task.Delay with a TimeProvider takes at most about 49.7 days; a longer wait must not stop the worker.
    [Theory]
    [InlineData(50)]
    [InlineData(3650)]
    public async Task R1_1_DelayFor_ALongTtl_StaysWithinWhatTaskDelayTakes(int ttlDays)
    {
        var delay = SweepWorker.DelayFor(new SweepStep.Done(), Now.ToUnixTimeMilliseconds(), Now, TimeSpan.FromDays(ttlDays));
        Assert.Equal(SweepWorker.MaxWait, delay);
        using var cts = new CancellationTokenSource();
        var wait = Task.Delay(delay, TimeProvider.System, cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
    }
}

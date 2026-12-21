using Heroes.Core.Model;
using Heroes.Core.Services;

namespace Heroes.Core.Tests.Services;

public class StatusTextTests
{
    static readonly DateTimeOffset Now = new(2026, 12, 20, 14, 2, 30, TimeSpan.Zero);
    static readonly TimeSpan Ttl = TimeSpan.FromDays(7);

    static CatalogueStatus Status(bool complete = true, string updates = "ok", DateTimeOffset? pausedUntil = null, int failed = 0, DateTimeOffset? completedAt = null) =>
        new(updates, pausedUntil, HeroesCached: 732, IdsChecked: 400, MaxKnownId: 732, complete, failed, completedAt ?? Now.AddHours(-1), null, null);

    [Fact]
    public void R1_4_Loading() =>
        Assert.Equal("Catalogue loading: 400 of 732 ids checked. Heroes not loaded yet won't appear.", StatusText.Notice(Status(complete: false), Now, Ttl));

    [Fact]
    public void R1_4_Complete() =>
        Assert.Equal("Catalogue: 732 heroes, updated 20 Dec 2026 13:02 UTC (1 hour old).", StatusText.Notice(Status(), Now, Ttl));

    [Theory]
    [InlineData(30, "14:03")]   // 14:03:00 exactly
    [InlineData(31, "14:04")]   // 14:03:01 rounds up
    public void R1_5_Paused_RoundsUpToTheMinute(int seconds, string hhmm) =>
        Assert.Equal($"Catalogue: 732 heroes, updated 20 Dec 2026 13:02 UTC (1 hour old). Updates paused until {hhmm} UTC.",
            StatusText.Notice(Status(updates: "paused", pausedUntil: Now.AddSeconds(seconds)), Now, Ttl));

    [Fact]
    public void R1_5_PausedInThePast_IsNotMentioned() =>
        Assert.DoesNotContain("paused", StatusText.Notice(Status(updates: "paused", pausedUntil: Now.AddSeconds(-1)), Now, Ttl));

    [Fact]
    public void R1_6_Denied() =>
        Assert.Equal("Catalogue: 732 heroes, updated 20 Dec 2026 13:02 UTC (1 hour old). Live updates are unavailable; showing saved data.",
            StatusText.Notice(Status(updates: "denied"), Now, Ttl));

    [Fact]
    public void R1_4_FailedIds() =>
        Assert.Equal("Catalogue: 732 heroes, updated 20 Dec 2026 13:02 UTC (1 hour old). 3 ids could not be loaded.", StatusText.Notice(Status(failed: 3), Now, Ttl));

    [Fact]
    public void R1_4_LoadingAndDeniedAndFailed_InOrder() =>
        Assert.Equal("Catalogue loading: 400 of 732 ids checked. Heroes not loaded yet won't appear. Live updates are unavailable; showing saved data. 2 ids could not be loaded.",
            StatusText.Notice(Status(complete: false, updates: "denied", failed: 2), Now, Ttl));

    [Fact]
    public void R2_1_NotFound_Complete() => Assert.Equal("No hero matches \"zzz\".", StatusText.NotFound("zzz", Status()));

    [Fact]
    public void R2_1_NotFound_LoadingWithFailures() =>
        Assert.Equal("No hero matches \"zzz\". The catalogue is still loading. 2 ids could not be loaded.", StatusText.NotFound("zzz", Status(complete: false, failed: 2)));

    [Theory]
    [InlineData(-0.1, "under 1 hour old")]
    [InlineData(0, "under 1 hour old")]
    [InlineData(0.99, "under 1 hour old")]
    [InlineData(1, "1 hour old")]
    [InlineData(1.99, "1 hour old")]
    [InlineData(2, "2 hours old")]
    [InlineData(13.5, "13 hours old")]
    [InlineData(23.9, "23 hours old")]
    [InlineData(24, "1 day old")]
    [InlineData(47.9, "1 day old")]
    [InlineData(72, "3 days old")]
    [InlineData(168, "7 days old")]
    [InlineData(168.1, "over 7 days old")]
    public void R1_4_AgeWording(double hours, string expected) => Assert.Equal(expected, StatusText.Age(Now.AddHours(-hours), Now, Ttl));

    [Fact]
    public void R1_4_DateFormat() => Assert.Equal("5 Jan 2027 09:07", StatusText.Date(new DateTimeOffset(2027, 1, 5, 9, 7, 59, TimeSpan.Zero)));
}

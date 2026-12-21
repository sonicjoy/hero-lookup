using System.Text.RegularExpressions;
using CsCheck;
using Heroes.Core.Services;

namespace Heroes.Core.Tests.Services;

/// <summary>
/// The age wording (spec .review/fix-age-wording/spec.md; design docs/designs/hero-lookup.md "Age wording", amended 2026-12-21;
/// test basis I1–I7). Written from the spec only. Ages are generated in ticks so the 1 h, 2 h, 24 h and 7-day boundaries are
/// reachable exactly; expected labels come from the spec's rules, never from running the code.
/// </summary>
public class AgeWordingPropertyTests
{
    static readonly TimeSpan Ttl = TimeSpan.FromDays(7);
    const long H = TimeSpan.TicksPerHour;
    const long D = TimeSpan.TicksPerDay;
    const long Week = 7 * D;
    const long Minute = TimeSpan.TicksPerMinute;

    /// <summary>One of the given values, uniformly (exact boundaries).</summary>
    static Gen<long> Consts(params long[] xs) => Gen.Int[0, xs.Length - 1].Select(i => xs[i]);

    // "now" anywhere from 2020 to 2030, UTC.
    static readonly Gen<DateTimeOffset> Now =
        Gen.Long[new DateTime(2020, 1, 1).Ticks, new DateTime(2030, 1, 1).Ticks]
           .Select(t => new DateTimeOffset(t, TimeSpan.Zero));

    static readonly long[] Boundaries =
    [
        -1, 0, 1, H - 1, H, H + 1, 2 * H - 1, 2 * H, 2 * H + 1, D - 1, D, D + 1,
        2 * D - 1, 2 * D, Week - 1, Week, Week + 1,
    ];

    static readonly Gen<long> Negative = Gen.Long[-10 * Minute, -1];
    static readonly Gen<long> SubHour = Gen.Long[0, H - 1];
    static readonly Gen<long> HourRange = Gen.Long[H, D - 1];
    static readonly Gen<long> DayRange = Gen.Long[D, Week];
    static readonly Gen<long> JustAboveTtl = Gen.Long[Week + 1, Week + H];
    static readonly Gen<long> FarAboveTtl = Gen.Long[Week + 1, 400 * D];

    /// <summary>Ages across every band, with the exact boundaries mixed in.</summary>
    static readonly Gen<long> AnyAge = Gen.OneOf(
        Consts(Boundaries), Negative, SubHour, HourRange, DayRange, JustAboveTtl, FarAboveTtl);

    /// <summary>The spec's rule, written out: age in ticks to the label.</summary>
    static string Expected(long age)
    {
        if (age < H) return "under 1 hour old";
        if (age < 2 * H) return "1 hour old";
        if (age < D) return $"{age / H} hours old";
        if (age <= Week)
        {
            var days = age / D;
            return days == 1 ? "1 day old" : $"{days} days old";
        }
        return "over 7 days old";
    }

    /// <summary>The spec's order: under 1 hour &lt; 1 hour &lt; 2…23 hours &lt; 1 day &lt; 2…7 days &lt; over 7 days.</summary>
    static int Rank(string label)
    {
        if (label == "under 1 hour old") return 0;
        if (label == "1 hour old") return 1;
        if (label == "over 7 days old") return 1000;
        if (label == "1 day old") return 101;
        var m = Regex.Match(label, @"^(\d+) hours old$");
        if (m.Success && int.Parse(m.Groups[1].Value) is var h and >= 2 and <= 23) return h;
        m = Regex.Match(label, @"^(\d+) days old$");
        if (m.Success && int.Parse(m.Groups[1].Value) is var d and >= 2 and <= 7) return 100 + d;
        throw new Xunit.Sdk.XunitException($"label \"{label}\" is not one the spec allows");
    }

    static string Age(DateTimeOffset now, long age) => StatusText.Age(now - TimeSpan.FromTicks(age), now, Ttl);

    // I1: never a calendar word, whatever the age.
    [Fact]
    public void R1_4_AgeWording_I1_NeverTodayOrYesterday() =>
        Gen.Select(Now, AnyAge).Sample((now, age) =>
        {
            var label = Age(now, age);
            Assert.DoesNotContain("today", label, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("yesterday", label, StringComparison.OrdinalIgnoreCase);
        }, iter: 200, seed: "0Ag1Xa9Rx4Qm");

    // I2: under an hour, including a few minutes into the future, is exactly "under 1 hour old".
    [Fact]
    public void R1_4_AgeWording_I2_UnderAnHour_IncludingNegative() =>
        Gen.Select(Now, Gen.OneOf(Consts(-10 * Minute, -1L, 0L, 1L, H - 1), Negative, SubHour)).Sample((now, age) =>
            Assert.Equal("under 1 hour old", Age(now, age)), iter: 200, seed: "0Ag2Yb8Sy5Rn");

    // I3: 1 h ≤ age < 24 h is whole hours rounded down, singular at 1.
    [Fact]
    public void R1_4_AgeWording_I3_Hours_WholeHoursRoundedDown() =>
        Gen.Select(Now, Gen.OneOf(Consts(H, H + 1, 2 * H - 1, 2 * H, 2 * H + 1, 13 * H + 30 * Minute, D - 1), HourRange))
           .Sample((now, age) => Assert.Equal(Expected(age), Age(now, age)), iter: 200, seed: "0Ag3Zc7Tz6So");

    // I4: 24 h ≤ age ≤ ttl is whole days rounded down, singular at 1.
    [Fact]
    public void R1_4_AgeWording_I4_Days_WholeDaysRoundedDown() =>
        Gen.Select(Now, Gen.OneOf(Consts(D, D + 1, 2 * D - 1, 2 * D, 3 * D, Week - 1, Week), DayRange))
           .Sample((now, age) => Assert.Equal(Expected(age), Age(now, age)), iter: 200, seed: "0Ag4Ad6Ua7Tp");

    // I5: past the ttl is "over 7 days old".
    [Fact]
    public void R1_4_AgeWording_I5_OverTtl() =>
        Gen.Select(Now, Gen.OneOf(Consts(Week + 1, Week + Minute, Week + H), JustAboveTtl, FarAboveTtl))
           .Sample((now, age) => Assert.Equal("over 7 days old", Age(now, age)), iter: 200, seed: "0Ag5Be5Vb8Uq");

    // I6: a label never claims zero hours or zero days.
    [Fact]
    public void R1_4_AgeWording_I6_NeverClaimsZero() =>
        Gen.Select(Now, AnyAge).Sample((now, age) =>
        {
            var label = Age(now, age);
            Assert.False(Regex.IsMatch(label, @"(^|\D)0+ (hours?|days?)\b"), $"age {TimeSpan.FromTicks(age)} gave \"{label}\"");
        }, iter: 200, seed: "0Ag6Cf4Wc9Vr");

    // I7: a strictly older timestamp never reads younger.
    static readonly Gen<long> Delta = Gen.OneOf(
        Consts(1L, Minute, H, D), Gen.Long[1, H], Gen.Long[1, D], Gen.Long[1, 10 * D]);

    [Fact]
    public void R1_4_AgeWording_I7_Monotone_OlderNeverReadsYounger() =>
        Gen.Select(Now, AnyAge, Delta).Sample((now, a, delta) =>
        {
            var b = a + delta;
            var la = Age(now, a);
            var lb = Age(now, b);
            Assert.True(Rank(la) <= Rank(lb),
                $"age {TimeSpan.FromTicks(a)} → \"{la}\", older age {TimeSpan.FromTicks(b)} → \"{lb}\"");
        }, iter: 200, seed: "0Ag7Dg3Xd0Ws");
}

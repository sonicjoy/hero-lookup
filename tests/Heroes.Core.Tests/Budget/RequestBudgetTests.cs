using CsCheck;
using Heroes.Core.Budget;
using Heroes.Core.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Time.Testing;

namespace Heroes.Core.Tests.Budget;

public class RequestBudgetTests
{
    static readonly DateTimeOffset T0 = new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);

    sealed class Rig : IDisposable
    {
        readonly TempDb db = new();
        public FakeTimeProvider Clock { get; } = new(T0);
        public SqliteConnectionFactory Connections { get; }
        public SqliteRequestBudget Budget { get; }

        public Rig()
        {
            Connections = new SqliteConnectionFactory(db.DbPath);
            SchemaInitializer.Initialize(Connections);
            Budget = new SqliteRequestBudget(Connections, Clock);
        }

        public Reservation Reserve(int units = 1) => Budget.TryReserveAsync("search", "a", units).GetAwaiter().GetResult();

        public List<(long At, int Units)> Rows()
        {
            using var c = Connections.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT at_ms, units FROM api_calls ORDER BY at_ms, id;";
            using var r = cmd.ExecuteReader();
            var rows = new List<(long, int)>();
            while (r.Read()) rows.Add((r.GetInt64(0), r.GetInt32(1)));
            return rows;
        }

        public void Dispose() => db.Dispose();
    }

    // Property: under random call sequences, no 60 s window holds more than 10 units and no 24 h window more than 500.
    [Fact]
    public void R1_2_NoWindowEverExceedsTheLimits()
    {
        var step = Gen.Frequency((6, Gen.Long[0, 8_000]), (2, Gen.Long[0, 120_000]), (1, Gen.Long[0, 7_200_000]));
        Gen.Select(step, Gen.Int[1, 4]).Array[50, 400].Sample(ops =>
        {
            using var rig = new Rig();
            foreach (var (advance, units) in ops)
            {
                rig.Clock.Advance(TimeSpan.FromMilliseconds(advance));
                rig.Reserve(units);
            }
            var rows = rig.Rows();
            foreach (var (at, _) in rows)
            {
                Assert.True(rows.Where(r => r.At > at - BudgetLimits.MinuteMs && r.At <= at).Sum(r => r.Units) <= BudgetLimits.PerMinute);
                Assert.True(rows.Where(r => r.At > at - BudgetLimits.DayMs && r.At <= at).Sum(r => r.Units) <= BudgetLimits.PerDay);
            }
        }, iter: 25, seed: "0J8pCuZ4hTqV");
    }

    // Property: retryAfter is the earliest moment the refused request would succeed.
    [Fact]
    public void R1_2_RetryAfter_IsTheEarliestMomentACallSucceeds()
    {
        var step = Gen.Frequency((6, Gen.Long[0, 5_000]), (1, Gen.Long[0, 3_600_000]));
        Gen.Select(Gen.Select(step, Gen.Int[1, 5]).Array[20, 300], Gen.Int[1, 5]).Sample((ops, probeUnits) =>
        {
            using var rig = new Rig();
            foreach (var (advance, units) in ops)
            {
                rig.Clock.Advance(TimeSpan.FromMilliseconds(advance));
                rig.Reserve(units);
            }
            if (rig.Reserve(probeUnits) is not Reservation.Refused refused) return;

            Assert.True(refused.RetryAfter > rig.Clock.GetUtcNow());
            var rowsBefore = rig.Rows().Count;
            rig.Clock.SetUtcNow(refused.RetryAfter.AddMilliseconds(-1));
            Assert.IsType<Reservation.Refused>(rig.Reserve(probeUnits));
            Assert.Equal(rowsBefore, rig.Rows().Count);
            rig.Clock.SetUtcNow(refused.RetryAfter);
            Assert.IsType<Reservation.Reserved>(rig.Reserve(probeUnits));
        }, iter: 40, seed: "0c3YqLwK9vFb");
    }

    // S1: the window edges, on a fake clock.
    [Fact]
    public void R1_2_S1_MinuteWindowEdge()
    {
        using var rig = new Rig();
        for (var i = 0; i < 10; i++) Assert.IsType<Reservation.Reserved>(rig.Reserve());
        var refused = Assert.IsType<Reservation.Refused>(rig.Reserve());
        Assert.Equal("minute", refused.Window);
        Assert.Equal(T0.AddMinutes(1), refused.RetryAfter);

        rig.Clock.SetUtcNow(T0.AddMilliseconds(59_999));
        Assert.IsType<Reservation.Refused>(rig.Reserve());
        rig.Clock.SetUtcNow(T0.AddMilliseconds(60_000));
        Assert.IsType<Reservation.Reserved>(rig.Reserve());
    }

    [Fact]
    public void R1_2_S1_DayWindowEdge_AndDayWins()
    {
        using var rig = new Rig();
        for (var i = 0; i < 50; i++)
        {
            for (var j = 0; j < 10; j++) Assert.IsType<Reservation.Reserved>(rig.Reserve());
            rig.Clock.Advance(TimeSpan.FromMinutes(1));
        }
        // 500 used; the first ten were at T0, so the day window frees one unit at T0 + 24 h.
        var refused = Assert.IsType<Reservation.Refused>(rig.Reserve());
        Assert.Equal("day", refused.Window);
        Assert.Equal(T0.AddDays(1), refused.RetryAfter);

        rig.Clock.SetUtcNow(T0.AddDays(1).AddMilliseconds(-1));
        Assert.IsType<Reservation.Refused>(rig.Reserve());
        rig.Clock.SetUtcNow(T0.AddDays(1));
        Assert.IsType<Reservation.Reserved>(rig.Reserve());
    }

    [Fact]
    public void R1_2_BothWindowsRefuse_RetryAfterIsTheLater()
    {
        using var rig = new Rig();
        // 490 spread over the day, then 10 in one minute: minute and day both full.
        for (var i = 0; i < 49; i++)
        {
            for (var j = 0; j < 10; j++) rig.Reserve();
            rig.Clock.Advance(TimeSpan.FromMinutes(10));
        }
        for (var j = 0; j < 10; j++) Assert.IsType<Reservation.Reserved>(rig.Reserve());
        var refused = Assert.IsType<Reservation.Refused>(rig.Reserve());
        Assert.Equal("day", refused.Window);
        Assert.Equal(T0.AddDays(1), refused.RetryAfter);
    }

    [Fact]
    public async Task R1_2_ReservationsSurviveARestart()
    {
        using var rig = new Rig();
        for (var i = 0; i < 10; i++) rig.Reserve();
        var restarted = new SqliteRequestBudget(rig.Connections, rig.Clock);
        Assert.IsType<Reservation.Refused>(await restarted.TryReserveAsync("id", "5"));
    }

    [Fact]
    public async Task R1_2_Complete_RecordsTheOutcome()
    {
        using var rig = new Rig();
        var reserved = Assert.IsType<Reservation.Reserved>(rig.Reserve());
        await rig.Budget.CompleteAsync(reserved.Id, "ok", 1234, 481);
        using var c = rig.Connections.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT kind, target, outcome, duration_ms, heroes_returned FROM api_calls WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", reserved.Id);
        using var r = cmd.ExecuteReader();
        Assert.True(r.Read());
        Assert.Equal(("search", "a", "ok", 1234L, 481), (r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetInt32(4)));
    }
}

using Heroes.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Heroes.Core.Budget;

/// <summary>
/// A rolling-window budget over <c>api_calls</c>. Each request is reserved by one guarded INSERT inside a
/// write transaction, committed before the HTTP call; no inserted row means the request was refused.
/// </summary>
public sealed class SqliteRequestBudget(SqliteConnectionFactory connections, TimeProvider time) : IRequestBudget
{
    const string Reserve = """
        INSERT INTO api_calls(at_ms, kind, target, units)
        SELECT $now, $kind, $target, $units
        WHERE (SELECT IFNULL(SUM(units),0) FROM api_calls WHERE at_ms > $now - $minuteMs) + $units <= $perMinute
          AND (SELECT IFNULL(SUM(units),0) FROM api_calls WHERE at_ms > $now - $dayMs) + $units <= $perDay;
        """;

    public Task<Reservation> TryReserveAsync(string kind, string target, int units = 1, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(units, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(units, BudgetLimits.PerMinute);
        var now = time.GetUtcNow().ToUnixTimeMilliseconds();

        using var connection = connections.Open();
        using var tx = connection.BeginTransaction(deferred: false);
        using var insert = connection.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = Reserve + " SELECT changes(), last_insert_rowid();";
        insert.Parameters.AddWithValue("$now", now);
        insert.Parameters.AddWithValue("$kind", kind);
        insert.Parameters.AddWithValue("$target", target);
        insert.Parameters.AddWithValue("$units", units);
        insert.Parameters.AddWithValue("$perMinute", BudgetLimits.PerMinute);
        insert.Parameters.AddWithValue("$perDay", BudgetLimits.PerDay);
        insert.Parameters.AddWithValue("$minuteMs", BudgetLimits.MinuteMs);
        insert.Parameters.AddWithValue("$dayMs", BudgetLimits.DayMs);
        long changes, rowId;
        using (var r = insert.ExecuteReader())
        {
            r.Read();
            (changes, rowId) = (r.GetInt64(0), r.GetInt64(1));
        }

        Reservation result;
        if (changes == 1)
        {
            result = new Reservation.Reserved(rowId);
        }
        else
        {
            var minuteFree = FreeAt(connection, tx, now, BudgetLimits.MinuteMs, BudgetLimits.PerMinute, units);
            var dayFree = FreeAt(connection, tx, now, BudgetLimits.DayMs, BudgetLimits.PerDay, units);
            var retryAfter = Math.Max(minuteFree ?? now, dayFree ?? now);
            result = new Reservation.Refused(dayFree is not null ? "day" : "minute", DateTimeOffset.FromUnixTimeMilliseconds(retryAfter));
        }
        tx.Commit();
        return Task.FromResult(result);
    }

    public Task CompleteAsync(long id, string outcome, long durationMs, int heroesReturned, CancellationToken ct = default)
    {
        using var connection = connections.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE api_calls SET outcome = $outcome, duration_ms = $duration, heroes_returned = $heroes WHERE id = $id;";
        cmd.Parameters.AddWithValue("$outcome", outcome);
        cmd.Parameters.AddWithValue("$duration", durationMs);
        cmd.Parameters.AddWithValue("$heroes", heroesReturned);
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
        return Task.CompletedTask;
    }

    public BudgetUsage GetUsage()
    {
        var now = time.GetUtcNow().ToUnixTimeMilliseconds();
        using var connection = connections.Open();
        (int Used, DateTimeOffset? FreesAt) Window(long ms)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT IFNULL(SUM(units),0), MIN(at_ms) FROM api_calls WHERE at_ms > $from;";
            cmd.Parameters.AddWithValue("$from", now - ms);
            using var r = cmd.ExecuteReader();
            r.Read();
            return (r.GetInt32(0), r.IsDBNull(1) ? null : DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(1) + ms));
        }
        var minute = Window(BudgetLimits.MinuteMs);
        var day = Window(BudgetLimits.DayMs);
        return new BudgetUsage(minute.Used, day.Used, minute.FreesAt, day.FreesAt);
    }

    /// <summary>
    /// When this window would have room for <paramref name="units"/>, or null if it has room now.
    /// A row at <c>a</c> counts while <c>now &lt; a + window</c>, so dropping the oldest rows until the rest fit frees the window at the last dropped row's <c>a + window</c>.
    /// </summary>
    static long? FreeAt(SqliteConnection connection, SqliteTransaction tx, long now, long windowMs, int limit, int units)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT at_ms, units FROM api_calls WHERE at_ms > $from ORDER BY at_ms, id;";
        cmd.Parameters.AddWithValue("$from", now - windowMs);
        var rows = new List<(long At, int Units)>();
        using (var r = cmd.ExecuteReader())
            while (r.Read()) rows.Add((r.GetInt64(0), r.GetInt32(1)));

        var used = rows.Sum(x => x.Units);
        if (used + units <= limit) return null;
        var excess = used + units - limit;
        foreach (var (at, u) in rows)
        {
            excess -= u;
            if (excess <= 0) return at + windowMs;
        }
        return now + windowMs;
    }
}

using System.Globalization;
using Heroes.Core.Model;
using Microsoft.Data.Sqlite;

namespace Heroes.Core.Storage;

/// <summary>The sweep's state in kv, read in one go.</summary>
public sealed record SweepState(
    string Updates, long? PausedUntilMs, long PauseMs, IReadOnlyList<string> LettersDone, int ProbesDone,
    bool Complete, int MaxKnownId, long? SweepCompletedAtMs, long? LastSuccessAtMs, string? LastFailureKind);

/// <summary>The sweep's own reads and writes: kv, absent_ids, hero removal and the gap-fill candidate.</summary>
public sealed class SweepStore(SqliteConnectionFactory connections)
{
    SqliteConnectionFactory Connections { get; } = connections;

    public SweepState Read(int initialMaxKnownId)
    {
        using var c = Connections.Open();
        var kv = ReadKv(c);
        long? L(string key) => kv.TryGetValue(key, out var v) && long.TryParse(v, CultureInfo.InvariantCulture, out var n) ? n : null;
        return new SweepState(
            kv.GetValueOrDefault(Kv.Updates, UpdateState.Ok),
            L(Kv.PausedUntil),
            L(Kv.PauseMs) ?? 0,
            kv.TryGetValue(Kv.LettersDone, out var letters) && letters.Length > 0 ? letters.Split(',') : [],
            (int)(L(Kv.ProbesDone) ?? 0),
            kv.GetValueOrDefault(Kv.CatalogueComplete) == "1",
            (int)Math.Max(L(Kv.MaxKnownId) ?? initialMaxKnownId, initialMaxKnownId),
            L(Kv.SweepCompletedAt),
            L(Kv.LastSuccessAt),
            kv.GetValueOrDefault(Kv.LastFailureKind));
    }

    /// <summary>Writes several kv values in one transaction. A null value deletes the key.</summary>
    public void Set(params (string Key, string? Value)[] values)
    {
        using var c = Connections.Open();
        using var tx = c.BeginTransaction();
        foreach (var (key, value) in values) SetKv(c, tx, key, value);
        tx.Commit();
    }

    /// <summary><c>--reset-cache</c>: clears the heroes and the sweep state (absent_ids, kv). Keeps api_calls, so the budget still counts.</summary>
    public void ResetCache()
    {
        using var c = Connections.Open();
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM heroes; DELETE FROM absent_ids; DELETE FROM kv;";
        cmd.ExecuteNonQuery();
        tx.Commit();
    }

    /// <summary>Web startup: <c>denied</c> becomes <c>ok</c>, so fixing the token and restarting resumes the sweep.</summary>
    public void ResetDenied()
    {
        using var c = Connections.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE kv SET value = $ok WHERE key = $key AND value = $denied;";
        cmd.Parameters.AddWithValue("$ok", UpdateState.Ok);
        cmd.Parameters.AddWithValue("$key", Kv.Updates);
        cmd.Parameters.AddWithValue("$denied", UpdateState.Denied);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// No ORDER BY: without one, SQLite runs a recursive CTE as a FIFO queue, so ids come out ascending and LIMIT 1
    /// stops at the first untouched id. With ORDER BY it would build and sort every id up to max_known_id first.
    /// The lowest id in 1..<paramref name="maxKnownId"/> that this cycle hasn't touched: no heroes row fetched, and no
    /// absent_ids row checked, after <paramref name="boundaryMs"/> (the last sweep_completed_at, or 0).
    /// </summary>
    public int? NextUntouchedId(int maxKnownId, long boundaryMs)
    {
        using var c = Connections.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            WITH RECURSIVE ids(n) AS (SELECT 1 UNION ALL SELECT n + 1 FROM ids WHERE n < $max)
            SELECT n FROM ids
            WHERE NOT EXISTS (SELECT 1 FROM heroes WHERE id = n AND fetched_at > $b)
              AND NOT EXISTS (SELECT 1 FROM absent_ids WHERE id = n AND checked_at > $b)
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$max", maxKnownId);
        cmd.Parameters.AddWithValue("$b", boundaryMs);
        return cmd.ExecuteScalar() is long n ? (int)n : null;
    }

    /// <summary>Records an id that stored no hero. <c>invalid</c> also deletes the hero; <c>failed</c> keeps it.</summary>
    public void MarkAbsent(int id, string kind, long nowMs)
    {
        using var c = Connections.Open();
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = (kind == "invalid" ? "DELETE FROM heroes WHERE id = $id;" : "") +
            "INSERT INTO absent_ids(id, kind, checked_at) VALUES ($id, $kind, $now) ON CONFLICT(id) DO UPDATE SET kind = excluded.kind, checked_at = excluded.checked_at;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$kind", kind);
        cmd.Parameters.AddWithValue("$now", nowMs);
        cmd.ExecuteNonQuery();
        tx.Commit();
    }

    static Dictionary<string, string> ReadKv(SqliteConnection c)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT key, value FROM kv;";
        using var r = cmd.ExecuteReader();
        var kv = new Dictionary<string, string>();
        while (r.Read()) kv[r.GetString(0)] = r.GetString(1);
        return kv;
    }

    static void SetKv(SqliteConnection c, SqliteTransaction tx, string key, string? value)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = value is null
            ? "DELETE FROM kv WHERE key = $k;"
            : "INSERT INTO kv(key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value;";
        cmd.Parameters.AddWithValue("$k", key);
        if (value is not null) cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }
}

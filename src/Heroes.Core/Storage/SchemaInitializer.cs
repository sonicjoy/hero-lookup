using Microsoft.Data.Sqlite;

namespace Heroes.Core.Storage;

/// <summary>Creates the schema. Run by Heroes.Web at startup only; MCP never creates it.</summary>
public static class SchemaInitializer
{
    public const int CurrentVersion = 1;

    const string Ddl = """
        CREATE TABLE IF NOT EXISTS heroes(
          id INTEGER PRIMARY KEY, name TEXT NOT NULL, name_norm TEXT NOT NULL, full_name TEXT, full_name_key TEXT,
          publisher TEXT, alignment TEXT, gender TEXT, race TEXT, height_cm INTEGER, weight_kg INTEGER,
          eye_colour TEXT, hair_colour TEXT, intelligence INTEGER, strength INTEGER, speed INTEGER,
          durability INTEGER, power INTEGER, combat INTEGER, raw_json TEXT NOT NULL, fetched_at INTEGER NOT NULL);
        CREATE INDEX IF NOT EXISTS heroes_full_name ON heroes(full_name_key);
        CREATE TABLE IF NOT EXISTS api_calls(
          id INTEGER PRIMARY KEY, at_ms INTEGER NOT NULL, kind TEXT NOT NULL, target TEXT NOT NULL,
          units INTEGER NOT NULL DEFAULT 1, outcome TEXT, duration_ms INTEGER, heroes_returned INTEGER);
        CREATE INDEX IF NOT EXISTS api_calls_at ON api_calls(at_ms);
        CREATE TABLE IF NOT EXISTS absent_ids(id INTEGER PRIMARY KEY, kind TEXT NOT NULL, checked_at INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS kv(key TEXT PRIMARY KEY, value TEXT NOT NULL);
        """;

    public static void Initialize(SqliteConnectionFactory factory)
    {
        using var connection = factory.Open();
        SetWal(connection);

        using var tx = connection.BeginTransaction();
        var version = Convert.ToInt32(Execute(connection, tx, "PRAGMA user_version;"));
        if (version > CurrentVersion)
            throw new InvalidOperationException($"The database schema is version {version}; this build knows up to {CurrentVersion}.");
        Execute(connection, tx, Ddl);
        Execute(connection, tx, $"PRAGMA user_version = {CurrentVersion};");
        tx.Commit();
    }

    // journal_mode can't change inside a transaction, and can be refused while another
    // connection holds the file, so it is set first and retried.
    static void SetWal(SqliteConnection connection)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if ((string?)Execute(connection, null, "PRAGMA journal_mode = WAL;") == "wal") return;
            }
            catch (SqliteException) when (attempt < 5) { }
            if (attempt >= 5) throw new InvalidOperationException("Could not switch the database to WAL mode.");
            Thread.Sleep(100 * attempt);
        }
    }

    static object? Execute(SqliteConnection connection, SqliteTransaction? tx, string sql)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }
}

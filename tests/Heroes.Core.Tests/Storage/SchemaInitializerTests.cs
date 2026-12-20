using CsCheck;
using Heroes.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Heroes.Core.Tests.Storage;

public class SchemaInitializerTests
{
    public enum Start { Absent, Empty, Current }

    static readonly string[] ExpectedTables = ["absent_ids", "api_calls", "heroes", "kv"];

    // Property: running the initializer any number of times on a file that is absent, empty
    // or already current gives the same user_version and schema.
    [Fact]
    public void R1_1_Initialize_IsIdempotent_FromAnyStartingFile()
    {
        Gen.Select(Gen.Enum<Start>(), Gen.Int[1, 4]).Sample((start, runs) =>
        {
            using var db = new TempDb();
            var factory = new SqliteConnectionFactory(db.DbPath);
            if (start == Start.Empty) File.WriteAllBytes(db.DbPath, []);
            if (start == Start.Current) SchemaInitializer.Initialize(factory);

            for (var i = 0; i < runs; i++) SchemaInitializer.Initialize(factory);

            using var c = factory.Open();
            Assert.Equal(SchemaInitializer.CurrentVersion, Scalar<long>(c, "PRAGMA user_version;"));
            Assert.Equal("wal", Scalar<string>(c, "PRAGMA journal_mode;"));
            Assert.Equal(ExpectedTables, Tables(c));
            Assert.Equal(ReferenceSchema(), Schema(c));
        }, iter: 24, seed: "0N0XIzNsQ0O2");
    }

    [Fact]
    public void R1_1_Initialize_CreatesTheReferenceColumns()
    {
        using var db = new TempDb();
        var factory = new SqliteConnectionFactory(db.DbPath);
        SchemaInitializer.Initialize(factory);
        using var c = factory.Open();
        Assert.Equal(
            ["id", "name", "name_norm", "full_name", "full_name_key", "publisher", "alignment", "gender", "race",
             "height_cm", "weight_kg", "eye_colour", "hair_colour", "intelligence", "strength", "speed",
             "durability", "power", "combat", "raw_json", "fetched_at"],
            Columns(c, "heroes"));
        Assert.Equal(["id", "at_ms", "kind", "target", "units", "outcome", "duration_ms", "heroes_returned"], Columns(c, "api_calls"));
        Assert.Equal(["id", "kind", "checked_at"], Columns(c, "absent_ids"));
        Assert.Equal(["key", "value"], Columns(c, "kv"));
    }

    static string ReferenceSchema()
    {
        using var db = new TempDb();
        var factory = new SqliteConnectionFactory(db.DbPath);
        SchemaInitializer.Initialize(factory);
        using var c = factory.Open();
        return Schema(c);
    }

    static T Scalar<T>(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return (T)cmd.ExecuteScalar()!;
    }

    static string[] Tables(SqliteConnection c) => Strings(c, "SELECT name FROM sqlite_master WHERE type='table' ORDER BY name;");
    static string Schema(SqliteConnection c) => string.Join("\n", Strings(c, "SELECT sql FROM sqlite_master WHERE sql IS NOT NULL ORDER BY name;"));
    static string[] Columns(SqliteConnection c, string table) => Strings(c, $"SELECT name FROM pragma_table_info('{table}') ORDER BY cid;");

    static string[] Strings(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var list = new List<string>();
        while (r.Read()) list.Add(r.GetString(0));
        return [.. list];
    }
}

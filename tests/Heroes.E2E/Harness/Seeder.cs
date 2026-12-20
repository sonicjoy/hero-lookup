using System.Globalization;
using System.Text.Json;
using Heroes.Core.Api;
using Heroes.Core.Mapping;
using Heroes.Core.Model;
using Heroes.Core.Storage;

namespace Heroes.E2E.Harness;

/// <summary>Seeds and inspects a test's own database file. Used by both hosts' tests.</summary>
public static class Seeder
{
    /// <summary>
    /// Every recorded hero fetched at <paramref name="at"/>, invalid rows for every other id up to 732,
    /// and a complete catalogue whose sweep finished at <paramref name="at"/>.
    /// </summary>
    public static async Task SeedAsync(string databasePath, DateTimeOffset at)
    {
        var connections = new SqliteConnectionFactory(databasePath);
        SchemaInitializer.Initialize(connections);
        var heroes = RecordedFixtures.HeroesById().Values.Select(json =>
        {
            using var doc = JsonDocument.Parse(json);
            return HeroMapper.Map(doc.RootElement, at.ToUnixTimeMilliseconds())!;
        }).ToList();
        await new SqliteHeroRepository(connections, new SweepStore(connections), Kv.DefaultMaxKnownId).UpsertAsync(heroes);
        var ms = at.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
        foreach (var id in Enumerable.Range(1, Kv.DefaultMaxKnownId).Except(heroes.Select(h => h.Id)))
            Exec(databasePath, $"INSERT INTO absent_ids(id, kind, checked_at) VALUES ({id}, 'invalid', {ms});");
        new SweepStore(connections).Set((Kv.CatalogueComplete, "1"), (Kv.MaxKnownId, "732"), (Kv.SweepCompletedAt, ms), (Kv.Updates, UpdateState.Ok));
    }

    public static void Exec(string databasePath, string sql)
    {
        using var c = new SqliteConnectionFactory(databasePath).Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    public static object? Scalar(string databasePath, string sql)
    {
        using var c = new SqliteConnectionFactory(databasePath).Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }
}

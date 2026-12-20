using System.Globalization;
using Heroes.Core.Model;
using Microsoft.Data.Sqlite;

namespace Heroes.Core.Storage;

/// <param name="initialMaxKnownId">The <c>Catalogue:MaxKnownId</c> setting, so the status reports the same range the sweep covers.</param>
public sealed class SqliteHeroRepository(SqliteConnectionFactory connections, SweepStore store, int initialMaxKnownId) : IHeroRepository
{
    const string Columns = """
        id, name, name_norm, full_name, full_name_key, publisher, alignment, gender, race, height_cm, weight_kg,
        eye_colour, hair_colour, intelligence, strength, speed, durability, power, combat, raw_json, fetched_at
        """;

    // Shared by both searches, so a stat search sorted by name orders exactly like the plain search.
    const string NameMatches = "instr(name_norm, $q) > 0";
    const string NameOrder = "name COLLATE NOCASE, name, id";

    // The letter group, shared by the list and the counts so they can't disagree. BETWEEN compares bytes, so only
    // ASCII a-z is a letter group; a digit, a non-ASCII letter or an empty name_norm falls into '0'.
    const string LetterGroup = "CASE WHEN substr(name_norm, 1, 1) BETWEEN 'a' AND 'z' THEN substr(name_norm, 1, 1) ELSE '0' END";

    const string Upsert = $"""
        INSERT INTO heroes({Columns}) VALUES ($id, $name, $name_norm, $full_name, $full_name_key, $publisher, $alignment,
          $gender, $race, $height_cm, $weight_kg, $eye_colour, $hair_colour, $intelligence, $strength, $speed,
          $durability, $power, $combat, $raw_json, $fetched_at)
        ON CONFLICT(id) DO UPDATE SET name = excluded.name, name_norm = excluded.name_norm, full_name = excluded.full_name,
          full_name_key = excluded.full_name_key, publisher = excluded.publisher, alignment = excluded.alignment,
          gender = excluded.gender, race = excluded.race, height_cm = excluded.height_cm, weight_kg = excluded.weight_kg,
          eye_colour = excluded.eye_colour, hair_colour = excluded.hair_colour, intelligence = excluded.intelligence,
          strength = excluded.strength, speed = excluded.speed, durability = excluded.durability, power = excluded.power,
          combat = excluded.combat, raw_json = excluded.raw_json, fetched_at = excluded.fetched_at;
        DELETE FROM absent_ids WHERE id = $id;
        """;

    public Task UpsertAsync(IReadOnlyCollection<Hero> heroes, CancellationToken ct = default)
    {
        using var connection = connections.Open();
        using var tx = connection.BeginTransaction();
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = Upsert;
        foreach (var name in new[] { "id", "name", "name_norm", "full_name", "full_name_key", "publisher", "alignment", "gender", "race",
                     "height_cm", "weight_kg", "eye_colour", "hair_colour", "intelligence", "strength", "speed", "durability", "power", "combat", "raw_json", "fetched_at" })
            cmd.Parameters.Add(new SqliteParameter("$" + name, null));
        foreach (var h in heroes)
        {
            object?[] values = [h.Id, h.Name, h.NameNorm, h.FullName, h.FullNameKey, h.Publisher, h.Alignment, h.Gender, h.Race,
                h.HeightCm, h.WeightKg, h.EyeColour, h.HairColour, h.Stats.Intelligence, h.Stats.Strength, h.Stats.Speed,
                h.Stats.Durability, h.Stats.Power, h.Stats.Combat, h.RawJson, h.FetchedAtMs];
            for (var i = 0; i < values.Length; i++) cmd.Parameters[i].Value = values[i] ?? DBNull.Value;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return Task.CompletedTask;
    }

    public Task<(IReadOnlyList<Hero> Heroes, int Total)> SearchAsync(string normalisedQuery, int offset, int limit, CancellationToken ct = default)
    {
        using var connection = connections.Open();
        using var count = connection.CreateCommand();
        count.CommandText = $"SELECT COUNT(*) FROM heroes WHERE {NameMatches};";
        count.Parameters.AddWithValue("$q", normalisedQuery);
        var total = Convert.ToInt32(count.ExecuteScalar(), CultureInfo.InvariantCulture);

        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM heroes WHERE {NameMatches} ORDER BY {NameOrder} LIMIT $limit OFFSET $offset;";
        cmd.Parameters.AddWithValue("$q", normalisedQuery);
        cmd.Parameters.AddWithValue("$limit", limit);
        cmd.Parameters.AddWithValue("$offset", offset);
        return Task.FromResult<(IReadOnlyList<Hero>, int)>((Read(cmd), total));
    }

    public Task<(IReadOnlyList<Hero> Heroes, int Total)> SearchByLetterAsync(char group, int offset, int limit, CancellationToken ct = default)
    {
        var g = group.ToString();
        using var connection = connections.Open();
        using var count = connection.CreateCommand();
        count.CommandText = $"SELECT COUNT(*) FROM heroes WHERE {LetterGroup} = $g;";
        count.Parameters.AddWithValue("$g", g);
        var total = Convert.ToInt32(count.ExecuteScalar(), CultureInfo.InvariantCulture);

        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM heroes WHERE {LetterGroup} = $g ORDER BY {NameOrder} LIMIT $limit OFFSET $offset;";
        cmd.Parameters.AddWithValue("$g", g);
        cmd.Parameters.AddWithValue("$limit", limit);
        cmd.Parameters.AddWithValue("$offset", offset);
        return Task.FromResult<(IReadOnlyList<Hero>, int)>((Read(cmd), total));
    }

    public Task<IReadOnlyDictionary<char, int>> LetterCountsAsync(CancellationToken ct = default)
    {
        using var connection = connections.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT {LetterGroup} AS g, COUNT(*) FROM heroes GROUP BY g;";
        using var reader = cmd.ExecuteReader();
        var counts = new Dictionary<char, int>();
        while (reader.Read()) counts[reader.GetString(0)[0]] = reader.GetInt32(1);
        return Task.FromResult<IReadOnlyDictionary<char, int>>(counts);
    }

    public Task<(IReadOnlyList<Hero> Heroes, int Total, int ExcludedUnknown)> SearchByStatAsync(string normalisedQuery, string stat, int? min, bool sortByStat, int offset, int limit, CancellationToken ct = default)
    {
        // The column name goes into the SQL, so it must be one of the six stat columns.
        if (!Powerstats.Names.Contains(stat)) throw new ArgumentException($"Not a stat: {stat}", nameof(stat));
        var kept = $"{stat} IS NOT NULL AND ($min IS NULL OR {stat} >= $min)";
        using var connection = connections.Open();
        using var count = connection.CreateCommand();
        count.CommandText = $"SELECT IFNULL(SUM({kept}), 0), IFNULL(SUM({stat} IS NULL), 0) FROM heroes WHERE {NameMatches};";
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM heroes WHERE {NameMatches} AND {kept} ORDER BY " +
            (sortByStat ? $"{stat} DESC, " : "") + $"{NameOrder} LIMIT $limit OFFSET $offset;";
        foreach (var c in new[] { count, cmd })
        {
            c.Parameters.AddWithValue("$q", normalisedQuery);
            c.Parameters.AddWithValue("$min", (object?)min ?? DBNull.Value);
        }
        cmd.Parameters.AddWithValue("$limit", limit);
        cmd.Parameters.AddWithValue("$offset", offset);
        int total, excluded;
        using (var r = count.ExecuteReader())
        {
            r.Read();
            (total, excluded) = (r.GetInt32(0), r.GetInt32(1));
        }
        return Task.FromResult<(IReadOnlyList<Hero>, int, int)>((Read(cmd), total, excluded));
    }

    /// <summary>Every hero, without <c>raw_json</c> (returned empty): the squad needs only the mapped fields.</summary>
    public Task<IReadOnlyList<Hero>> GetAllAsync(CancellationToken ct = default)
    {
        using var connection = connections.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT {Columns.Replace("raw_json", "'' AS raw_json", StringComparison.Ordinal)} FROM heroes ORDER BY id;";
        return Task.FromResult<IReadOnlyList<Hero>>(Read(cmd));
    }

    public Task<IReadOnlyList<Hero>> GetByIdsAsync(IReadOnlyCollection<int> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0) return Task.FromResult<IReadOnlyList<Hero>>([]);
        using var connection = connections.Open();
        using var cmd = connection.CreateCommand();
        var names = ids.Select((id, i) => { cmd.Parameters.AddWithValue($"$p{i}", id); return $"$p{i}"; });
        cmd.CommandText = $"SELECT {Columns} FROM heroes WHERE id IN ({string.Join(",", names)});";
        var byId = Read(cmd).ToDictionary(h => h.Id);
        return Task.FromResult<IReadOnlyList<Hero>>([.. ids.Distinct().Where(byId.ContainsKey).Select(id => byId[id])]);
    }

    public Task<IReadOnlyList<Hero>> GetByFullNameKeyAsync(string fullNameKey, CancellationToken ct = default)
    {
        using var connection = connections.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM heroes WHERE full_name_key = $key ORDER BY id;";
        cmd.Parameters.AddWithValue("$key", fullNameKey);
        return Task.FromResult(Read(cmd));
    }

    public Task<CatalogueStatus> GetStatusAsync(CancellationToken ct = default)
    {
        var state = store.Read(initialMaxKnownId);
        using var connection = connections.Open();
        int Count(string sql)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = sql;
            return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
        static DateTimeOffset? Time(long? ms) => ms is { } v ? DateTimeOffset.FromUnixTimeMilliseconds(v) : null;

        return Task.FromResult(new CatalogueStatus(
            Updates: state.Updates,
            PausedUntil: Time(state.PausedUntilMs),
            HeroesCached: Count("SELECT COUNT(*) FROM heroes;"),
            IdsChecked: Count("SELECT COUNT(*) FROM (SELECT id FROM heroes UNION SELECT id FROM absent_ids);"),
            MaxKnownId: state.MaxKnownId,
            Complete: state.Complete,
            FailedIds: Count("SELECT COUNT(*) FROM absent_ids WHERE kind = 'failed';"),
            SweepCompletedAt: Time(state.SweepCompletedAtMs),
            LastSuccessAt: Time(state.LastSuccessAtMs),
            LastFailureKind: state.LastFailureKind));
    }

    static IReadOnlyList<Hero> Read(SqliteCommand cmd)
    {
        using var r = cmd.ExecuteReader();
        var list = new List<Hero>();
        string? S(int i) => r.IsDBNull(i) ? null : r.GetString(i);
        int? I(int i) => r.IsDBNull(i) ? null : r.GetInt32(i);
        while (r.Read())
            list.Add(new Hero(r.GetInt32(0), r.GetString(1), r.GetString(2), S(3), S(4), S(5), S(6), S(7), S(8), I(9), I(10), S(11), S(12),
                new Powerstats(I(13), I(14), I(15), I(16), I(17), I(18)), r.GetString(19), r.GetInt64(20)));
        return list;
    }
}

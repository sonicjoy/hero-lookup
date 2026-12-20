using System.Text.Json;
using Heroes.Core.Api;
using Heroes.Core.Mapping;
using Heroes.Core.Model;
using Heroes.Core.Services;
using Heroes.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Heroes.Mcp.Tests;

/// <summary>
/// A temporary database seeded with every recorded hero (fetched <see cref="FetchedAt"/>) and a complete catalogue,
/// plus <see cref="Tools"/> built over a read-only connection to it, as Heroes.Mcp builds them.
/// </summary>
public sealed class SeededDb : IDisposable
{
    public static readonly DateTimeOffset Now = new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);
    public static readonly DateTimeOffset FetchedAt = Now.AddDays(-2);

    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "heroes-mcp-tests", Guid.NewGuid().ToString("N"));
    public string DbPath => Path.Combine(Folder, "heroes.db");
    public IReadOnlyList<Hero> Heroes { get; }
    public HeroTools Tools { get; }

    public SeededDb()
    {
        Directory.CreateDirectory(Folder);
        var writer = new SqliteConnectionFactory(DbPath);
        SchemaInitializer.Initialize(writer);
        Heroes = [.. RecordedFixtures.HeroesById().Values.Select(json =>
        {
            using var doc = JsonDocument.Parse(json);
            return HeroMapper.Map(doc.RootElement, FetchedAt.ToUnixTimeMilliseconds())!;
        }).OrderBy(h => h.Id)];
        new SqliteHeroRepository(writer, new SweepStore(writer), Kv.DefaultMaxKnownId).UpsertAsync(Heroes).GetAwaiter().GetResult();
        new SweepStore(writer).Set((Kv.CatalogueComplete, "1"), (Kv.MaxKnownId, "732"),
            (Kv.SweepCompletedAt, FetchedAt.ToUnixTimeMilliseconds().ToString()), (Kv.Updates, UpdateState.Ok));

        var reader = new SqliteConnectionFactory(DbPath, readOnly: true);
        var repository = new SqliteHeroRepository(reader, new SweepStore(reader), Kv.DefaultMaxKnownId);
        Tools = new HeroTools(new HeroService(repository), new Microsoft.Extensions.Time.Testing.FakeTimeProvider(Now), new SweepOptions());
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(Folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

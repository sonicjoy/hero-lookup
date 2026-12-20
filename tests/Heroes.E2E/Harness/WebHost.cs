using System.Globalization;
using System.Text.Json;
using Heroes.Core.Api;
using Heroes.Core.Mapping;
using Heroes.Core.Model;
using Heroes.Core.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

using Heroes.Web;

namespace Heroes.E2E.Harness;

/// <summary>
/// Heroes.Web on its own temporary folder and database file, environment Testing (no user secrets),
/// Fixtures mode with the sentinel token, and a fake clock starting at the real UtcNow.
/// Settings are passed with UseSetting and colon keys.
/// </summary>
public sealed class WebHost : WebApplicationFactory<WebMarker>
{
    public const string SentinelToken = SuperheroApiOptions.FixturesSentinelToken;

    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "heroes-e2e", Guid.NewGuid().ToString("N"));
    public string DatabasePath => Path.Combine(Folder, "heroes.db");
    public Dictionary<string, string?> Settings { get; }
    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    public WebHost(IDictionary<string, string?>? overrides = null)
    {
        Directory.CreateDirectory(Folder);
        Settings = new()
        {
            ["Heroes:DatabasePath"] = DatabasePath,
            ["SuperheroApi:Mode"] = "Fixtures",
            ["SuperheroApi:Token"] = SentinelToken,
            ["SuperheroApi:Fault"] = "none",
            ["Sweep:Enabled"] = "false",
        };
        foreach (var (k, v) in overrides ?? new Dictionary<string, string?>()) Settings[k] = v;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        foreach (var (k, v) in Settings) builder.UseSetting(k, v);
        builder.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(Clock));
    }

    SqliteConnectionFactory Connections()
    {
        var connections = new SqliteConnectionFactory(DatabasePath);
        SchemaInitializer.Initialize(connections);
        return connections;
    }

    /// <summary>
    /// The seed: every recorded hero, invalid rows for every other id up to 732 (none today), and a complete
    /// catalogue. The stale seed dates the heroes and the sweep 8 days back. Call before the host starts.
    /// </summary>
    public async Task SeedAsync(bool stale = false)
    {
        var connections = Connections();
        var at = Clock.GetUtcNow() - (stale ? TimeSpan.FromDays(8) : TimeSpan.Zero);
        var heroes = RecordedFixtures.HeroesById().Values.Select(json =>
        {
            using var doc = JsonDocument.Parse(json);
            return HeroMapper.Map(doc.RootElement, at.ToUnixTimeMilliseconds())!;
        }).ToList();
        await new SqliteHeroRepository(connections, new SweepStore(connections), Heroes.Core.Model.Kv.DefaultMaxKnownId).UpsertAsync(heroes);
        var ms = at.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
        foreach (var id in Enumerable.Range(1, Heroes.Core.Model.Kv.DefaultMaxKnownId).Except(heroes.Select(h => h.Id)))
            Exec($"INSERT INTO absent_ids(id, kind, checked_at) VALUES ({id}, 'invalid', {ms});");
        new SweepStore(connections).Set((Heroes.Core.Model.Kv.CatalogueComplete, "1"), (Heroes.Core.Model.Kv.MaxKnownId, "732"), (Heroes.Core.Model.Kv.SweepCompletedAt, ms), (Heroes.Core.Model.Kv.Updates, UpdateState.Ok));
    }

    public void Exec(string sql)
    {
        using var c = Connections().Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    public object? Scalar(string sql)
    {
        using var c = new SqliteConnectionFactory(DatabasePath).Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    public string? Kv(string key) => Scalar($"SELECT value FROM kv WHERE key = '{key}';") as string;
    public long ApiCalls() => (long)Scalar("SELECT COUNT(*) FROM api_calls;")!;

    /// <summary>Polls the database in real time until the condition holds.</summary>
    public static async Task<bool> WaitUntil(Func<bool> condition, TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            try { if (condition()) return true; } catch (SqliteException) { }
            await Task.Delay(25);
        }
        return condition();
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(Folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

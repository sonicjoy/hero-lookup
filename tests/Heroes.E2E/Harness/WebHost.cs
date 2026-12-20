using Heroes.Core.Api;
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

    /// <summary>The seed (design: E2E harness), dated at the fake clock; the stale seed 8 days back. Call before the host starts.</summary>
    public Task SeedAsync(bool stale = false) => Seeder.SeedAsync(DatabasePath, Clock.GetUtcNow() - (stale ? TimeSpan.FromDays(8) : TimeSpan.Zero));

    public void Exec(string sql) => Seeder.Exec(DatabasePath, sql);
    public object? Scalar(string sql) => Seeder.Scalar(DatabasePath, sql);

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

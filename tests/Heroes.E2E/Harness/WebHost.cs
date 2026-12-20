using Heroes.Web;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;

namespace Heroes.E2E.Harness;

/// <summary>
/// Heroes.Web on its own temporary folder and database file, environment Testing (no user secrets),
/// Fixtures mode with the sentinel token. Settings are passed with UseSetting and colon keys.
/// </summary>
public sealed class WebHost : WebApplicationFactory<WebMarker>
{
    public const string SentinelToken = Heroes.Core.Api.SuperheroApiOptions.FixturesSentinelToken;

    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "heroes-e2e", Guid.NewGuid().ToString("N"));
    public string DatabasePath => Path.Combine(Folder, "heroes.db");
    public Dictionary<string, string?> Settings { get; }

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
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(Folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

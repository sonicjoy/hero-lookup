using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.HostFiltering;
using Microsoft.AspNetCore.Hosting.Server;
using Heroes.Core;
using Heroes.Core.Api;
using Heroes.Core.Budget;
using Heroes.Core.Model;
using Heroes.Core.Services;
using Heroes.Core.Storage;
using Heroes.Web;
using Heroes.Web.Components;

var builder = WebApplication.CreateBuilder(args);

LocalhostOnly.Check(builder.Configuration);
var databasePath = DatabasePath.Validate(builder.Configuration[DatabasePath.SettingName]);

if (args.Contains("--reset-cache"))
{
    var connections = new SqliteConnectionFactory(databasePath, readOnly: false);
    SchemaInitializer.Initialize(connections);
    new SweepStore(connections).ResetCache();
    Console.WriteLine($"Cleared the heroes and the sweep state in {databasePath}; the request log was kept.");
    return 0;
}

var api = builder.Configuration.GetSection(SuperheroApiOptions.Section).Get<SuperheroApiOptions>() ?? new SuperheroApiOptions();
var sweep = SweepOptions.From(builder.Configuration);

builder.Services.AddHeroesLookups(databasePath, readOnly: false, sweep.InitialMaxKnownId);
builder.Services.AddHeroesSweep(api, sweep);
if (sweep.Enabled) builder.Services.AddHostedService<SweepWorker>();
builder.Services.AddRazorComponents();
// Set in code, not only in appsettings.json: the file is not loaded when the app starts from another folder.
builder.Services.PostConfigure<HostFilteringOptions>(o => o.AllowedHosts = ["localhost", "127.0.0.1", "[::1]"]);

var app = builder.Build();

SchemaInitializer.Initialize(app.Services.GetRequiredService<SqliteConnectionFactory>());
app.Services.GetRequiredService<SweepStore>().ResetDenied();
app.Logger.LogInformation("Database: {DatabasePath}; API mode {Mode}; sweep {Sweep}", databasePath, api.IsLive ? "Live" : "Fixtures", sweep.Enabled ? "on" : "off");

app.UseExceptionHandler("/Error", createScopeForErrors: true);
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>();

var snakeCase = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
app.MapGet("/health", async (IHeroRepository repository, IRequestBudget budget, TimeProvider time) =>
{
    var now = time.GetUtcNow();
    var status = await repository.GetStatusAsync();
    var usage = budget.GetUsage();
    // The catalogue block's fields at the top level, then the fields only /health has.
    var health = JsonSerializer.SerializeToNode(CatalogueBlock.From(status, now, sweep.Ttl), snakeCase)!.AsObject();
    health["database_path"] = databasePath;
    health["budget"] = JsonSerializer.SerializeToNode(new HealthBudget(usage.MinuteUsed, usage.DayUsed, StatusText.Iso(usage.MinuteFreesAt), StatusText.Iso(usage.DayFreesAt)), snakeCase);
    health["last_success_at"] = StatusText.Iso(status.LastSuccessAt);
    health["last_failure_kind"] = status.LastFailureKind;
    return Results.Text(health.ToJsonString(), "application/json");
});

await app.StartAsync();
try { LocalhostOnly.CheckBound(app.Services.GetRequiredService<IServer>()); }
catch (InvalidOperationException e)
{
    app.Logger.LogCritical("{Message}", e.Message);
    await app.StopAsync();
    return 1;
}
await app.WaitForShutdownAsync();
return 0;

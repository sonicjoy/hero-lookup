using System.Text.Json;
using Heroes.Core;
using Heroes.Core.Api;
using Heroes.Core.Budget;
using Heroes.Core.Model;
using Heroes.Core.Services;
using Heroes.Core.Storage;
using Heroes.Web;
using Heroes.Web.Components;

var builder = WebApplication.CreateBuilder(args);

LocalhostOnly.Check(builder.Configuration[WebHostDefaults.ServerUrlsKey]);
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
var sweep = new SweepOptions();
builder.Configuration.GetSection(SweepOptions.Section).Bind(sweep);
if (int.TryParse(builder.Configuration["Catalogue:MaxKnownId"], out var maxKnownId)) sweep.InitialMaxKnownId = maxKnownId;

builder.Services.AddHeroesLookups(databasePath, readOnly: false, sweep.InitialMaxKnownId);
builder.Services.AddHeroesSweep(api, sweep);
if (sweep.Enabled) builder.Services.AddHostedService<SweepWorker>();
builder.Services.AddRazorComponents();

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
    return Results.Json(new HealthReport(
        CatalogueBlock.From(status, now, sweep.Ttl),
        databasePath,
        new HealthBudget(usage.MinuteUsed, usage.DayUsed, StatusText.Iso(usage.MinuteFreesAt), StatusText.Iso(usage.DayFreesAt)),
        StatusText.Iso(status.LastSuccessAt),
        status.LastFailureKind).Flatten(), snakeCase);
});

app.Run();
return 0;

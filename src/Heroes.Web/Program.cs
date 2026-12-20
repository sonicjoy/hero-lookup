using Heroes.Core;
using Heroes.Core.Api;
using Heroes.Core.Services;
using Heroes.Core.Storage;
using Heroes.Web;
using Heroes.Web.Components;

var builder = WebApplication.CreateBuilder(args);

var databasePath = DatabasePath.Validate(builder.Configuration[DatabasePath.SettingName]);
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
var sweepStore = app.Services.GetRequiredService<SweepStore>();
sweepStore.ResetDenied();
sweepStore.EnsureMaxKnownId(sweep.InitialMaxKnownId);
app.Logger.LogInformation("Database: {DatabasePath}; API mode {Mode}; sweep {Sweep}", databasePath, api.IsLive ? "Live" : "Fixtures", sweep.Enabled ? "on" : "off");

app.UseExceptionHandler("/Error", createScopeForErrors: true);
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>();

app.Run();

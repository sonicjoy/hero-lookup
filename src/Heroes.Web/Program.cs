using Heroes.Core.Storage;
using Heroes.Web.Components;

var builder = WebApplication.CreateBuilder(args);

var databasePath = DatabasePath.Validate(builder.Configuration[DatabasePath.SettingName]);
var connections = new SqliteConnectionFactory(databasePath);
builder.Services.AddSingleton(connections);
builder.Services.AddRazorComponents();

var app = builder.Build();

SchemaInitializer.Initialize(connections);
app.Logger.LogInformation("Database: {DatabasePath}", databasePath);

app.UseExceptionHandler("/Error", createScopeForErrors: true);
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>();

app.Run();

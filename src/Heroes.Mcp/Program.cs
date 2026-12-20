using Heroes.Core;
using Heroes.Core.Services;
using Heroes.Core.Storage;
using Heroes.Mcp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// Read-only: no token, no API client, no budget, and the schema is never created (design: MCP never writes).
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = args, ContentRootPath = AppContext.BaseDirectory });

// stdout carries the protocol; every log line goes to stderr.
builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);

var databasePath = DatabasePath.Validate(builder.Configuration[DatabasePath.SettingName]);
var sweep = new SweepOptions();
builder.Configuration.GetSection(SweepOptions.Section).Bind(sweep);
if (int.TryParse(builder.Configuration["Catalogue:MaxKnownId"], out var maxKnownId)) sweep.InitialMaxKnownId = maxKnownId;

builder.Services.AddSingleton(sweep);
builder.Services.AddHeroesLookups(databasePath, readOnly: true, sweep.InitialMaxKnownId);
builder.Services.AddMcpServer().WithStdioServerTransport().WithToolsFromAssembly(typeof(HeroTools).Assembly);

var host = builder.Build();
host.Services.GetRequiredService<ILogger<HeroTools>>().LogInformation("Heroes MCP reading {DatabasePath} (read-only)", databasePath);
await host.RunAsync();

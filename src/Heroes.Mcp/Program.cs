using System.Text.Json;
using System.Text.Json.Nodes;
using Heroes.Core;
using Heroes.Core.Services;
using Heroes.Core.Storage;
using Heroes.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

// Read-only: no token, no API client, no budget, and the schema is never created (design: MCP never writes).
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = args, ContentRootPath = AppContext.BaseDirectory });

// stdout carries the protocol; every log line goes to stderr.
builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);

var databasePath = DatabasePath.Validate(builder.Configuration[DatabasePath.SettingName]);
var sweep = SweepOptions.From(builder.Configuration);

builder.Services.AddSingleton(sweep);
builder.Services.AddHeroesLookups(databasePath, readOnly: true, sweep.InitialMaxKnownId);
builder.Services.AddMcpServer().WithStdioServerTransport().WithToolsFromAssembly(typeof(HeroTools).Assembly, HeroTools.Json);

var host = builder.Build();

// Clients may check every result against the output schema, error results included (the design puts
// {code, message} in an error's structured content). So each schema admits either the result or an error.
var error = JsonSerializer.SerializeToElement(new
{
    type = "object",
    properties = new { code = new { type = "string", @enum = new[] { "catalogue_loading", "invalid_argument", "internal_error" } }, message = new { type = "string" } },
    required = new[] { "code", "message" },
});
foreach (var tool in host.Services.GetServices<McpServerTool>())
    if (tool.ProtocolTool.OutputSchema is { } result)
        tool.ProtocolTool.OutputSchema = JsonSerializer.SerializeToElement(new JsonObject
        {
            ["type"] = "object",
            ["anyOf"] = new JsonArray(JsonNode.Parse(result.GetRawText()), JsonNode.Parse(error.GetRawText())),
        });

host.Services.GetRequiredService<ILogger<HeroTools>>().LogInformation("Heroes MCP reading {DatabasePath} (read-only)", databasePath);
await host.RunAsync();

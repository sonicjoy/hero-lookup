using System.Text.Json;
using System.Text.Json.Nodes;
using Heroes.Core;
using Heroes.Core.Model;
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
    properties = new { code = new { type = "string", @enum = ToolErrorCode.All }, message = new { type = "string" } },
    required = new[] { "code", "message" },
});
foreach (var tool in host.Services.GetServices<McpServerTool>())
    if (tool.ProtocolTool.OutputSchema is { } result)
        tool.ProtocolTool.OutputSchema = JsonSerializer.SerializeToElement(new JsonObject
        {
            ["type"] = "object",
            ["anyOf"] = new JsonArray(JsonNode.Parse(result.GetRawText()), JsonNode.Parse(error.GetRawText())),
        });

// ids is optional in the signature only so a missing one reaches the tool's invalid_argument; the schema still
// tells clients it is required and holds 1 to 10 ids.
foreach (var tool in host.Services.GetServices<McpServerTool>().Where(t => t.ProtocolTool.Name == "get_hero"))
{
    var input = JsonNode.Parse(tool.ProtocolTool.InputSchema.GetRawText())!.AsObject();
    input["required"] = new JsonArray("ids");
    var ids = input["properties"]!["ids"]!.AsObject();
    NotNull(ids, "array");
    ids["minItems"] = 1;
    ids["maxItems"] = HeroTools.MaxIds;
    tool.ProtocolTool.InputSchema = JsonSerializer.SerializeToElement(input);
}

// The same for build_squad: size and stats are required, with their bounds and names.
foreach (var tool in host.Services.GetServices<McpServerTool>().Where(t => t.ProtocolTool.Name == "build_squad"))
{
    var input = JsonNode.Parse(tool.ProtocolTool.InputSchema.GetRawText())!.AsObject();
    input["required"] = new JsonArray("size", "stats");
    var properties = input["properties"]!.AsObject();
    NotNull(properties["size"]!.AsObject(), "integer");
    NotNull(properties["stats"]!.AsObject(), "array");
    properties["size"]!["minimum"] = 1;
    properties["size"]!["maximum"] = SquadBuilder.MaxSize;
    properties["stats"]!["minItems"] = 1;
    properties["stats"]!["maxItems"] = Powerstats.Names.Length;
    properties["alignment"]!["enum"] = new JsonArray([.. Alignments.All.Select(a => (JsonNode)a), null]);
    properties["stats"]!["uniqueItems"] = true;
    properties["stats"]!["items"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. Powerstats.Names.Select(n => (JsonNode)n)]) };
    tool.ProtocolTool.InputSchema = JsonSerializer.SerializeToElement(input);
}

// search_heroes: name the values stat and sort_by take (null stays allowed: both are optional).
foreach (var tool in host.Services.GetServices<McpServerTool>().Where(t => t.ProtocolTool.Name == "search_heroes"))
{
    var input = JsonNode.Parse(tool.ProtocolTool.InputSchema.GetRawText())!.AsObject();
    var properties = input["properties"]!.AsObject();
    properties["stat"]!["enum"] = new JsonArray([.. Powerstats.Names.Select(n => (JsonNode)n), null]);
    properties["sort_by"]!["enum"] = new JsonArray("name", "stat", null);
    tool.ProtocolTool.InputSchema = JsonSerializer.SerializeToElement(input);
}

host.Services.GetRequiredService<ILogger<HeroTools>>().LogInformation("Heroes MCP reading {DatabasePath} (read-only)", databasePath);
await host.RunAsync();

// A required argument is declared nullable only so that a missing one reaches the tool's invalid_argument; the schema
// still gives clients its real type, without null or a null default.
static void NotNull(JsonObject property, string type)
{
    property["type"] = type;
    property.Remove("default");
}

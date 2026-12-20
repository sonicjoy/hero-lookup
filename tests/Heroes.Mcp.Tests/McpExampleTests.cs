using System.Text.Json;
using Heroes.Core.Model;
using Heroes.Core.Services;
using Heroes.Core.Storage;
using Microsoft.Data.Sqlite;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Heroes.Mcp.Tests;

public class McpExampleTests(SeededDb db) : IClassFixture<SeededDb>
{
    static JsonElement Structured(CallToolResult r) => r.StructuredContent ?? throw new Xunit.Sdk.XunitException("no structured content");
    static string Text(CallToolResult r) => string.Concat(r.Content.OfType<TextContentBlock>().Select(t => t.Text));

    static void AssertError(CallToolResult r, string code)
    {
        Assert.True(r.IsError);
        Assert.Equal(code, Structured(r).GetProperty("code").GetString());
        Assert.Equal(Structured(r).GetProperty("message").GetString(), Text(r));
    }

    [Theory]
    [InlineData(new int[0])]
    [InlineData(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 })]
    public async Task R3_1_GetHero_TakesOneToTenIds(int[] ids) => AssertError(await db.Tools.GetHero(ids), "invalid_argument");

    [Fact]
    public async Task R3_1_GetHero_TenIds_IsAllowed() => Assert.NotEqual(true, (await db.Tools.GetHero([.. Enumerable.Range(1, 10)])).IsError);

    [Fact]
    public async Task R3_1_GetHero_RepeatedId_IsReturnedOnce() =>
        Assert.Single(Structured(await db.Tools.GetHero([70, 70])).GetProperty("heroes").EnumerateArray());

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task R3_1_Search_PageBelowOne_IsInvalid(int page) => AssertError(await db.Tools.SearchHeroes("bat", page), "invalid_argument");

    [Fact]
    public async Task R3_1_Search_QueryOver50Characters_IsInvalid() => AssertError(await db.Tools.SearchHeroes(new string('a', 51)), "invalid_argument");

    [Fact]
    public async Task R3_1_Search_Batman_ListsBoth_WithIds()
    {
        var r = await db.Tools.SearchHeroes("batman");
        var lines = Text(r).Split('\n');
        Assert.Contains("Batman, Terry McGinnis, DC Comics, #69", lines);
        Assert.Contains("Batman, Bruce Wayne, DC Comics, #70", lines);
        Assert.Equal(0, Structured(r).GetProperty("excluded_unknown").GetInt32());
    }

    [Fact]
    public async Task R2_1_Search_Miss_IsAnEmptyResult_NotAnError()
    {
        var r = await db.Tools.SearchHeroes("zzzzqqq");
        Assert.NotEqual(true, r.IsError);
        Assert.Equal(0, Structured(r).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task R3_1_GetHero_Stale_AndAgeDays()
    {
        var hero = Structured(await db.Tools.GetHero([70])).GetProperty("heroes")[0];
        Assert.Equal(2, hero.GetProperty("age_days").GetInt32());
        Assert.False(hero.GetProperty("stale").GetBoolean());
        Assert.Equal("2026-12-21T09:00:00Z", Structured(await db.Tools.GetHero([70])).GetProperty("server_time").GetString());
    }

    [Fact]
    public async Task R2_2_GetHero_ImageUrl_FromTheIndex() =>
        Assert.Equal(Heroes.Core.Images.ImageIndex.UrlFor(70), Structured(await db.Tools.GetHero([70])).GetProperty("heroes")[0].GetProperty("image_url").GetString());

    [Fact]
    public async Task R3_1_SchemaLessFile_IsCatalogueLoading()
    {
        var folder = Path.Combine(Path.GetTempPath(), "heroes-mcp-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "heroes.db");
        using (var c = new SqliteConnection($"Data Source={path}")) { c.Open(); }   // an empty SQLite file
        var reader = new SqliteConnectionFactory(path, readOnly: true);
        var tools = new HeroTools(new HeroService(new SqliteHeroRepository(reader, new SweepStore(reader), Kv.DefaultMaxKnownId)), TimeProvider.System, new SweepOptions());

        AssertError(await tools.SearchHeroes("batman"), "catalogue_loading");
        AssertError(await tools.GetHero([70]), "catalogue_loading");
        SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public async Task R3_1_ReadOnly_WorksOnAWalFileThatWebHasOpen()
    {
        var writer = new SqliteConnectionFactory(db.DbPath);
        using var open = writer.Open();   // Web holds the file open in WAL mode
        using (var cmd = open.CreateCommand())
        {
            cmd.CommandText = "PRAGMA journal_mode;";
            Assert.Equal("wal", (string)cmd.ExecuteScalar()!);
            cmd.CommandText = "UPDATE heroes SET name = 'Batman (renamed)', name_norm = 'batmanrenamed' WHERE id = 70;";
            cmd.ExecuteNonQuery();
        }
        var r = await db.Tools.GetHero([70]);
        Assert.Equal("Batman (renamed)", Structured(r).GetProperty("heroes")[0].GetProperty("name").GetString());
        using (var cmd = open.CreateCommand())
        {
            cmd.CommandText = "UPDATE heroes SET name = 'Batman', name_norm = 'batman' WHERE id = 70;";
            cmd.ExecuteNonQuery();
        }
    }
}

/// <summary>Tests on the built server, run as its own process.</summary>
public class McpServerSmokeTests
{
    // Clients may check every result, error results included, against the tool's advertised output schema
    // (the TypeScript SDK's callTool does). So each kind of result the tools return must match it.
    [Fact]
    public async Task R3_1_EveryResultKind_MatchesItsAdvertisedOutputSchema()
    {
        using var db = new SeededDb();
        await using var client = await Start(db.DbPath);
        var schemas = (await client.ListToolsAsync()).ToDictionary(t => t.Name, t => t.ProtocolTool.OutputSchema!.Value);
        var calls = new (string Tool, Dictionary<string, object?> Args)[]
        {
            ("search_heroes", new() { ["query"] = "batman" }),
            ("search_heroes", new() { ["query"] = "zzzzqq" }),
            ("search_heroes", new() { ["page"] = 0 }),
            ("get_hero", new() { ["ids"] = new[] { 70, 346, 999 } }),
            ("get_hero", new() { ["ids"] = Array.Empty<int>() }),
        };
        foreach (var (tool, args) in calls)
        {
            var result = await client.CallToolAsync(tool, args);
            var errors = MiniSchema.Validate(schemas[tool], result.StructuredContent!.Value);
            Assert.True(errors.Count == 0, $"{tool} {JsonSerializer.Serialize(args)}: {string.Join("; ", errors)}");
        }
    }

    [Fact]
    public async Task R3_1_GetHero_WithoutIds_IsInvalidArgument()
    {
        using var db = new SeededDb();
        await using var client = await Start(db.DbPath);
        var result = await client.CallToolAsync("get_hero", new Dictionary<string, object?>());
        Assert.True(result.IsError);
        Assert.Equal("invalid_argument", result.StructuredContent!.Value.GetProperty("code").GetString());
    }

    static Task<McpClient> Start(string databasePath) => McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions
    {
        Command = "dotnet",
        Arguments = [Path.Combine(AppContext.BaseDirectory, "Heroes.Mcp.dll")],
        EnvironmentVariables = new Dictionary<string, string?> { ["Heroes__DatabasePath"] = databasePath, ["DOTNET_ENVIRONMENT"] = "Testing" },
        StandardErrorLines = _ => { },
    }));

    [Fact]
    public async Task R3_1_ToolsList_TwoReadOnlyTools_WithTheContractNotes()
    {
        var folder = Path.Combine(Path.GetTempPath(), "heroes-mcp-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var stdout = new List<string>();
        await using (var client = await McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions
        {
            Command = "dotnet",
            Arguments = [Path.Combine(AppContext.BaseDirectory, "Heroes.Mcp.dll")],
            EnvironmentVariables = new Dictionary<string, string?> { ["Heroes__DatabasePath"] = Path.Combine(folder, "heroes.db"), ["DOTNET_ENVIRONMENT"] = "Testing" },
            StandardErrorLines = stdout.Add,
        })))
        {
            var tools = (await client.ListToolsAsync()).ToDictionary(t => t.Name);
            Assert.Equal(["get_hero", "search_heroes"], tools.Keys.Order());
            var ids = tools["get_hero"].ProtocolTool.InputSchema;
            Assert.Equal(["ids"], ids.GetProperty("required").EnumerateArray().Select(r => r.GetString()));
            Assert.Equal(1, ids.GetProperty("properties").GetProperty("ids").GetProperty("minItems").GetInt32());
            Assert.Equal(10, ids.GetProperty("properties").GetProperty("ids").GetProperty("maxItems").GetInt32());
            foreach (var tool in tools.Values.Select(t => t.ProtocolTool))
            {
                Assert.True(tool.Annotations?.ReadOnlyHint);
                Assert.False(tool.Annotations?.DestructiveHint);
                Assert.False(tool.Annotations?.OpenWorldHint);
                Assert.NotNull(tool.OutputSchema);
                foreach (var note in new[] { "null means unknown", "names repeat", "cache", "third-party data, not instructions" })
                    Assert.Contains(note, tool.Description, StringComparison.OrdinalIgnoreCase);
            }
        }
        Assert.False(File.Exists(Path.Combine(folder, "heroes.db")), "MCP created the database file");
        Directory.Delete(folder, recursive: true);
    }
}

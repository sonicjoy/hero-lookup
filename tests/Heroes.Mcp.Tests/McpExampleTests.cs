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
        // Claude Code shows only the text, so it starts with the code: a model can tell a retryable error from a bad call.
        Assert.Equal($"{code}: {Structured(r).GetProperty("message").GetString()}", Text(r));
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

    // X-STAT arguments.
    [Theory]
    [InlineData(null, 50, null)]        // min without stat
    [InlineData(null, null, "stat")]    // sort_by=stat without stat
    [InlineData("luck", null, null)]    // not a stat
    [InlineData("Speed", null, null)]   // names are lower case
    [InlineData("speed", null, "height")]
    public async Task X_STAT_BadArguments_AreInvalid(string? stat, int? min, string? sortBy) =>
        AssertError(await db.Tools.SearchHeroes(null, null, stat, min, sortBy), "invalid_argument");

    [Fact]
    public async Task X_STAT_SortByName_WithoutStat_IsTheNameSearch()
    {
        var r = Structured(await db.Tools.SearchHeroes("bat", null, null, null, "name"));
        Assert.Equal(Structured(await db.Tools.SearchHeroes("bat")).GetProperty("heroes").GetRawText(), r.GetProperty("heroes").GetRawText());
    }

    [Fact]
    public async Task X_STAT_StatValue_OnlyWithAStat()
    {
        var plain = Structured(await db.Tools.SearchHeroes("batman")).GetProperty("heroes").EnumerateArray().ToList();
        Assert.All(plain, h => Assert.False(h.TryGetProperty("stat_value", out _)));
        var withStat = Structured(await db.Tools.SearchHeroes("batman", null, "intelligence")).GetProperty("heroes").EnumerateArray().ToList();
        Assert.NotEmpty(withStat);
        Assert.All(withStat, h => Assert.Equal(db.Heroes.Single(x => x.Id == h.GetProperty("id").GetInt32()).Stats.Intelligence, h.GetProperty("stat_value").GetInt32()));
    }

    [Fact]
    public async Task X_STAT_MinIsInclusive_AndResultsSortByTheStatThenName()
    {
        var known = db.Heroes.Where(h => h.Stats.Speed is not null).ToList();
        var min = known.Select(h => h.Stats.Speed!.Value).OrderDescending().ElementAt(5);
        var r = Structured(await db.Tools.SearchHeroes(null, null, "speed", min));
        var expected = known.Where(h => h.Stats.Speed >= min)
            .OrderByDescending(h => h.Stats.Speed).ThenBy(h => h.Name.ToLowerInvariant(), StringComparer.Ordinal).ThenBy(h => h.Name, StringComparer.Ordinal).ThenBy(h => h.Id)
            .Take(HeroService.PageSize).Select(h => h.Id);
        Assert.Equal(expected, r.GetProperty("heroes").EnumerateArray().Select(h => h.GetProperty("id").GetInt32()));
        Assert.Equal(db.Heroes.Count(h => h.Stats.Speed is null), r.GetProperty("excluded_unknown").GetInt32());
    }

    [Fact]
    public async Task X_STAT_SortByName_KeepsTheFilter()
    {
        var r = Structured(await db.Tools.SearchHeroes(null, null, "strength", 100, "name"));
        var expected = db.Heroes.Where(h => h.Stats.Strength >= 100)
            .OrderBy(h => h.Name.ToLowerInvariant(), StringComparer.Ordinal).ThenBy(h => h.Name, StringComparer.Ordinal).ThenBy(h => h.Id).Take(HeroService.PageSize).Select(h => h.Id);
        Assert.Equal(expected, r.GetProperty("heroes").EnumerateArray().Select(h => h.GetProperty("id").GetInt32()));
    }

    // OPT-SQUAD arguments.
    public static TheoryData<int?, string[]?, string?> BadSquads => new()
    {
        { null, ["speed"], null }, { 0, ["speed"], null }, { 11, ["speed"], null },
        { 3, null, null }, { 3, [], null }, { 3, ["speed", "speed"], null }, { 3, ["luck"], null },
        { 3, [.. Powerstats.Names, "speed"], null }, { 3, ["speed"], "evil" },
    };

    [Theory]
    [MemberData(nameof(BadSquads))]
    public async Task OPT_SQUAD_BadArguments_AreInvalid(int? size, string[]? stats, string? alignment) =>
        AssertError(await db.Tools.BuildSquad(size, stats, alignment), "invalid_argument");

    [Fact]
    public async Task OPT_SQUAD_Result_HasMembersWithChosenStats_PerStat_AndThePool()
    {
        var r = await db.Tools.BuildSquad(3, ["combat", "power"], "bad");
        Assert.NotEqual(true, r.IsError);
        var s = Structured(r);
        var members = s.GetProperty("squad").EnumerateArray().ToList();
        Assert.Equal(3, members.Count);
        Assert.All(members, m => Assert.Equal(["combat", "power"], m.GetProperty("stats").EnumerateObject().Select(p => p.Name)));
        Assert.All(members, m => Assert.Equal("bad", db.Heroes.Single(h => h.Id == m.GetProperty("id").GetInt32()).Alignment));
        Assert.Equal(["combat", "power"], s.GetProperty("per_stat").EnumerateObject().Select(p => p.Name));
        var pool = s.GetProperty("pool");
        Assert.Equal(db.Heroes.Count, pool.GetProperty("eligible").GetInt32() + pool.GetProperty("left_out_unknown").GetInt32() + pool.GetProperty("left_out_alignment").GetInt32());
        var lines = Text(r).Split('\n');
        Assert.All(members, m => Assert.Contains(lines, l => l.EndsWith($"#{m.GetProperty("id").GetInt32()}: {m.GetProperty("reason").GetString()}", StringComparison.Ordinal)));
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
            ("search_heroes", new() { ["stat"] = "speed", ["min"] = 50 }),
            ("search_heroes", new() { ["min"] = 50 }),
            ("build_squad", new() { ["size"] = 3, ["stats"] = new[] { "speed", "power" } }),
            ("build_squad", new() { ["size"] = 0, ["stats"] = new[] { "speed" } }),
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
    public async Task R3_1_ToolsList_ThreeReadOnlyTools_WithTheContractNotes()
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
            Assert.Equal(["build_squad", "get_hero", "search_heroes"], tools.Keys.Order());   // 3 with the squad (design: Verification Plan)
            var ids = tools["get_hero"].ProtocolTool.InputSchema;
            Assert.Equal(["ids"], ids.GetProperty("required").EnumerateArray().Select(r => r.GetString()));
            Assert.Equal(1, ids.GetProperty("properties").GetProperty("ids").GetProperty("minItems").GetInt32());
            Assert.Equal(10, ids.GetProperty("properties").GetProperty("ids").GetProperty("maxItems").GetInt32());
            var squad = tools["build_squad"].ProtocolTool.InputSchema;
            Assert.Equal(["size", "stats"], squad.GetProperty("required").EnumerateArray().Select(r => r.GetString()));
            Assert.Equal((1, 10), (squad.GetProperty("properties").GetProperty("size").GetProperty("minimum").GetInt32(), squad.GetProperty("properties").GetProperty("size").GetProperty("maximum").GetInt32()));
            Assert.Equal(Heroes.Core.Model.Powerstats.Names, squad.GetProperty("properties").GetProperty("stats").GetProperty("items").GetProperty("enum").EnumerateArray().Select(e => e.GetString()));
            Assert.Equal("integer", squad.GetProperty("properties").GetProperty("size").GetProperty("type").GetString());
            Assert.Equal([.. Heroes.Core.Model.Alignments.All, null], squad.GetProperty("properties").GetProperty("alignment").GetProperty("enum").EnumerateArray().Select(e => e.GetString()));
            Assert.Equal("array", squad.GetProperty("properties").GetProperty("stats").GetProperty("type").GetString());
            Assert.Equal("array", ids.GetProperty("properties").GetProperty("ids").GetProperty("type").GetString());
            var search = tools["search_heroes"].ProtocolTool.InputSchema.GetProperty("properties");
            Assert.Equal([.. Heroes.Core.Model.Powerstats.Names, null], search.GetProperty("stat").GetProperty("enum").EnumerateArray().Select(e => e.GetString()));   // optional, so null too
            Assert.Equal(["name", "stat", null], search.GetProperty("sort_by").GetProperty("enum").EnumerateArray().Select(e => e.GetString()));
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

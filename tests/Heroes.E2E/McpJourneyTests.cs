using System.Text.Json;
using Heroes.E2E.Harness;

namespace Heroes.E2E;

public class McpJourneyTests
{
    [Fact]
    public async Task E2E_CUJ4b_Mcp_ShowsUpdatesDenied()
    {
        await using var host = new McpHost();
        await Seeder.SeedAsync(host.DatabasePath, DateTimeOffset.UtcNow);
        Seeder.Exec(host.DatabasePath, "UPDATE kv SET value = 'denied' WHERE key = 'updates';");
        await host.StartAsync();

        var result = await host.CallAsync("search_heroes", new() { ["query"] = "batman" });

        Assert.NotEqual(true, result.IsError);
        var structured = McpHost.Structured(result);
        Assert.Equal("denied", structured.GetProperty("catalogue").GetProperty("updates").GetString());
        Assert.Contains("Live updates are unavailable; showing saved data.", structured.GetProperty("catalogue").GetProperty("notice").GetString());
        Assert.Contains(structured.GetProperty("heroes").EnumerateArray(), h => h.GetProperty("id").GetInt32() == 70);
    }

    [Fact]
    public async Task E2E_CUJ5_Agent_ComparesHeights_InOneCall()
    {
        await using var host = new McpHost();
        await Seeder.SeedAsync(host.DatabasePath, DateTimeOffset.UtcNow);
        await host.StartAsync();

        var found = McpHost.Structured(await host.CallAsync("search_heroes", new() { ["query"] = "iron man" }));
        Assert.Contains(found.GetProperty("heroes").EnumerateArray(), h => h.GetProperty("id").GetInt32() == 346);
        var result = await host.CallAsync("get_hero", new() { ["ids"] = new[] { 346, 149 } });

        Assert.NotEqual(true, result.IsError);
        var heroes = McpHost.Structured(result).GetProperty("heroes").EnumerateArray().ToDictionary(h => h.GetProperty("id").GetInt32());
        Assert.Equal(198, heroes[346].GetProperty("height_cm").GetInt32());
        Assert.Equal(188, heroes[149].GetProperty("height_cm").GetInt32());
        Assert.All(heroes.Values, h => Assert.EndsWith("Z", h.GetProperty("fetched_at").GetString()));
        var same = heroes[346].GetProperty("same_full_name").EnumerateArray().Select(r => (r.GetProperty("id").GetInt32(), r.GetProperty("name").GetString())).ToList();
        Assert.Contains((732, "Ironman"), same);
    }

    [Fact]
    public async Task E2E_CUJ6_Agent_StatQuery_ExcludesUnknowns()
    {
        await using var host = new McpHost();
        await Seeder.SeedAsync(host.DatabasePath, DateTimeOffset.UtcNow);
        await host.StartAsync();

        var result = await host.CallAsync("search_heroes", new() { ["stat"] = "intelligence", ["min"] = 91 });

        Assert.NotEqual(true, result.IsError);
        var structured = McpHost.Structured(result);
        var values = structured.GetProperty("heroes").EnumerateArray().Select(h => h.GetProperty("stat_value").GetInt32()).ToList();
        Assert.NotEmpty(values);
        Assert.All(values, v => Assert.True(v >= 91, $"{v} is under 91"));
        Assert.Equal(values.OrderByDescending(v => v), values);
        Assert.True(structured.GetProperty("excluded_unknown").GetInt32() > 0);
    }

    [Fact]
    public async Task E2E_CUJ7_Agent_Squad_OneFullNameEach()
    {
        await using var host = new McpHost();
        await Seeder.SeedAsync(host.DatabasePath, DateTimeOffset.UtcNow);
        await host.StartAsync();

        var result = await host.CallAsync("build_squad", new() { ["size"] = 4, ["stats"] = new[] { "speed", "intelligence" } });

        Assert.NotEqual(true, result.IsError);
        var structured = McpHost.Structured(result);
        var squad = structured.GetProperty("squad").EnumerateArray().ToList();
        Assert.Equal(4, squad.Count);
        Assert.All(squad, m => Assert.False(string.IsNullOrWhiteSpace(m.GetProperty("reason").GetString())));
        var keys = squad.Select(m => Seeder.Scalar(host.DatabasePath, $"SELECT full_name_key FROM heroes WHERE id = {m.GetProperty("id").GetInt32()};"))
            .OfType<string>().ToList();   // a NULL key comes back as DBNull and is left out
        Assert.Equal(keys.Count, keys.Distinct().Count());
        Assert.True(structured.GetProperty("pool").GetProperty("eligible").GetInt32() > 0);

        // Among good heroes, the 10 fastest by speed then id include two records of one full name (Impulse, #340, is the
        // second): only one may be picked, and the other is listed.
        var single = McpHost.Structured(await host.CallAsync("build_squad", new() { ["size"] = 10, ["stats"] = new[] { "speed" }, ["alignment"] = "good" }));
        var singleKeys = single.GetProperty("squad").EnumerateArray()
            .Select(m => Seeder.Scalar(host.DatabasePath, $"SELECT full_name_key FROM heroes WHERE id = {m.GetProperty("id").GetInt32()};")).OfType<string>().ToList();
        Assert.Equal(singleKeys.Count, singleKeys.Distinct().Count());
        Assert.Contains(single.GetProperty("pool").GetProperty("left_out_same_full_name").EnumerateArray(), l => l.GetString()!.EndsWith("#340", StringComparison.Ordinal));
    }

    [Fact]
    public async Task E2E_CUJ7_Agent_Squad_AverageReasonNamesItsStats()
    {
        await using var host = new McpHost();
        await Seeder.SeedAsync(host.DatabasePath, DateTimeOffset.UtcNow);
        await host.StartAsync();

        async Task<List<(int Id, string? Reason)>> ReasonsOfMembersWithNoBestValue(int size, string[] stats)
        {
            var result = await host.CallAsync("build_squad", new() { ["size"] = size, ["stats"] = stats });
            Assert.NotEqual(true, result.IsError);
            var structured = McpHost.Structured(result);
            var perStat = structured.GetProperty("per_stat");
            return structured.GetProperty("squad").EnumerateArray()
                .Where(m => stats.All(s => m.GetProperty("stats").GetProperty(s).GetInt32() != perStat.GetProperty(s).GetProperty("best").GetInt32()))
                .Select(m => (m.GetProperty("id").GetInt32(), m.GetProperty("reason").GetString())).ToList();
        }

        Assert.Equal([(637, "average 97 across combat and intelligence"), (278, "average 95 across combat and intelligence")],   // 94.5 rounds up
            await ReasonsOfMembersWithNoBestValue(10, ["combat", "intelligence"]));

        var single = await ReasonsOfMembersWithNoBestValue(4, ["combat"]);
        Assert.Equal(3, single.Count);
        Assert.All(single, m => Assert.Equal("combat 100", m.Reason));
    }

    [Fact]
    public async Task E2E_CUJ8_McpAlone_EmptyDb_SaysCatalogueLoading()
    {
        await using var host = new McpHost();
        await host.StartAsync();

        var result = await host.CallAsync("search_heroes", new() { ["query"] = "batman" });

        Assert.True(result.IsError);
        const string message = "The catalogue hasn't been loaded yet. Start the web app once to load it.";
        var structured = McpHost.Structured(result);
        Assert.Equal("catalogue_loading", structured.GetProperty("code").GetString());
        Assert.Equal(message, structured.GetProperty("message").GetString());
        Assert.Equal("catalogue_loading: " + message, McpHost.Text(result));
        Assert.False(File.Exists(host.DatabasePath), "MCP created the database file");
    }
}

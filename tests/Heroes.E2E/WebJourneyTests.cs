using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;
using Heroes.E2E.Harness;

namespace Heroes.E2E;

public class WebJourneyTests
{
    static readonly HtmlParser Parser = new();

    static async Task<AngleSharp.Html.Dom.IHtmlDocument> Page(WebHost host, string path)
    {
        var html = await host.CreateClient().GetStringAsync(path);
        Assert.DoesNotContain(WebHost.SentinelToken, html);   // S2: pages
        return Parser.ParseDocument(html);
    }

    static string Status(AngleSharp.Html.Dom.IHtmlDocument page) => page.QuerySelector("#status")!.TextContent.Trim();

    static async Task<JsonElement> Health(WebHost host)
    {
        var json = await host.CreateClient().GetStringAsync("/health");
        Assert.DoesNotContain(WebHost.SentinelToken, json);   // S2: /health
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    [Fact]
    public async Task E2E_CUJ1_SearchBatman_ThenOpen70_ShowsTheCard_NoApiCall()
    {
        await using var host = new WebHost();
        await host.SeedAsync();
        var before = host.ApiCalls();

        var page = await Page(host, "/?q=batman");

        var rows = page.QuerySelectorAll("a.hero-row").Select(s => s.TextContent.Trim()).ToList();
        Assert.Contains(rows, s => s.StartsWith("Batman, Terry McGinnis, DC Comics, #69"));
        Assert.Contains(rows, s => s.StartsWith("Batman, Bruce Wayne, DC Comics, #70"));
        var open = page.QuerySelectorAll("a.hero-row").Single(a => a.TextContent.Contains("#70")).GetAttribute("href")!;
        Assert.Equal("/?q=batman&open=70#card", open);

        page = await Page(host, open);
        var card = page.QuerySelector("#card .hero-card")!;
        Assert.Contains("Batman", card.QuerySelector(".name-bar")!.TextContent);
        Assert.NotNull(card.QuerySelector("img"));
        Assert.False(string.IsNullOrWhiteSpace(card.QuerySelector(".type-line")!.TextContent));
        Assert.Equal(["Gender", "Race", "Height", "Weight", "Eye colour", "Hair colour"], card.QuerySelectorAll("dl:not(.stats) > dt").Select(d => d.TextContent.Trim()));
        Assert.Equal(6, card.QuerySelectorAll(".stats dt").Length);
        Assert.Matches(@"^Data from \d{1,2} [A-Z][a-z]{2} \d{4} \d{2}:\d{2} UTC \(under 1 hour old\)$", card.QuerySelector(".age")!.TextContent.Trim());
        Assert.Equal("true", page.QuerySelectorAll("a.hero-row").Single(a => a.TextContent.Contains("#70")).GetAttribute("aria-current"));
        Assert.StartsWith("Catalogue: 732 heroes, updated ", Status(page));
        Assert.Equal(before, host.ApiCalls());
    }

    [Fact]
    public async Task E2E_CUJ2_ColdStart_SweepLoadsCatalogue()
    {
        await using var host = new WebHost(new Dictionary<string, string?> { ["Sweep:Enabled"] = "true" });
        _ = host.CreateClient();   // start the host and the sweep on an empty database
        string? loading = null;
        long seen = 0;
        for (var advances = 0; host.Kv("catalogue_complete") != "1"; advances++)
        {
            Assert.True(advances < 300, "the sweep did not finish within 300 advances");
            await WebHost.WaitUntil(() => host.ApiCalls() > seen && host.Scalar("SELECT outcome FROM api_calls ORDER BY id DESC LIMIT 1") is string, TimeSpan.FromSeconds(2));
            seen = host.ApiCalls();
            if (loading is null && seen > 0 && host.Kv("catalogue_complete") != "1") loading = Status(await Page(host, "/"));
            host.Clock.Advance(TimeSpan.FromSeconds(10));
        }

        Assert.Matches(@"^Catalogue loading: \d+ of \d+ ids checked\.", loading);
        Assert.StartsWith("Catalogue: 732 heroes, updated ", Status(await Page(host, "/")));
        var times = new List<long>();
        using (var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={host.DatabasePath}"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT at_ms FROM api_calls ORDER BY at_ms;";
            using var r = cmd.ExecuteReader();
            while (r.Read()) times.Add(r.GetInt64(0));
        }
        Assert.All(times, t => Assert.InRange(times.Count(x => x >= t && x < t + 60_000), 1, 6));
    }

    [Fact]
    public async Task E2E_CUJ3_BudgetSpent_SearchStillAnswers()
    {
        await using var host = new WebHost(new Dictionary<string, string?> { ["Sweep:Enabled"] = "true" });
        await host.SeedAsync(stale: true);
        var t = host.Clock.GetUtcNow();
        for (var i = 0; i < 10; i++)
            host.Exec($"INSERT INTO api_calls(at_ms, kind, target, units, outcome) VALUES ({t.ToUnixTimeMilliseconds()}, 'search', 'a', 1, 'ok');");

        _ = host.CreateClient();
        Assert.True(await WebHost.WaitUntil(() => host.Kv("updates") == "paused", TimeSpan.FromSeconds(10)), "updates never became paused");

        var page = await Page(host, "/?q=batman");
        Assert.Contains(page.QuerySelectorAll("a.hero-row"), s => s.TextContent.Contains("#69"));
        var freesAt = t.AddSeconds(60);
        var ceiling = new DateTimeOffset(freesAt.Year, freesAt.Month, freesAt.Day, freesAt.Hour, freesAt.Minute, 0, TimeSpan.Zero);
        if (ceiling < freesAt) ceiling = ceiling.AddMinutes(1);
        Assert.Contains($"Updates paused until {ceiling.ToString("HH:mm", CultureInfo.InvariantCulture)} UTC.", Status(page));
    }

    [Fact]
    public async Task E2E_CUJ4a_Web_AccessDenied_SweepStops()
    {
        await using var host = new WebHost(new Dictionary<string, string?> { ["Sweep:Enabled"] = "true", ["SuperheroApi:Fault"] = "access_denied" });
        await host.SeedAsync(stale: true);

        _ = host.CreateClient();
        Assert.True(await WebHost.WaitUntil(() => host.Kv("updates") == "denied", TimeSpan.FromSeconds(10)), "updates never became denied");
        var calls = host.ApiCalls();
        host.Clock.Advance(TimeSpan.FromSeconds(120));
        await Task.Delay(300);

        Assert.Contains("Live updates are unavailable; showing saved data.", Status(await Page(host, "/")));
        Assert.Equal("denied", (await Health(host)).GetProperty("updates").GetString());
        Assert.Equal(calls, host.ApiCalls());
    }
}

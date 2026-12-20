using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using CsCheck;
using Heroes.Core.Api;
using Heroes.Core.Images;
using Heroes.Core.Mapping;
using Heroes.Core.Model;
using Heroes.Web.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Heroes.Web.Tests;

public class HeroCardTests
{
    static readonly DateTimeOffset Now = new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);
    const string Placeholder = "placeholder/placeholder-lg.jpg";
    static readonly HtmlParser Parser = new();

    static readonly Lazy<IReadOnlyList<Hero>> Recorded = new(() => RecordedFixtures.HeroesById().Values.Select(json =>
    {
        using var doc = JsonDocument.Parse(json);
        return HeroMapper.Map(doc.RootElement, Now.AddDays(-2).ToUnixTimeMilliseconds())!;
    }).ToList());

    static async Task<IElement> Render<T>(Hero hero, IReadOnlyList<Hero>? same = null) where T : IComponent
    {
        var services = new ServiceCollection().AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, NullLoggerFactory.Instance);
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?> { ["Hero"] = hero, ["SameFullName"] = same ?? [], ["Now"] = Now });
            return (await renderer.RenderComponentAsync<T>(parameters)).ToHtmlString();
        });
        Assert.DoesNotContain(SuperheroApiOptions.FixturesSentinelToken, html);
        return Parser.ParseDocument($"<html><body>{html}</body></html>").Body!;
    }

    static string Field(IElement card, string name) =>
        card.QuerySelectorAll("dt").Single(dt => dt.TextContent.Trim() == name).NextElementSibling!.TextContent.Trim();

    static void AssertCardShowsTheModel(IElement card, Hero h)
    {
        Assert.Equal(h.HeightCm is { } cm ? $"{cm} cm" : "Unknown", Field(card, "Height"));
        Assert.Equal(h.WeightKg is { } kg ? $"{kg} kg" : "Unknown", Field(card, "Weight"));
        Assert.Equal(h.Gender ?? "Unknown", Field(card, "Gender"));
        Assert.Equal(h.Race ?? "Unknown", Field(card, "Race"));
        Assert.Equal(h.EyeColour ?? "Unknown", Field(card, "Eye colour"));
        Assert.Equal(h.HairColour ?? "Unknown", Field(card, "Hair colour"));
        Assert.DoesNotMatch(@"(^|\D)0 (cm|kg)", card.TextContent);
        var src = card.QuerySelector("img")!.GetAttribute("src");
        Assert.Equal(ImageIndex.UrlFor(h.Id) ?? Placeholder, src);
        if (ImageIndex.UrlFor(h.Id) is null) Assert.Contains("No image available", card.TextContent);
    }

    // Property, over every recorded hero: no card shows a number where the model has null, none shows "0 cm" or "0 kg",
    // and every image is an indexed file or the placeholder.
    [Fact]
    public async Task R2_2_EveryRecordedHero_CardShowsTheModel_UnknownNeverAsNumber()
    {
        foreach (var h in Recorded.Value)
            AssertCardShowsTheModel(await Render<HeroCard>(h), h);
    }

    // Property, over generated heroes: the same, with nulls and edge values in every field.
    [Fact]
    public Task R2_2_GeneratedHero_CardShowsTheModel_UnknownNeverAsNumber()
    {
        // Text as the mapper produces it: trimmed, or null when unknown.
        var text = Gen.OneOf(Gen.Const((string?)null), Gen.String[1, 12].Select(HeroMapper.Text));
        var number = Gen.OneOf(Gen.Const((int?)null), Gen.Int[1, 100_000].Select(i => (int?)i));
        var gen = Gen.Select(Gen.Int[1, 800], text, text, text, text, number, number);
        return gen.SampleAsync(async (id, gender, race, eye, hair, height, weight) =>
        {
            var h = TestHero.Make(id) with { Gender = gender, Race = race, EyeColour = eye, HairColour = hair, HeightCm = height, WeightKg = weight };
            AssertCardShowsTheModel(await Render<HeroCard>(h), h);
        }, iter: 200, seed: "0Wc3Hn8sQp1L");
    }

    // Property, over every recorded hero: every row carries its #id, and rows for heroes who share a name differ by
    // more than #id whenever the full name or publisher differs.
    [Fact]
    public async Task R2_1_XDUP_EveryRow_CarriesItsId_AndSameNamesDifferBeyondTheId()
    {
        var summaries = new Dictionary<int, string>();
        foreach (var h in Recorded.Value)
        {
            var row = await Render<HeroRow>(h);
            var summary = row.QuerySelector("details.hero-row > summary")!.TextContent.Trim();
            Assert.EndsWith($", #{h.Id}", summary);
            summaries[h.Id] = summary;
        }
        foreach (var group in Recorded.Value.GroupBy(h => h.Name).Where(g => g.Count() > 1))
            foreach (var a in group)
                foreach (var b in group.Where(b => b.Id > a.Id && (b.FullName != a.FullName || b.Publisher != a.Publisher)))
                    Assert.NotEqual(Regex.Replace(summaries[a.Id], @", #\d+$", ""), Regex.Replace(summaries[b.Id], @", #\d+$", ""));
    }

    // Rows written before the mapper cleaned text can still hold line breaks; the label must not.
    [Fact]
    public void R3_1_Label_HasNoLineBreak_EvenForOldRows() =>
        Assert.Equal("Bat man, Bruce  Wayne, DC, #900", (TestHero.Make(900) with { Name = "Bat\nman", FullName = "Bruce\r\nWayne", Publisher = "DC\u2028" }).Label);

    [Fact]
    public async Task R2_1_RowSummary_OmitsUnknownParts()
    {
        var row = await Render<HeroRow>(TestHero.Make(5) with { FullName = null, Publisher = null });
        Assert.Equal("Hero 5, #5", row.QuerySelector("summary")!.TextContent.Trim());
    }

    [Fact]
    public async Task XDUP_SameFullName_IsListedWithIds()
    {
        var card = await Render<HeroCard>(TestHero.Make(30), [TestHero.Make(282) with { Name = "Giant-Man" }, TestHero.Make(292) with { Name = "Goliath" }]);
        Assert.Contains("Same full name: Giant-Man #282, Goliath #292", card.TextContent);
    }

    [Fact]
    public async Task R2_2_DataAge_IsShown()
    {
        var card = await Render<HeroCard>(TestHero.Make(1) with { FetchedAtMs = Now.AddDays(-3).ToUnixTimeMilliseconds() });
        Assert.Equal("Data from 18 Dec 2026 09:00 UTC (3 days old)", card.QuerySelector(".age")!.TextContent.Trim());
    }

    [Fact]
    public async Task R2_2_IndexedImage_FallsBackToThePlaceholder_OnError()
    {
        var img = (await Render<HeroCard>(TestHero.Make(1))).QuerySelector("img")!;
        Assert.Equal(ImageIndex.UrlFor(1), img.GetAttribute("src"));
        Assert.Contains(Placeholder, img.GetAttribute("onerror"));
    }
}

static class TestHero
{
    public static Hero Make(int id) => new(id, $"Hero {id}", HeroMapper.NormaliseName($"Hero {id}"), "Some One", "some one", "Marvel Comics", "good",
        "Male", "Human", 180, 80, "Blue", "Black", new Powerstats(1, 2, 3, 4, 5, 6), "{}", new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds());
}

using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Heroes.Core.Mapping;
using Heroes.Core.Model;
using Heroes.Core.Storage;
using Heroes.Web;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;

namespace Heroes.Web.Tests;

/// <summary>
/// The A–Z index and card panel (docs/designs/hero-lookup-web-index.md): parameters, each link kind's href, page
/// states and the card panel, over a small seeded catalogue. Step 2 is tier basic: layout and wiring, so examples only.
/// </summary>
public sealed class HomeIndexTests : IDisposable
{
    readonly Heroes.Core.Tests.TempDbShim db = new();

    sealed class Host(string databasePath) : WebApplicationFactory<WebMarker>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("Heroes:DatabasePath", databasePath);
            builder.UseSetting("SuperheroApi:Mode", "Fixtures");
            builder.UseSetting("Sweep:Enabled", "false");
        }
    }

    public void Dispose() { SqliteConnection.ClearAllPools(); db.Dispose(); }

    static Hero Named(int id, string name) => TestHero.Make(id) with { Name = name, NameNorm = HeroMapper.NormaliseName(name) };

    // A: 2, B: 3 (one is "Bat Lash" for searches), C: 1, #: 1 ("3-D Man"). No Q, so Q is plain text.
    static readonly Hero[] Catalogue =
    [
        Named(1, "Abomination"), Named(2, "A-Bomb"),
        Named(7, "Bat Lash"), Named(8, "Batman"), Named(9, "Beast"),
        Named(20, "Combat Wombat"),
        Named(30, "3-D Man"),
    ];

    async Task<IHtmlDocument> Get(string path, Hero[]? heroes = null)
    {
        var connections = new SqliteConnectionFactory(db.DbPath);
        SchemaInitializer.Initialize(connections);
        await new SqliteHeroRepository(connections, new SweepStore(connections), Kv.DefaultMaxKnownId).UpsertAsync(heroes ?? Catalogue);
        using var host = new Host(db.DbPath);
        var html = await host.CreateClient().GetStringAsync(path);
        return new HtmlParser().ParseDocument(html);
    }

    static List<string> Rows(IHtmlDocument page) => page.QuerySelectorAll("a.hero-row").Select(a => a.TextContent.Trim()).ToList();
    static string? Current(IHtmlDocument page) => page.QuerySelector("nav[aria-label=Letters] [aria-current=page]")?.TextContent.Trim();
    static string Href(IHtmlDocument page, string selector) => page.QuerySelector(selector)!.GetAttribute("href")!;

    [Fact]
    public async Task R2_1_Index_DefaultView_IsTheLetterA()
    {
        var page = await Get("/");
        Assert.Equal(["A-Bomb, Some One, Marvel Comics, #2", "Abomination, Some One, Marvel Comics, #1"], Rows(page));
        Assert.Equal("A", Current(page));
        Assert.Contains("Oldest data on this page:", page.QuerySelector(".oldest")!.TextContent);
    }

    [Fact]
    public async Task R2_1_Index_ALetter_ListsOnlyItsGroup_EitherCase()
    {
        Assert.Equal(["Bat Lash, Some One, Marvel Comics, #7", "Batman, Some One, Marvel Comics, #8", "Beast, Some One, Marvel Comics, #9"], Rows(await Get("/?letter=b")));
        Assert.Equal("B", Current(await Get("/?letter=B")));
        Assert.Equal(["3-D Man, Some One, Marvel Comics, #30"], Rows(await Get("/?letter=0")));
    }

    // An invalid letter is ignored, as if absent: the default list shows, and no link writes a letter it never had.
    [Theory]
    [InlineData("/?letter=%C3%A9")]
    [InlineData("/?letter=zz")]
    [InlineData("/?letter=%E2%84%AA")] // the Kelvin sign, which lower-cases to "k"
    public async Task R2_1_Index_AnInvalidLetter_IsIgnored(string path)
    {
        var page = await Get(path);
        Assert.Equal("A", Current(page));
        Assert.Equal(2, Rows(page).Count);
        Assert.Equal("/?open=2#card", Href(page, "a.hero-row#hero-2"));
    }

    [Fact]
    public async Task R2_1_Index_DefaultView_PageLinks_WriteNoLetter()
    {
        var many = Enumerable.Range(1, 101).Select(i => Named(i, $"Ann {i:D3}")).ToArray();
        Assert.Equal("/?page=2", Href(await Get("/?page=1", many), "nav.pages a"));
    }

    [Fact]
    public async Task R2_1_Index_LetterBar_LinksLettersWithHeroes_EmptyOnesArePlainText()
    {
        var nav = (await Get("/?open=8")).QuerySelector("nav[aria-label=Letters]")!;
        var links = nav.QuerySelectorAll("a").ToDictionary(a => a.TextContent.Trim(), a => a.GetAttribute("href"));
        Assert.Equal(["#", "A", "B", "C"], links.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("/?letter=b&open=8", links["B"]);
        Assert.Equal("/?letter=0&open=8", links["#"]);
        Assert.Contains(nav.QuerySelectorAll("span"), s => s.TextContent.Trim() == "Q");
    }

    [Fact]
    public async Task R2_1_Index_AnEmptyHashGroup_IsPlainText_LikeAnyEmptyLetter()
    {
        var nav = (await Get("/", [Named(1, "Abomination")])).QuerySelector("nav[aria-label=Letters]")!;
        Assert.Contains(nav.QuerySelectorAll("span"), s => s.TextContent.Trim() == "#");
        Assert.DoesNotContain(nav.QuerySelectorAll("a"), a => a.TextContent.Trim() == "#");
    }

    [Fact]
    public async Task R2_1_Index_ASearch_WinsOverTheLetter_AndListsAcrossLetters()
    {
        var page = await Get("/?q=bat&letter=c");
        Assert.Equal(["Bat Lash, Some One, Marvel Comics, #7", "Batman, Some One, Marvel Comics, #8", "Combat Wombat, Some One, Marvel Comics, #20"], Rows(page));
        Assert.Null(Current(page));
        Assert.Equal("/?letter=c", Href(page, "nav[aria-label=Letters] a[href^='/?letter=c']"));
    }

    [Fact]
    public async Task R2_1_Index_ABlankSearch_CountsAsAbsent()
    {
        var page = await Get("/?q=%20%20&letter=c");
        Assert.Equal(["Combat Wombat, Some One, Marvel Comics, #20"], Rows(page));
        Assert.Equal("C", Current(page));
    }

    [Fact]
    public async Task R2_1_Index_RowLinks_KeepTheList_AndOpenTheCard()
    {
        Assert.Equal("/?q=bat&open=8#card", Href(await Get("/?q=bat"), "a.hero-row#hero-8"));
        Assert.Equal("/?letter=b&page=1&open=8#card", Href(await Get("/?letter=b&page=1&open=7"), "a.hero-row#hero-8"));
        Assert.Equal("/?open=1#card", Href(await Get("/"), "a.hero-row#hero-1"));
    }

    [Fact]
    public async Task R2_1_Index_SearchForm_SendsOnlyTheQuery()
    {
        var form = (await Get("/?letter=b&open=8")).QuerySelector("form")!;
        Assert.Equal("get", form.GetAttribute("method"));
        Assert.Equal(["q"], form.QuerySelectorAll("input").Select(i => i.GetAttribute("name")));
    }

    [Fact]
    public async Task R2_1_Index_PageLinks_KeepEverything_AndAlwaysWriteThePage()
    {
        var many = Enumerable.Range(1, 101).Select(i => Named(i, $"Bee {i:D3}")).ToArray();
        var page = await Get("/?letter=b&open=5", many);
        Assert.Equal(100, Rows(page).Count);
        Assert.Equal("/?letter=b&page=2&open=5", Href(page, "nav.pages a"));
        Assert.Equal("/?letter=b&page=1", Href(await Get("/?letter=b&page=9"), ".not-found a"));
        Assert.Equal("/?page=1", Href(await Get("/?letter=zz&page=9"), ".not-found a"));
    }

    [Fact]
    public async Task R2_1_Index_AnEmptyLetter_SaysSo()
    {
        var page = await Get("/?letter=q");
        Assert.Empty(Rows(page));
        Assert.Equal("No heroes under Q.", page.QuerySelector(".not-found")!.TextContent.Trim());
    }

    [Fact]
    public async Task R2_2_Panel_OpenShowsTheCard_MarksItsRow_AndLinksBack()
    {
        var page = await Get("/?letter=b&open=8");
        Assert.Equal("Batman", page.QuerySelector("#card .hero-card #hero-name-8")!.TextContent.Trim());
        Assert.Equal("true", page.QuerySelector("a.hero-row#hero-8")!.GetAttribute("aria-current"));
        Assert.Single(page.QuerySelectorAll("a.hero-row[aria-current]"));
        Assert.Equal("#hero-8", Href(page, "#card a.back"));
        Assert.Equal("Hero card", page.QuerySelector("section#card")!.GetAttribute("aria-label"));
    }

    [Fact]
    public async Task R2_2_Panel_AHeroOutsideTheList_StillShows_WithNoRowMarked()
    {
        var page = await Get("/?letter=a&open=8");
        Assert.NotNull(page.QuerySelector("#card #hero-name-8"));
        Assert.Empty(page.QuerySelectorAll("a.hero-row[aria-current]"));
    }

    [Fact]
    public async Task R2_2_Panel_AnIdNotStored_SaysSo_AndTheListStillShows()
    {
        var page = await Get("/?open=999");
        Assert.StartsWith("No hero #999 in the cache", page.QuerySelector("#card .not-found")!.TextContent.Trim());
        Assert.Equal(2, Rows(page).Count);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/?open=abc")]
    [InlineData("/?open=0")]
    [InlineData("/?open=-3")]
    public async Task R2_2_Panel_NoValidOpen_InvitesAChoice(string path)
    {
        var page = await Get(path);
        Assert.Equal("Choose a hero to see their card.", page.QuerySelector("#card .choose")!.TextContent.Trim());
        Assert.Null(page.QuerySelector("#card .hero-card"));
    }

    [Fact]
    public async Task R2_2_Page_HasNoScriptButBlazor_AndNoMissingStylesheet()
    {
        var page = await Get("/?open=8");
        Assert.Equal(["blazor.web"], page.QuerySelectorAll("script:not([type=importmap])").Select(s => Path.GetFileNameWithoutExtension(s.GetAttribute("src") ?? "inline").Split('.').Take(2).Aggregate((a, b) => a + "." + b)));
        Assert.DoesNotContain(page.QuerySelectorAll("link[rel=stylesheet]"), l => l.GetAttribute("href")!.Contains("Heroes.Web.styles"));
    }
}

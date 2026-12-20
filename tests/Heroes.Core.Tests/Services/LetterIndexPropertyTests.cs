using CsCheck;
using Heroes.Core.Mapping;
using Heroes.Core.Model;
using Heroes.Core.Services;
using Heroes.Core.Storage;

namespace Heroes.Core.Tests.Services;

/// <summary>
/// The web index's letter rule (addendum docs/designs/hero-lookup-web-index.md, "Letter rule (Heroes.Core)"; test basis L1–L6).
/// Catalogues mix names whose normalised form starts with a–z, a digit, a non-ASCII letter, or is empty (punctuation only).
/// The order oracle is the existing default search (SearchAsync with an empty query), not a re-implementation of the collation.
/// </summary>
public class LetterIndexPropertyTests
{
    sealed class Rig : IDisposable
    {
        readonly TempDb db = new();
        public SqliteHeroRepository Repository { get; }
        public HeroService Service { get; }

        public Rig()
        {
            var connections = new SqliteConnectionFactory(db.DbPath);
            SchemaInitializer.Initialize(connections);
            Repository = new SqliteHeroRepository(connections, new SweepStore(connections), Kv.DefaultMaxKnownId);
            Service = new HeroService(Repository);
        }

        public void Dispose() => db.Dispose();
    }

    /// <summary>Every group the URL can name: '0' for "#", then a–z.</summary>
    static readonly char[] Groups = ['0', .. Enumerable.Range('a', 26).Select(i => (char)i)];

    /// <summary>L1, written from the spec: the first char of name_norm when it is a–z, else '0'.</summary>
    static char GroupOf(Hero h) => h.NameNorm.Length > 0 && h.NameNorm[0] is >= 'a' and <= 'z' ? h.NameNorm[0] : '0';

    // The first visible character decides the group; a small set so groups repeat and names tie.
    static readonly Gen<string> AsciiStart = Gen.Char["aAbBmzZ"].Select(c => c.ToString());
    static readonly Gen<string> DigitStart = Gen.Char["0379"].Select(c => c.ToString());
    static readonly Gen<string> NonAsciiStart = Gen.Char["ÉéßЖжñΩ"].Select(c => c.ToString());
    static readonly Gen<string> PunctStart = Gen.Char["-?! ."].Array[1, 3].Select(c => new string(c)); // dropped by NormaliseName

    static readonly Gen<string> Tail = Gen.Char["abAB -é1!"].Array[0, 4].Select(c => new string(c));

    /// <summary>Names normalising to a–z, digit, non-ASCII or (punctuation only) empty first characters.</summary>
    static readonly Gen<string> Name = Gen.Frequency(
        (4, Gen.Select(AsciiStart, Tail, (s, t) => s + t)),
        (2, Gen.Select(DigitStart, Tail, (s, t) => s + t)),
        (2, Gen.Select(NonAsciiStart, Tail, (s, t) => s + t)),
        (1, Gen.Select(PunctStart, AsciiStart, Tail, (p, s, t) => p + s + t)),   // leading punctuation, then a letter
        (1, Gen.Select(PunctStart, Gen.Char["-?!."].Array[0, 2], (p, q) => p + new string(q))) // empty name_norm
    ).Select(s => s.Trim().Length == 0 ? "-?!" : s);

    static readonly Gen<Hero[]> Catalogue = Gen.Select(Gen.Int[1, 400], Name).Array[0, 60]
        .Select(xs => xs.DistinctBy(x => x.Item1).Select(x => TestHeroes.Make(x.Item1, x.Item2)).ToArray());

    /// <summary>Page sizes 1..120, with the web's 100 often.</summary>
    static readonly Gen<int> PageSize = Gen.Frequency((1, Gen.Const(HeroService.WebPageSize)), (3, Gen.Int[1, 120]));

    static readonly Gen<string> Query = Gen.Frequency((2, Gen.Const("")), (3, Gen.Char["abAB -é1"].Array[1, 3].Select(c => new string(c))));

    /// <summary>The full search order, from the existing default search (20 a page), followed to its end.</summary>
    static async Task<List<Hero>> SearchOrder(HeroService service, string query, int catalogueSize)
    {
        var all = new List<Hero>();
        var page = await service.SearchAsync(query, 1);
        for (var guard = 0; ; guard++)
        {
            Assert.True(guard <= catalogueSize / HeroService.PageSize + 2, "default search NextPage keeps going");
            all.AddRange(page.Heroes);
            if (page.NextPage is not { } next) break;
            page = await service.SearchAsync(query, next);
        }
        return all;
    }

    /// <summary>Every page of a letter from 1, following NextPage; checks PageSize and NextPage on each page.</summary>
    static async Task<List<HeroPage>> LetterPages(HeroService service, char group, int size, int catalogueSize)
    {
        var pages = new List<HeroPage>();
        var page = await service.ListByLetterAsync(group, 1, size);
        while (true)
        {
            pages.Add(page);
            Assert.True(pages.Count <= catalogueSize / size + 2, "ListByLetterAsync NextPage keeps going past the last hero");
            Assert.Equal(size, page.PageSize);
            Assert.True(page.Heroes.Count <= size, $"page {page.Page} has {page.Heroes.Count} rows, size {size}");
            Assert.Equal((long)page.Page * size < page.Total ? page.Page + 1 : null, page.NextPage);
            if (page.NextPage is not { } next) break;
            page = await service.ListByLetterAsync(group, next, size);
        }
        return pages;
    }

    // L1: every hero the repository returns for a group belongs to that group by the rule.
    [Fact]
    public Task R2_1_Letter_L1_EveryReturnedHero_HasThatGroup_ByTheRule() =>
        Catalogue.SampleAsync(async heroes =>
        {
            using var rig = new Rig();
            await rig.Repository.UpsertAsync(heroes);
            foreach (var g in Groups)
            {
                var (list, total) = await rig.Repository.SearchByLetterAsync(g, 0, 1000);
                Assert.Equal(list.Count, total);
                Assert.All(list, h => Assert.True(GroupOf(h) == g, $"#{h.Id} \"{h.Name}\" (norm \"{h.NameNorm}\") returned under '{g}', rule says '{GroupOf(h)}'"));
            }
        }, iter: 100, seed: "0Lt1Ga9Rx4Qm");

    // L2: a group's list, walked page by page at a random size, is exactly the heroes in that group, in search order.
    [Fact]
    public Task R2_1_Letter_L2_GroupList_IsExactlyItsHeroes_InSearchOrder() =>
        Gen.Select(Catalogue, PageSize).SampleAsync(async (heroes, size) =>
        {
            using var rig = new Rig();
            await rig.Repository.UpsertAsync(heroes);
            var order = await SearchOrder(rig.Service, "", heroes.Length);
            Assert.Equal(heroes.Length, order.Count);
            foreach (var g in Groups)
            {
                var expected = order.Where(h => GroupOf(h) == g).Select(h => h.Id).ToList();
                var pages = await LetterPages(rig.Service, g, size, heroes.Length);
                Assert.All(pages, p => Assert.Equal(expected.Count, p.Total));
                Assert.Equal(expected, pages.SelectMany(p => p.Heroes).Select(h => h.Id).ToList());
            }
        }, iter: 100, seed: "0Lt2Hb8Sy5Rn");

    // L3: the groups partition the catalogue: every hero appears under exactly one group, and no other id appears.
    [Fact]
    public Task R2_1_Letter_L3_Groups_PartitionTheCatalogue() =>
        Catalogue.SampleAsync(async heroes =>
        {
            using var rig = new Rig();
            await rig.Repository.UpsertAsync(heroes);
            var seen = new List<int>();
            foreach (var g in Groups)
                seen.AddRange((await rig.Repository.SearchByLetterAsync(g, 0, 1000)).Heroes.Select(h => h.Id));
            Assert.Equal(seen.Count, seen.Distinct().Count());
            Assert.Equal(heroes.Select(h => h.Id).Order(), seen.Order());
        }, iter: 100, seed: "0Lt3Jc7Tz6So");

    // L4: each count equals that group's list total and the rule's count; empty groups are absent; counts sum to the catalogue.
    [Fact]
    public Task R2_1_Letter_L4_Counts_EqualTotals_OmitEmpty_SumToCatalogue() =>
        Catalogue.SampleAsync(async heroes =>
        {
            using var rig = new Rig();
            await rig.Repository.UpsertAsync(heroes);
            var counts = await rig.Repository.LetterCountsAsync();
            var serviceCounts = await rig.Service.LetterCountsAsync();
            Assert.Equal(counts.OrderBy(kv => kv.Key), serviceCounts.OrderBy(kv => kv.Key));
            Assert.All(counts.Keys, k => Assert.Contains(k, Groups));
            foreach (var g in Groups)
            {
                var (_, total) = await rig.Repository.SearchByLetterAsync(g, 0, 1000);
                var byRule = heroes.Count(h => GroupOf(h) == g);
                Assert.Equal(byRule, total);
                if (byRule == 0) Assert.False(counts.ContainsKey(g), $"empty group '{g}' is in the counts");
                else Assert.Equal(byRule, counts[g]);
            }
            Assert.Equal(heroes.Length, counts.Values.Sum());
        }, iter: 100, seed: "0Lt4Kd6Ua7Tp");

    // L5: paging a group at any size 1..120 (100 often) covers it once, with no overlap or skip; the repository's
    // offset/limit windows agree with the service pages; NextPage follows the page's own PageSize.
    [Fact]
    public Task R2_1_Letter_L5_PagingAnySize_CoversEachGroupOnce() =>
        Gen.Select(Catalogue, PageSize).SampleAsync(async (heroes, size) =>
        {
            using var rig = new Rig();
            await rig.Repository.UpsertAsync(heroes);
            foreach (var g in Groups)
            {
                var all = (await rig.Repository.SearchByLetterAsync(g, 0, 1000)).Heroes.Select(h => h.Id).ToList();
                var pages = await LetterPages(rig.Service, g, size, heroes.Length);
                var ids = pages.SelectMany(p => p.Heroes).Select(h => h.Id).ToList();
                Assert.Equal(ids.Count, ids.Distinct().Count());
                Assert.Equal(all, ids);
                Assert.Equal(Math.Max(1, (all.Count + size - 1) / size), pages.Count);
                for (var i = 0; i < pages.Count; i++)
                {
                    var (window, total) = await rig.Repository.SearchByLetterAsync(g, i * size, size);
                    Assert.Equal(all.Count, total);
                    Assert.Equal(pages[i].Heroes.Select(h => h.Id), window.Select(h => h.Id));
                }
            }
        }, iter: 100, seed: "0Lt5Le5Vb8Uq");

    // L6: SearchAsync with an explicit page size returns the default search's order and totals at any size, and
    // the default (MCP) call still pages by 20 with PageSize 20.
    [Fact]
    public Task R2_1_Letter_L6_SearchWithPageSize_MatchesDefaultSearch() =>
        Gen.Select(Catalogue, Query, PageSize).SampleAsync(async (heroes, query, size) =>
        {
            using var rig = new Rig();
            await rig.Repository.UpsertAsync(heroes);
            var expected = (await SearchOrder(rig.Service, query, heroes.Length)).Select(h => h.Id).ToList();

            var first = await rig.Service.SearchAsync(query, 1);
            Assert.Equal(HeroService.PageSize, first.PageSize);
            Assert.True(first.Heroes.Count <= HeroService.PageSize);

            var seen = new List<int>();
            var page = await rig.Service.SearchAsync(query, 1, size);
            for (var guard = 0; ; guard++)
            {
                Assert.True(guard <= heroes.Length / size + 2, "SearchAsync(size) NextPage keeps going");
                Assert.Equal(size, page.PageSize);
                Assert.Equal(expected.Count, page.Total);
                Assert.True(page.Heroes.Count <= size);
                Assert.Equal((long)page.Page * size < page.Total ? page.Page + 1 : null, page.NextPage);
                seen.AddRange(page.Heroes.Select(h => h.Id));
                if (page.NextPage is not { } next) break;
                page = await rig.Service.SearchAsync(query, next, size);
            }
            Assert.Equal(expected, seen);
        }, iter: 100, seed: "0Lt6Mf4Wc9Vr");

    // ---- Named examples ----

    static async Task<Rig> RigWith(params string[] names)
    {
        var rig = new Rig();
        await rig.Repository.UpsertAsync(names.Select((n, i) => TestHeroes.Make(i + 1, n)).ToList());
        return rig;
    }

    [Theory]
    [InlineData("3-D Man", 'd')]   // digit first
    [InlineData("Éclair", 'e')]    // non-ASCII letter first: NormaliseName keeps 'é'
    [InlineData("-?!", 'a')]       // punctuation only: empty name_norm
    public async Task R2_1_Letter_NonAzFirst_IsInGroup0(string name, char notThisGroup)
    {
        using var rig = await RigWith(name, "Abe");
        var zero = await rig.Service.ListByLetterAsync('0', 1, HeroService.WebPageSize);
        Assert.Equal([1], zero.Heroes.Select(h => h.Id));
        Assert.Equal(1, zero.Total);
        Assert.DoesNotContain(1, (await rig.Service.ListByLetterAsync(notThisGroup, 1, HeroService.WebPageSize)).Heroes.Select(h => h.Id));
        Assert.Equal(1, (await rig.Service.LetterCountsAsync())['0']);
    }

    [Fact]
    public async Task R2_1_Letter_EmptyGroup_HasTotal0_NoRows_AndIsAbsentFromCounts()
    {
        using var rig = await RigWith("Abe Sapien", "Batman", "3-D Man");
        var q = await rig.Service.ListByLetterAsync('q', 1, HeroService.WebPageSize);
        Assert.Equal(0, q.Total);
        Assert.Empty(q.Heroes);
        Assert.Null(q.NextPage);
        Assert.False((await rig.Service.LetterCountsAsync()).ContainsKey('q'));
        var (heroes, total) = await rig.Repository.SearchByLetterAsync('q', 0, 100);
        Assert.Equal(0, total);
        Assert.Empty(heroes);
    }

    [Fact]
    public async Task R2_1_Letter_HeroPage_PageSize_IsTheSizePassed()
    {
        using var rig = await RigWith("Abe", "Abby", "Ant", "Batman");
        Assert.Equal(7, (await rig.Service.ListByLetterAsync('a', 1, 7)).PageSize);
        Assert.Equal(HeroService.WebPageSize, (await rig.Service.ListByLetterAsync('a', 1, HeroService.WebPageSize)).PageSize);
        Assert.Equal(HeroService.WebPageSize, (await rig.Service.SearchAsync("", 1, HeroService.WebPageSize)).PageSize);
        Assert.Equal(HeroService.PageSize, (await rig.Service.SearchAsync("", 1)).PageSize);

        var two = await rig.Service.ListByLetterAsync('a', 1, 2);   // 3 'a' heroes at 2 a page: NextPage uses the size passed
        Assert.Equal(2, two.Heroes.Count);
        Assert.Equal(2, two.NextPage);
    }
}

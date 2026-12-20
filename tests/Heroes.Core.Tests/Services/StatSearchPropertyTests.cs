using CsCheck;
using Heroes.Core.Mapping;
using Heroes.Core.Model;
using Heroes.Core.Services;
using Heroes.Core.Storage;

namespace Heroes.Core.Tests.Services;

/// <summary>
/// X-STAT properties (design step 9; test basis S1–S5): HeroService.SearchByStatAsync over generated catalogues
/// whose stats include nulls, 0, ties and values above 100, with a random min and both sort orders, walking every page.
/// </summary>
public class StatSearchPropertyTests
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

    // Small alphabet and short names, so names repeat and tie on name (and on case-insensitive name).
    static readonly Gen<string> Name = Gen.Char["abAB -"].Array[1, 5].Select(c => new string(c).Trim()).Where(s => s.Length > 0 && HeroMapper.NormaliseName(s).Length > 0);

    // Null often, a few tie-prone values (0, 50, 100, 120) often, and anything in 0..130 the rest of the time.
    static readonly Gen<int?> StatValue = Gen.Frequency(
        (3, Gen.Const((int?)null)),
        (4, Gen.Int[0, 3].Select(i => (int?)new[] { 0, 50, 100, 120 }[i])),
        (3, Gen.Int[0, 130].Select(i => (int?)i)));

    static readonly Gen<Powerstats> Stats =
        from a in StatValue
        from b in StatValue
        from c in StatValue
        from d in StatValue
        from e in StatValue
        from f in StatValue
        select new Powerstats(a, b, c, d, e, f);

    // Up to 60 heroes, so several pages of 20 are common.
    static readonly Gen<Hero[]> Catalogue = Gen.Select(Gen.Int[1, 400], Name, Stats).Array[0, 60]
        .Select(xs => xs.DistinctBy(x => x.Item1).Select(x => TestHeroes.Make(x.Item1, x.Item2, stats: x.Item3)).ToArray());

    static readonly Gen<string> Query = Gen.Frequency((2, Gen.Const("")), (3, Gen.Char["abAB -"].Array[1, 3].Select(c => new string(c))));

    static readonly Gen<string> StatName = Gen.Int[0, Powerstats.Names.Length - 1].Select(i => Powerstats.Names[i]);

    static readonly Gen<int?> Min = Gen.Frequency((1, Gen.Const((int?)null)), (3, Gen.Int[-5, 130].Select(i => (int?)i)));

    static readonly Gen<StatQuery> AnyStatQuery =
        from stat in StatName
        from min in Min
        from sortByStat in Gen.Bool
        select new StatQuery(stat, min, sortByStat);

    static readonly Gen<StatQuery> NoMinStatQuery =
        from stat in StatName
        from sortByStat in Gen.Bool
        select new StatQuery(stat, null, sortByStat);

    sealed record Case(Hero[] Heroes, string Query, StatQuery Stat);

    static readonly Gen<Case> Cases = from heroes in Catalogue from query in Query from stat in AnyStatQuery select new Case(heroes, query, stat);
    static readonly Gen<Case> NoMinCases = from heroes in Catalogue from query in Query from stat in NoMinStatQuery select new Case(heroes, query, stat);

    static IEnumerable<Hero> NameMatches(IEnumerable<Hero> heroes, string query)
    {
        var norm = HeroMapper.NormaliseName(query);
        return heroes.Where(h => h.NameNorm.Contains(norm, StringComparison.Ordinal));
    }

    static IOrderedEnumerable<Hero> ByName(IEnumerable<Hero> heroes) =>
        heroes.OrderBy(h => h.Name.ToLowerInvariant(), StringComparer.Ordinal).ThenBy(h => h.Name, StringComparer.Ordinal).ThenBy(h => h.Id);

    /// <summary>The spec's filtered, ordered set: stat known and at least min; stat desc then name then id, or name then id.</summary>
    static List<int> Expected(Case c)
    {
        var kept = NameMatches(c.Heroes, c.Query).Where(h => h.Stats[c.Stat.Stat] is { } v && (c.Stat.Min is not { } min || v >= min)).ToList();
        var ordered = c.Stat.SortByStat
            ? kept.OrderByDescending(h => h.Stats[c.Stat.Stat]!.Value)
                .ThenBy(h => h.Name.ToLowerInvariant(), StringComparer.Ordinal).ThenBy(h => h.Name, StringComparer.Ordinal).ThenBy(h => h.Id)
            : ByName(kept);
        return ordered.Select(h => h.Id).ToList();
    }

    /// <summary>Every page from 1, following NextPage, with a guard against a NextPage that never ends.</summary>
    static async Task<List<HeroPage>> AllPages(HeroService service, Case c)
    {
        var pages = new List<HeroPage>();
        var page = await service.SearchByStatAsync(c.Query, 1, c.Stat);
        while (true)
        {
            pages.Add(page);
            Assert.True(pages.Count <= c.Heroes.Length / HeroService.PageSize + 2, "NextPage keeps going past the last result");
            if (page.NextPage is not { } next) break;
            Assert.Equal(page.Page + 1, next);
            page = await service.SearchByStatAsync(c.Query, next, c.Stat);
        }
        return pages;
    }

    // S1: every result on every page has the stat known and at least min (inclusive).
    [Fact]
    public Task X_STAT_S1_EveryResult_HasTheStatKnown_AndAtLeastMin() =>
        Cases.SampleAsync(async c =>
        {
            using var rig = new Rig();
            await rig.Repository.UpsertAsync(c.Heroes);
            foreach (var page in await AllPages(rig.Service, c))
                Assert.All(page.Heroes, h =>
                {
                    var value = h.Stats[c.Stat.Stat];
                    Assert.NotNull(value);
                    if (c.Stat.Min is { } min) Assert.True(value >= min, $"#{h.Id} has {c.Stat.Stat} {value} < min {min}");
                });
        }, iter: 100, seed: "0Sa1Kq7Tz3Wm");

    // S2: excluded_unknown counts the query's name matches whose stat is null (whatever min is); total counts the
    // name matches with the stat known and at least min. Both hold on every page.
    [Fact]
    public Task X_STAT_S2_ExcludedUnknown_CountsNullStatMatches_Total_CountsKeptMatches() =>
        Cases.SampleAsync(async c =>
        {
            using var rig = new Rig();
            await rig.Repository.UpsertAsync(c.Heroes);
            var matches = NameMatches(c.Heroes, c.Query).ToList();
            var unknown = matches.Count(h => h.Stats[c.Stat.Stat] is null);
            var kept = matches.Count(h => h.Stats[c.Stat.Stat] is { } v && (c.Stat.Min is not { } min || v >= min));
            foreach (var page in await AllPages(rig.Service, c))
            {
                Assert.Equal(unknown, page.ExcludedUnknown);
                Assert.Equal(kept, page.Total);
            }
        }, iter: 100, seed: "0Sb2Lr8Ua4Xn");

    // S3: with sort by stat, results run stat descending, then name (case-insensitive, then ordinal), then id;
    // with sort by name, name then id. Checked pairwise across the concatenated pages.
    [Fact]
    public Task X_STAT_S3_Order_IsStatDesc_ThenName_ThenId_OrNameThenId() =>
        Cases.SampleAsync(async c =>
        {
            using var rig = new Rig();
            await rig.Repository.UpsertAsync(c.Heroes);
            var seen = (await AllPages(rig.Service, c)).SelectMany(p => p.Heroes).ToList();
            for (var i = 1; i < seen.Count; i++)
            {
                var (a, b) = (seen[i - 1], seen[i]);
                var byName = string.CompareOrdinal(a.Name.ToLowerInvariant(), b.Name.ToLowerInvariant()) is var ci && ci != 0 ? ci
                    : string.CompareOrdinal(a.Name, b.Name) is var co && co != 0 ? co
                    : a.Id.CompareTo(b.Id);
                var cmp = c.Stat.SortByStat && b.Stats[c.Stat.Stat]!.Value.CompareTo(a.Stats[c.Stat.Stat]!.Value) is var bySt && bySt != 0 ? bySt : byName;
                Assert.True(cmp < 0, $"#{a.Id} '{a.Name}' {a.Stats[c.Stat.Stat]} is listed before #{b.Id} '{b.Name}' {b.Stats[c.Stat.Stat]} (sortByStat={c.Stat.SortByStat})");
            }
        }, iter: 100, seed: "0Sc3Ms9Vb5Yo");

    // S4: pages neither overlap nor skip: the concatenation of every page is exactly the filtered, ordered set,
    // each page holds at most 20, and the page past the last one is empty.
    [Fact]
    public Task X_STAT_S4_Pages_ConcatenateToExactlyTheFilteredOrderedSet() =>
        Cases.SampleAsync(async c =>
        {
            using var rig = new Rig();
            await rig.Repository.UpsertAsync(c.Heroes);
            var pages = await AllPages(rig.Service, c);
            Assert.All(pages, p => Assert.True(p.Heroes.Count <= HeroService.PageSize));
            Assert.Equal(Expected(c), pages.SelectMany(p => p.Heroes).Select(h => h.Id).ToList());
            var after = await rig.Service.SearchByStatAsync(c.Query, pages[^1].Page + 1, c.Stat);
            Assert.Empty(after.Heroes);
        }, iter: 100, seed: "0Sd4Nt0Wc6Zp");

    // S5 (proposed): with no min, every name match is either kept or excluded as unknown, so total + excluded_unknown
    // equals the plain name search's total.
    [Fact]
    public Task X_STAT_S5_NoMin_TotalPlusExcluded_EqualsPlainSearchTotal() =>
        NoMinCases.SampleAsync(async c =>
        {
            using var rig = new Rig();
            await rig.Repository.UpsertAsync(c.Heroes);
            var plain = await rig.Service.SearchAsync(c.Query, 1);
            var byStat = await rig.Service.SearchByStatAsync(c.Query, 1, c.Stat);
            Assert.Equal(plain.Total, byStat.Total + byStat.ExcludedUnknown);
        }, iter: 100, seed: "0Se5Ou1Xd7Aq");
}

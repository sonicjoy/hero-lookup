using System.Text.Json;
using CsCheck;
using Heroes.Core.Api;
using Heroes.Core.Mapping;
using Heroes.Core.Model;
using Heroes.Core.Services;
using Heroes.Core.Storage;

namespace Heroes.Core.Tests.Services;

public class HeroServiceTests
{
    sealed class Rig : IDisposable
    {
        readonly TempDb db = new();
        public SqliteHeroRepository Repository { get; }
        public HeroService Service { get; }

        public Rig(int initialMaxKnownId = Kv.DefaultMaxKnownId)
        {
            var connections = new SqliteConnectionFactory(db.DbPath);
            SchemaInitializer.Initialize(connections);
            Repository = new SqliteHeroRepository(connections, new SweepStore(connections), initialMaxKnownId);
            Service = new HeroService(Repository);
        }

        public void Dispose() => db.Dispose();
    }

    // Small alphabet and short names, so names repeat and tie on name.
    static readonly Gen<string> Name = Gen.Char["abAB -"].Array[1, 5].Select(c => new string(c).Trim()).Where(s => s.Length > 0 && HeroMapper.NormaliseName(s).Length > 0);
    static readonly Gen<Hero[]> Catalogue = Gen.Select(Gen.Int[1, 400], Name).Array[0, 45]
        .Select(xs => xs.DistinctBy(x => x.Item1).Select(x => TestHeroes.Make(x.Item1, x.Item2)).ToArray());
    static readonly Gen<string> Query = Gen.Frequency((1, Gen.Const("")), (4, Gen.Char["abAB -"].Array[1, 3].Select(c => new string(c))));

    static IEnumerable<Hero> Ordered(IEnumerable<Hero> heroes) =>
        heroes.OrderBy(h => h.Name.ToLowerInvariant(), StringComparer.Ordinal).ThenBy(h => h.Name, StringComparer.Ordinal).ThenBy(h => h.Id);

    // Property: search ordering is total, pages neither overlap nor skip, and every match (and only a match) contains the normalised query.
    [Fact]
    public Task R2_1_Pages_CoverEveryMatch_InOrder_WithNoOverlapOrSkip() =>
        Gen.Select(Catalogue, Query).SampleAsync(async (heroes, query) =>
        {
            using var rig = new Rig();
            await rig.Repository.UpsertAsync(heroes);
            var norm = HeroMapper.NormaliseName(query);
            var expected = Ordered(heroes.Where(h => h.NameNorm.Contains(norm, StringComparison.Ordinal))).Select(h => h.Id).ToList();

            var seen = new List<int>();
            HeroPage page = await rig.Service.SearchAsync(query, 1);
            while (true)
            {
                Assert.Equal(expected.Count, page.Total);
                Assert.True(page.Heroes.Count <= HeroService.PageSize);
                seen.AddRange(page.Heroes.Select(h => h.Id));
                if (page.NextPage is not { } next) break;
                page = await rig.Service.SearchAsync(query, next);
            }
            Assert.Equal(expected, seen);
            Assert.All(seen, id => Assert.Contains(norm, heroes.Single(h => h.Id == id).NameNorm));
        }, iter: 150, seed: "0Gv7Tq1sXk2P");

    static async Task<Rig> RecordedRig()
    {
        var rig = new Rig();
        var heroes = RecordedFixtures.HeroesById().Values.Select(json =>
        {
            using var doc = JsonDocument.Parse(json);
            return HeroMapper.Map(doc.RootElement, 1_766_000_000_000)!;
        }).ToList();
        await rig.Repository.UpsertAsync(heroes);
        return rig;
    }

    [Fact]
    public async Task R2_1_Batman_ListsTerryBeforeBruce_ByName_ThenId()
    {
        using var rig = await RecordedRig();
        var page = await rig.Service.SearchAsync("batman", 1);
        Assert.Equal([69, 70], page.Heroes.Where(h => h.Name == "Batman").Select(h => h.Id));
        Assert.Equal("Terry McGinnis", page.Heroes.First(h => h.Name == "Batman").FullName);
    }

    [Fact]
    public async Task R2_1_SpaceAndHyphen_AreIgnored()
    {
        using var rig = await RecordedRig();
        var page = await rig.Service.SearchAsync("spider man", 1);
        Assert.Contains(page.Heroes, h => h.Name == "Spider-Man");
    }

    [Fact]
    public async Task R2_1_EmptyQuery_ListsEveryone_TwentyToAPage()
    {
        using var rig = await RecordedRig();
        var page = await rig.Service.SearchAsync("  ", 1);
        Assert.Equal(732, page.Total);
        Assert.Equal(20, page.Heroes.Count);
        Assert.Equal(2, page.NextPage);
        var last = await rig.Service.SearchAsync(null, 37);
        Assert.Equal(12, last.Heroes.Count);
        Assert.Null(last.NextPage);
    }

    [Fact]
    public async Task R2_1_QueryLongerThan50_IsCapped()
    {
        using var rig = await RecordedRig();
        var page = await rig.Service.SearchAsync("bat" + new string('x', 60), 1);
        Assert.Equal(0, page.Total);
        var capped = await rig.Service.SearchAsync(new string('a', 51), 1);
        Assert.Equal(0, capped.Total);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public async Task R2_1_PageBelowOne_IsPageOne(int page)
    {
        using var rig = await RecordedRig();
        Assert.Equal(1, (await rig.Service.SearchAsync("a", page)).Page);
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(214748365)]   // (page - 1) * 20 overflows int here
    public async Task R2_1_AHugePage_IsEmpty_NotPageOne(int page)
    {
        using var rig = await RecordedRig();
        var result = await rig.Service.SearchAsync("", page);
        Assert.Empty(result.Heroes);
        Assert.Equal(732, result.Total);
        Assert.Null(result.NextPage);
    }

    [Fact]
    public async Task R1_4_Status_UsesTheConfiguredInitialMaxKnownId()
    {
        using var rig = new Rig(initialMaxKnownId: 30);
        Assert.Equal(30, (await rig.Service.SearchAsync("", 1)).Status.MaxKnownId);
    }

    [Fact]
    public async Task R1_4_Get_ReturnsFoundAndNotFound()
    {
        using var rig = await RecordedRig();
        var lookup = await rig.Service.GetAsync([346, 149, 999]);
        Assert.Equal([346, 149], lookup.Heroes.Select(h => h.Id));
        Assert.Equal([999], lookup.NotFound);
    }

    [Fact]
    public async Task XDUP_SameFullName_ListsTheOtherRecords()
    {
        using var rig = await RecordedRig();
        var ironMan = (await rig.Service.GetAsync([346])).Heroes[0];
        Assert.Equal([732], (await rig.Service.SameFullNameAsync(ironMan)).Select(h => h.Id));
        var antMan = (await rig.Service.GetAsync([30])).Heroes[0];
        Assert.Equal([282, 292, 726], (await rig.Service.SameFullNameAsync(antMan)).Select(h => h.Id));
        var batman = (await rig.Service.GetAsync([69])).Heroes[0];
        Assert.Empty(await rig.Service.SameFullNameAsync(batman));
    }

    [Fact]
    public async Task XDUP_UnknownFullName_IsNeverLinked()
    {
        using var rig = new Rig();
        await rig.Repository.UpsertAsync([TestHeroes.Make(1, "A", null), TestHeroes.Make(2, "B", null)]);
        var a = (await rig.Service.GetAsync([1])).Heroes[0];
        Assert.Empty(await rig.Service.SameFullNameAsync(a));
    }

    [Fact]
    public async Task R1_4_Upsert_UpdatesInPlace_AndKeepsEveryField()
    {
        using var rig = new Rig();
        var first = TestHeroes.Make(5, "Old", "Some One", fetchedAtMs: 1000, stats: new Powerstats(null, 0, 110, 1, 2, 3));
        await rig.Repository.UpsertAsync([first]);
        Assert.Equal(first, (await rig.Service.GetAsync([5])).Heroes[0]);
        var second = TestHeroes.Make(5, "New", "Some One", fetchedAtMs: 2000);
        await rig.Repository.UpsertAsync([second]);
        Assert.Equal(second, (await rig.Service.GetAsync([5])).Heroes[0]);
    }

    [Fact]
    public async Task R1_1_Upsert_DeletesTheAbsentRow()
    {
        using var db = new TempDb();
        var connections = new SqliteConnectionFactory(db.DbPath);
        SchemaInitializer.Initialize(connections);
        using (var c = connections.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "INSERT INTO absent_ids(id, kind, checked_at) VALUES (5, 'failed', 1);";
            cmd.ExecuteNonQuery();
        }
        await new SqliteHeroRepository(connections, new SweepStore(connections), Kv.DefaultMaxKnownId).UpsertAsync([TestHeroes.Make(5, "X")]);
        using var c2 = connections.Open();
        using var count = c2.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM absent_ids;";
        Assert.Equal(0L, count.ExecuteScalar());
    }

    [Fact]
    public async Task R1_4_Status_OnAFreshDatabase_IsLoading()
    {
        using var rig = new Rig();
        var status = (await rig.Service.SearchAsync("a", 1)).Status;
        Assert.Equal(("ok", false, 0, 0, Kv.DefaultMaxKnownId), (status.Updates, status.Complete, status.HeroesCached, status.IdsChecked, status.MaxKnownId));
    }

    [Fact]
    public void R1_5_Paused_OnlyWhilePausedUntilIsInTheFuture()
    {
        var now = DateTimeOffset.UnixEpoch.AddDays(20000);
        var paused = new CatalogueStatus("paused", now.AddMinutes(1), 0, 0, 732, true, 0, null, null, null);
        Assert.Equal("paused", paused.UpdatesAt(now));
        Assert.Equal("ok", paused.UpdatesAt(now.AddMinutes(1)));
        Assert.Equal("denied", (paused with { Updates = "denied" }).UpdatesAt(now));
    }
}

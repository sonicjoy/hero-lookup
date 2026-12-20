using CsCheck;
using Heroes.Core.Api;
using Heroes.Core.Model;
using Heroes.Core.Services;
using Heroes.Core.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Heroes.Core.Tests.Services;

public class CatalogueSweepTests
{
    const int InitialMax = 30;
    static readonly DateTimeOffset T0 = new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);
    static readonly string[] Letters = RecordedFixtures.Letters;

    /// <summary>A fake superheroapi.com: a catalogue of id → name, with ids and letters that always fail, and optional refusals.</summary>
    sealed class FakeApi(FakeTimeProvider clock) : IHeroApiClient
    {
        public Dictionary<int, string> Catalogue { get; set; } = [];
        public HashSet<int> FailingIds { get; } = [];
        public HashSet<string> FailingLetters { get; } = [];
        public HashSet<int> EmptyIds { get; } = [];
        public HashSet<int> NotFoundIds { get; } = [];
        public Dictionary<int, int> WrongIdAnswers { get; } = [];
        public ApiResult? Override { get; set; }
        public List<string> Calls { get; } = [];
        /// <summary>Simulates the process dying right after this call reaches the API, before anything is stored.</summary>
        public int? CrashAtCall { get; set; }

        void Record(string call)
        {
            Calls.Add(call);
            if (Calls.Count == CrashAtCall) { CrashAtCall = null; throw new Crash(); }
        }

        public Task<ApiResult> SearchAsync(string letter, CancellationToken ct = default)
        {
            Record("search:" + letter);
            if (Override is { } o) return Task.FromResult(o);
            if (FailingLetters.Contains(letter)) return Task.FromResult<ApiResult>(new ApiResult.Failed("http_503"));
            var found = Catalogue.Where(kv => kv.Value.ToLowerInvariant().Contains(letter)).Select(kv => Hero(kv.Key, kv.Value)).ToList();
            return Task.FromResult<ApiResult>(found.Count == 0 ? new ApiResult.NotFound() : new ApiResult.Found(found, 0));
        }

        public Task<ApiResult> GetAsync(int id, CancellationToken ct = default)
        {
            Record("id:" + id);
            if (Override is { } o) return Task.FromResult(o);
            if (FailingIds.Contains(id)) return Task.FromResult<ApiResult>(new ApiResult.Failed("timeout"));
            if (EmptyIds.Contains(id)) return Task.FromResult<ApiResult>(new ApiResult.Found([], 1));
            if (NotFoundIds.Contains(id)) return Task.FromResult<ApiResult>(new ApiResult.NotFound());
            if (WrongIdAnswers.TryGetValue(id, out var other)) return Task.FromResult<ApiResult>(new ApiResult.Found([Hero(other, Catalogue[other])], 0));
            return Task.FromResult<ApiResult>(Catalogue.TryGetValue(id, out var name) ? new ApiResult.Found([Hero(id, name)], 0) : new ApiResult.Invalid());
        }

        Hero Hero(int id, string name) => TestHeroes.Make(id, name, fetchedAtMs: clock.GetUtcNow().ToUnixTimeMilliseconds());
    }

    sealed class Crash : Exception;

    /// <summary>The real repository, which can die just before its Nth upsert, or right after it commits (before the sweep's kv write).</summary>
    sealed class CrashingRepository(IHeroRepository inner) : IHeroRepository
    {
        public int Upserts { get; private set; }
        public int? CrashAtUpsert { get; set; }
        public bool CrashBeforeCommit { get; set; }

        public async Task UpsertAsync(IReadOnlyCollection<Hero> heroes, CancellationToken ct = default)
        {
            var crash = ++Upserts == CrashAtUpsert;
            if (crash) CrashAtUpsert = null;
            if (crash && CrashBeforeCommit) throw new Crash();
            await inner.UpsertAsync(heroes, ct);
            if (crash) throw new Crash();
        }

        public Task<(IReadOnlyList<Hero> Heroes, int Total)> SearchAsync(string q, int offset, int limit, CancellationToken ct = default) => inner.SearchAsync(q, offset, limit, ct);
        public Task<IReadOnlyList<Hero>> GetByIdsAsync(IReadOnlyCollection<int> ids, CancellationToken ct = default) => inner.GetByIdsAsync(ids, ct);
        public Task<(IReadOnlyList<Hero> Heroes, int Total)> SearchByLetterAsync(char group, int offset, int limit, CancellationToken ct = default) => inner.SearchByLetterAsync(group, offset, limit, ct);
        public Task<IReadOnlyDictionary<char, int>> LetterCountsAsync(CancellationToken ct = default) => inner.LetterCountsAsync(ct);
        public Task<(IReadOnlyList<Hero> Heroes, int Total, int ExcludedUnknown)> SearchByStatAsync(string q, string stat, int? min, bool sortByStat, int offset, int limit, CancellationToken ct = default) => inner.SearchByStatAsync(q, stat, min, sortByStat, offset, limit, ct);
        public Task<IReadOnlyList<Hero>> GetAllAsync(CancellationToken ct = default) => inner.GetAllAsync(ct);
        public Task<IReadOnlyList<Hero>> GetByFullNameKeyAsync(string key, CancellationToken ct = default) => inner.GetByFullNameKeyAsync(key, ct);
        public Task<CatalogueStatus> GetStatusAsync(CancellationToken ct = default) => inner.GetStatusAsync(ct);
    }

    sealed class Rig : IDisposable
    {
        readonly TempDb db = new();
        public FakeTimeProvider Clock { get; } = new(T0);
        public FakeApi Api { get; }
        public SqliteConnectionFactory Connections { get; }
        public CrashingRepository Heroes { get; }
        public SweepStore Store { get; }
        public SweepOptions Options { get; } = new() { InitialMaxKnownId = InitialMax };

        public Rig()
        {
            Connections = new SqliteConnectionFactory(db.DbPath);
            SchemaInitializer.Initialize(Connections);
            Api = new FakeApi(Clock);
            Store = new SweepStore(Connections);
            Heroes = new CrashingRepository(new SqliteHeroRepository(Connections, Store, InitialMax));
        }

        /// <summary>A new instance each time: the sweep keeps no state in memory, so this is also a restart.</summary>
        public CatalogueSweep Sweep() => new(Api, Heroes, Store, Options, NullLogger<CatalogueSweep>.Instance);

        /// <summary>Drives the sweep as the worker would, until Done or Stopped. Returns the steps taken.</summary>
        public async Task<List<SweepStep>> RunUntilIdle(int maxSteps = 5000)
        {
            var steps = new List<SweepStep>();
            for (var i = 0; i < maxSteps; i++)
            {
                var step = await Sweep().RunOnceAsync(Clock.GetUtcNow());
                steps.Add(step);
                switch (step)
                {
                    case SweepStep.Called: Clock.Advance(TimeSpan.FromSeconds(10)); break;
                    case SweepStep.Waiting w: Clock.SetUtcNow(w.Until > Clock.GetUtcNow() ? w.Until : Clock.GetUtcNow().AddSeconds(1)); break;
                    default: return steps;
                }
            }
            throw new Xunit.Sdk.XunitException("The sweep did not finish within the step bound.");
        }

        /// <summary>Runs until the armed crash fires (or the sweep idles), then disarms both crash points: the next call is a restart.</summary>
        public async Task RunUntilCrash()
        {
            try { await RunUntilIdle(); }
            catch (Crash) { }
            Api.CrashAtCall = null;
            Heroes.CrashAtUpsert = null;
        }

        public async Task<int> RunSteps(int count)
        {
            var taken = 0;
            for (; taken < count; taken++)
            {
                var step = await Sweep().RunOnceAsync(Clock.GetUtcNow());
                if (step is SweepStep.Done or SweepStep.Stopped) break;
                if (step is SweepStep.Waiting w) Clock.SetUtcNow(w.Until > Clock.GetUtcNow() ? w.Until : Clock.GetUtcNow().AddSeconds(1));
                else Clock.Advance(TimeSpan.FromSeconds(10));
            }
            return taken;
        }

        public void MakeStale() => Clock.Advance(Options.Ttl + TimeSpan.FromMinutes(1));

        public Dictionary<int, string> StoredHeroes() => Query("SELECT id, name FROM heroes;").ToDictionary(r => int.Parse(r[0]), r => r[1]);
        public Dictionary<int, string> Absent() => Query("SELECT id, kind FROM absent_ids;").ToDictionary(r => int.Parse(r[0]), r => r[1]);
        public string? Kv(string key) => Query($"SELECT value FROM kv WHERE key = '{key}';").Select(r => r[0]).SingleOrDefault();

        List<string[]> Query(string sql)
        {
            using var c = Connections.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = sql;
            using var r = cmd.ExecuteReader();
            var rows = new List<string[]>();
            while (r.Read()) rows.Add([.. Enumerable.Range(0, r.FieldCount).Select(i => Convert.ToString(r.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)!)]);
            return rows;
        }

        public void Dispose() => db.Dispose();
    }

    // Names from letters in and out of the 8 search letters, so some names match no letter search.
    static readonly Gen<string> Name = Gen.Char["aoeiusq-xyzbtn"].Array[1, 6].Select(c => new string(c));
    static readonly Gen<Dictionary<int, string>> CatalogueInRange =
        Gen.Select(Gen.Int[1, InitialMax], Name).Array[0, 25].Select(xs => xs.DistinctBy(x => x.Item1).ToDictionary(x => x.Item1, x => x.Item2));

    // Property: against a fake API, every valid id ends in heroes and every other id in absent_ids.
    [Fact]
    public Task R1_1_ColdStart_EveryIdEndsInHeroesOrAbsent() =>
        CatalogueInRange.SampleAsync(async catalogue =>
        {
            using var rig = new Rig();
            rig.Api.Catalogue = catalogue;
            var steps = await rig.RunUntilIdle();
            Assert.IsType<SweepStep.Done>(steps[^1]);
            Assert.Equal(catalogue, rig.StoredHeroes());
            var absent = rig.Absent();
            for (var id = 1; id <= InitialMax; id++)
                Assert.True(catalogue.ContainsKey(id) ^ absent.ContainsKey(id), $"id {id}");
            Assert.All(absent.Values, kind => Assert.Equal("invalid", kind));
            Assert.Equal("1", rig.Kv(Model.Kv.CatalogueComplete));
        }, iter: 40, seed: "0Hq1sE3kVb7Z");

    // Property: with ids and letters that always fail, every cycle reaches Finish, and no id, probe
    // or letter is called twice in a cycle.
    [Fact]
    public Task R1_1_FailingIdsAndLetters_EveryCycleFinishes_WithNoCallRepeated() =>
        Gen.Select(CatalogueInRange, Gen.Int[1, InitialMax + 5].Array[0, 6], Gen.OneOf(Letters).Array[0, 3], Gen.Int[1, 3]).SampleAsync(async (catalogue, failingIds, failingLetters, cycles) =>
        {
            using var rig = new Rig();
            rig.Api.Catalogue = catalogue;
            rig.Api.FailingIds.UnionWith(failingIds);
            rig.Api.FailingLetters.UnionWith(failingLetters);
            for (var cycle = 0; cycle < cycles; cycle++)
            {
                rig.Api.Calls.Clear();
                Assert.IsType<SweepStep.Done>((await rig.RunUntilIdle())[^1]);
                var calls = rig.Api.Calls.GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count());
                Assert.All(calls, c => Assert.Equal(1, c.Value));
                // A failing id that gap-fill called is recorded as failed (a letter search may have stored it instead).
                foreach (var id in failingIds.Where(i => i <= InitialMax && calls.ContainsKey("id:" + i)))
                    Assert.Equal("failed", rig.Absent()[id]);
                rig.MakeStale();
            }
        }, iter: 30, seed: "0WZ2mPq7cX4d");

    // Property: after any change in the fake API between cycles, the next cycle makes heroes match it exactly.
    [Fact]
    public Task R1_1_ApiChanges_NextCycleMatchesTheApiExactly()
    {
        var change = Gen.Select(CatalogueInRange, Name.Array[0, 3], Gen.Int[1, 5].Array[0, 3], Gen.Int[0, 4], Name.Array[3]);
        return change.SampleAsync(async (catalogue, renames, aboveGaps, removals, aboveNames) =>
        {
            using var rig = new Rig();
            rig.Api.Catalogue = new(catalogue);
            Assert.IsType<SweepStep.Done>((await rig.RunUntilIdle())[^1]);

            var next = new Dictionary<int, string>(catalogue);
            foreach (var (id, name) in next.Keys.Take(renames.Length).Zip(renames).ToList()) next[id] = name;
            foreach (var id in next.Keys.Skip(renames.Length).Take(removals).ToList()) next.Remove(id);
            for (var id = 1; id <= InitialMax && next.Count < catalogue.Count + 2; id++)
                if (!next.ContainsKey(id) && !catalogue.ContainsKey(id)) next[id] = "xyz" + id;
            var top = Math.Max(InitialMax, catalogue.Keys.DefaultIfEmpty(0).Max());
            foreach (var (gap, name) in aboveGaps.Zip(aboveNames)) next[top += gap] = name;
            rig.Api.Catalogue = next;

            rig.MakeStale();
            Assert.IsType<SweepStep.Done>((await rig.RunUntilIdle())[^1]);
            Assert.Equal(next, rig.StoredHeroes());
        }, iter: 60, seed: "0mVt8Rz1QpK3");
    }

    // Property: with no change in the fake API, a cycle costs 8 letter calls plus 5 probes, and the probes write no row.
    [Fact]
    public Task R1_1_UnchangedApi_ACycleCostsEightLettersAndFiveProbes() =>
        CatalogueInRange.SampleAsync(async partial =>
        {
            using var rig = new Rig();
            // Every id in range exists and has an "a" in its name, so the letters return them all.
            rig.Api.Catalogue = Enumerable.Range(1, InitialMax).ToDictionary(id => id, id => partial.GetValueOrDefault(id, "x") + "a");
            await rig.RunUntilIdle();
            rig.MakeStale();
            rig.Api.Calls.Clear();
            var absentBefore = rig.Absent().Count;
            await rig.RunUntilIdle();
            Assert.Equal(8, rig.Api.Calls.Count(c => c.StartsWith("search:")));
            Assert.Equal(Enumerable.Range(InitialMax + 1, 5).Select(i => "id:" + i), rig.Api.Calls.Where(c => c.StartsWith("id:")));
            Assert.Equal(absentBefore, rig.Absent().Count);
        }, iter: 10, seed: "0bQ4nTz8Lw2C");

    [Fact]
    public async Task R1_1_CompleteFreshCatalogue_MakesZeroCalls()
    {
        using var rig = new Rig();
        rig.Api.Catalogue = new() { [1] = "Abe" };
        await rig.RunUntilIdle();
        rig.Api.Calls.Clear();
        rig.Clock.Advance(TimeSpan.FromDays(6));
        Assert.IsType<SweepStep.Done>(await rig.Sweep().RunOnceAsync(rig.Clock.GetUtcNow()));
        Assert.Empty(rig.Api.Calls);
    }

    // Property: a refusal sets paused_until = retryAfter and leaves pause_ms alone.
    [Fact]
    public Task R1_2_Refusal_SetsPausedUntilToRetryAfter() =>
        Gen.Select(Gen.Int[0, 20], Gen.Long[1, 86_400_000], Gen.Bool).SampleAsync(async (stepsFirst, retryMs, day) =>
        {
            using var rig = new Rig();
            rig.Api.Catalogue = new() { [1] = "Abe", [2] = "Zyx" };
            await rig.RunSteps(stepsFirst);
            if (rig.Kv(Model.Kv.CatalogueComplete) == "1") rig.MakeStale();
            var pauseBefore = rig.Kv(Model.Kv.PauseMs);
            var retryAfter = rig.Clock.GetUtcNow().AddMilliseconds(retryMs);
            rig.Api.Override = new ApiResult.Refused(day ? "day" : "minute", retryAfter);

            var step = await rig.Sweep().RunOnceAsync(rig.Clock.GetUtcNow());

            Assert.Equal(new SweepStep.Waiting(retryAfter), step);
            Assert.Equal("paused", rig.Kv(Model.Kv.Updates));
            Assert.Equal(retryAfter.ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture), rig.Kv(Model.Kv.PausedUntil));
            Assert.Equal(pauseBefore, rig.Kv(Model.Kv.PauseMs));
        }, iter: 40, seed: "0Rf5yN2xGh8J");

    // S3: the process dies at each injected point of a run in turn (right after each API call, just before each upsert,
    // or after each upsert but before the kv write; not between gap-fill's MarkAbsent and its kv write, which is benign); after a restart the sweep reaches Finish with the same heroes and absent_ids
    // as an uninterrupted run, and each crash costs at most one repeated call.
    [Fact]
    public Task R1_1_S3_ACrashAtEveryPoint_ThenRestart_SameResult_AtMostOneExtraCall() =>
        Gen.Select(CatalogueInRange, Gen.Int[1, InitialMax].Array[0, 3]).SampleAsync(CrashAtEveryPoint, iter: 10, seed: "0Pz6cK1vYt3N");

    // Pinned: the case the round-1 fix review found when the kv write came before the upsert (hero 19 lost).
    [Fact]
    public Task R1_1_S3_CrashCase_FromFixReview() => CrashAtEveryPoint(new() { [19] = "txez", [10] = "x", [24] = "ez", [3] = "q" }, [19]);

    static async Task CrashAtEveryPoint(Dictionary<int, string> catalogue, int[] failing)
    {
        using var reference = new Rig();
        reference.Api.Catalogue = catalogue;
        reference.Api.FailingIds.UnionWith(failing);
        await reference.RunUntilIdle();
        var referenceCalls = reference.Api.Calls.Count;
        var crashes = Enumerable.Range(1, referenceCalls).Select(k => (Call: (int?)k, Upsert: (int?)null, BeforeCommit: false))
            .Concat(Enumerable.Range(1, reference.Heroes.Upserts).SelectMany(k => new[] { (Call: (int?)null, Upsert: (int?)k, BeforeCommit: true), (Call: (int?)null, Upsert: (int?)k, BeforeCommit: false) }));

        foreach (var crash in crashes)
        {
            using var rig = new Rig();
            rig.Api.Catalogue = catalogue;
            rig.Api.FailingIds.UnionWith(failing);
            (rig.Api.CrashAtCall, rig.Heroes.CrashAtUpsert, rig.Heroes.CrashBeforeCommit) = crash;

            await rig.RunUntilCrash();
            Assert.IsType<SweepStep.Done>((await rig.RunUntilIdle())[^1]);

            Assert.Equal(reference.StoredHeroes(), rig.StoredHeroes());
            Assert.Equal(reference.Absent(), rig.Absent());
            Assert.Equal("1", rig.Kv(Model.Kv.CatalogueComplete));
            Assert.InRange(rig.Api.Calls.Count, referenceCalls, referenceCalls + 1);
        }
    }

    [Fact]
    public async Task R1_1_AnIdAnsweredWithAnotherId_IsCalledOnce_AndMarkedFailed()
    {
        using var rig = new Rig();
        rig.Api.Catalogue = new() { [5] = "Xyz", [9] = "Abe" };
        rig.Api.WrongIdAnswers[5] = 9;
        Assert.IsType<SweepStep.Done>((await rig.RunUntilIdle())[^1]);
        Assert.Equal(1, rig.Api.Calls.Count(c => c == "id:5"));
        Assert.Equal("failed", rig.Absent()[5]);
    }

    [Fact]
    public async Task R1_1_AnIdWhoseRecordTheMapperSkipped_OrNotFound_WritesAFailedRow_AndKeepsTheOldHero()
    {
        using var rig = new Rig();
        rig.Api.Catalogue = new() { [5] = "Xyz", [6] = "Zzz" };
        await rig.RunUntilIdle();
        rig.Api.EmptyIds.Add(5);
        rig.Api.NotFoundIds.Add(6);
        rig.MakeStale();
        Assert.IsType<SweepStep.Done>((await rig.RunUntilIdle())[^1]);
        Assert.Equal(("failed", "failed"), (rig.Absent()[5], rig.Absent()[6]));
        Assert.Equal(["Xyz", "Zzz"], rig.StoredHeroes().OrderBy(h => h.Key).Select(h => h.Value));
    }

    [Fact]
    public async Task R1_1_AHugeIdFromTheApi_DoesNotStallGapFill()
    {
        using var rig = new Rig();
        rig.Api.Catalogue = new() { [1] = "Abe", [int.MaxValue - 1] = "Bob" };
        for (var i = 0; i < Letters.Length + 3; i++)
        {
            var step = Task.Run(() => rig.Sweep().RunOnceAsync(rig.Clock.GetUtcNow()));
            Assert.True(step == await Task.WhenAny(step, Task.Delay(TimeSpan.FromSeconds(10))), $"step {i} took over 10 s");
            if (await step is SweepStep.Waiting w) rig.Clock.SetUtcNow(w.Until); else rig.Clock.Advance(TimeSpan.FromSeconds(10));
        }
        Assert.Equal(["id:2", "id:3", "id:4"], rig.Api.Calls.Where(c => c.StartsWith("id:")));
    }

    [Theory]
    [InlineData(732, 0, 733)]
    [InlineData(int.MaxValue - 3, 1, int.MaxValue - 1)]
    [InlineData(int.MaxValue - 3, 2, int.MaxValue)]
    [InlineData(int.MaxValue - 3, 3, null)]
    [InlineData(int.MaxValue, 0, null)]
    public void R1_1_ProbeTarget_NeverOverflows(int maxKnownId, int probesDone, int? expected) =>
        Assert.Equal(expected, CatalogueSweep.ProbeTarget(maxKnownId, probesDone));

    [Fact]
    public async Task R1_6_Denied_StopsTheSweep_AndStaysStopped()
    {
        using var rig = new Rig();
        rig.Api.Override = new ApiResult.Denied();
        Assert.IsType<SweepStep.Stopped>(await rig.Sweep().RunOnceAsync(rig.Clock.GetUtcNow()));
        Assert.Equal("denied", rig.Kv(Model.Kv.Updates));
        rig.Api.Calls.Clear();
        rig.Clock.Advance(TimeSpan.FromSeconds(120));
        Assert.IsType<SweepStep.Stopped>(await rig.Sweep().RunOnceAsync(rig.Clock.GetUtcNow()));
        Assert.Empty(rig.Api.Calls);

        rig.Store.ResetDenied();
        rig.Api.Override = null;
        Assert.IsType<SweepStep.Called>(await rig.Sweep().RunOnceAsync(rig.Clock.GetUtcNow()));
    }

    [Fact]
    public async Task R1_5_Failures_DoubleThePause_UpToThirtyMinutes_AndASuccessResetsIt()
    {
        using var rig = new Rig();
        rig.Api.Override = new ApiResult.Failed("http_503");
        var pauses = new List<long>();
        for (var i = 0; i < 8; i++)
        {
            var step = Assert.IsType<SweepStep.Waiting>(await rig.Sweep().RunOnceAsync(rig.Clock.GetUtcNow()));
            pauses.Add((long)(step.Until - rig.Clock.GetUtcNow()).TotalMinutes);
            rig.Clock.SetUtcNow(step.Until);
        }
        Assert.Equal([1, 2, 4, 8, 16, 30, 30, 30], pauses);
        Assert.Equal("http_503", rig.Kv(Model.Kv.LastFailureKind));
        rig.Api.Override = null;
        await rig.Sweep().RunOnceAsync(rig.Clock.GetUtcNow());
        Assert.Equal("0", rig.Kv(Model.Kv.PauseMs));
        Assert.Equal("ok", rig.Kv(Model.Kv.Updates));
    }

    [Fact]
    public async Task R1_1_AHeroWhoseIdTurnsInvalid_IsRemoved()
    {
        using var rig = new Rig();
        rig.Api.Catalogue = new() { [3] = "Abe", [4] = "Bob" };
        await rig.RunUntilIdle();
        rig.Api.Catalogue = new() { [4] = "Bob" };
        rig.MakeStale();
        await rig.RunUntilIdle();
        Assert.Equal([4], rig.StoredHeroes().Keys);
        Assert.Equal("invalid", rig.Absent()[3]);
    }

    [Fact]
    public async Task R1_1_AFailedRefetch_KeepsTheOldHero()
    {
        using var rig = new Rig();
        rig.Api.Catalogue = new() { [5] = "Xyz" };
        await rig.RunUntilIdle();
        rig.Api.FailingIds.Add(5);
        rig.MakeStale();
        await rig.RunUntilIdle();
        Assert.Equal("Xyz", rig.StoredHeroes()[5]);
        Assert.Equal("failed", rig.Absent()[5]);
    }

    // Property (author decision (a), docs/decisions.md): ids far above the range in API answers are stored but never
    // widen it, so a cycle still costs 8 letters, the in-range gap-fill and 5 probes, and max_known_id is unchanged.
    [Fact]
    public Task R1_1_FarIdsInAnswers_AreStored_ButDoNotWidenTheRange() =>
        Gen.Select(CatalogueInRange, Gen.Select(Gen.Int[InitialMax + CatalogueSweep.SearchWindow + 1, int.MaxValue - 1], Name).Array[1, 3])
        .SampleAsync(async (catalogue, far) =>
        {
            using var rig = new Rig();
            rig.Api.Catalogue = new(catalogue);
            foreach (var (id, name) in far) rig.Api.Catalogue[id] = name;
            var steps = await rig.RunUntilIdle(maxSteps: 200);
            Assert.IsType<SweepStep.Done>(steps[^1]);
            Assert.Equal(InitialMax, rig.Store.Read(InitialMax).MaxKnownId);
            Assert.True(rig.Api.Calls.Count <= Letters.Length + InitialMax + CatalogueSweep.ProbeWindow, $"{rig.Api.Calls.Count} calls");
            foreach (var (id, name) in far.DistinctBy(f => f.Item1).Where(f => Letters.Any(l => f.Item2.Contains(l))))
                Assert.Equal(rig.Api.Catalogue[id], rig.StoredHeroes()[id]);
        }, iter: 40, seed: "0Fr4Id9Wd2Nq");

    // Property: a probe that hits after misses leaves invalid rows for the probe ids it skipped, so gap-fill does not
    // call them again in the same cycle, and the range moves to the hit.
    [Fact]
    public Task R1_1_AProbeHitAfterMisses_IsNotFollowedByRepeatCalls() =>
        Gen.Select(CatalogueInRange, Gen.Int[2, CatalogueSweep.ProbeWindow], Gen.Bool).SampleAsync(async (catalogue, k, failSkipped) =>
        {
            using var rig = new Rig();
            rig.Api.Catalogue = new(catalogue) { [InitialMax + k] = "xyz" };   // no search letter: only the probe finds it
            if (failSkipped) rig.Api.FailingIds.Add(InitialMax + 1);
            Assert.IsType<SweepStep.Done>((await rig.RunUntilIdle())[^1]);
            Assert.All(rig.Api.Calls.GroupBy(c => c), g => Assert.Single(g));
            Assert.Equal(InitialMax + k, rig.Store.Read(InitialMax).MaxKnownId);
            for (var id = InitialMax + 1; id < InitialMax + k; id++) Assert.Equal("invalid", rig.Absent()[id]);
        }, iter: 30, seed: "0Pb7Hm3Sk1Xr");

    [Theory]
    [InlineData(CatalogueSweep.SearchWindow, true)]
    [InlineData(CatalogueSweep.SearchWindow + 1, false)]
    public async Task R1_1_ASearchHit_WidensTheRange_OnlyWithinTheWindow(int above, bool widens)
    {
        using var rig = new Rig();
        rig.Api.Catalogue = new() { [1] = "Abe", [InitialMax + above] = "Ann" };
        Assert.IsType<SweepStep.Done>((await rig.RunUntilIdle())[^1]);
        Assert.Equal(widens ? InitialMax + above : InitialMax, rig.Store.Read(InitialMax).MaxKnownId);
        Assert.Equal("Ann", rig.StoredHeroes()[InitialMax + above]);
    }

    [Fact]
    public async Task R1_1_AnIdAnsweredWithAFarId_DoesNotWidenTheRange()
    {
        using var rig = new Rig();
        rig.Api.Catalogue = new() { [1] = "Abe", [int.MaxValue - 1] = "Zzz" };
        rig.Api.WrongIdAnswers[5] = int.MaxValue - 1;
        Assert.IsType<SweepStep.Done>((await rig.RunUntilIdle(maxSteps: 200))[^1]);
        Assert.Equal(InitialMax, rig.Store.Read(InitialMax).MaxKnownId);
    }

    [Fact]
    public async Task R1_1_AProbeAnsweredWithAnotherId_DoesNotWidenTheRange()
    {
        using var rig = new Rig();
        rig.Api.Catalogue = new() { [1] = "Abe", [InitialMax + 20] = "Xyz" };   // no search letter: only a wrong answer brings it
        rig.Api.WrongIdAnswers[InitialMax + 1] = InitialMax + 20;
        Assert.IsType<SweepStep.Done>((await rig.RunUntilIdle())[^1]);
        Assert.Equal(InitialMax, rig.Store.Read(InitialMax).MaxKnownId);
        Assert.Equal("Xyz", rig.StoredHeroes()[InitialMax + 20]);
    }

    [Fact]
    public async Task R1_1_AProbeHit_KeepsAHeroAlreadyStoredAtASkippedId()
    {
        using var rig = new Rig();
        // Gap-fill's id 5 is answered with hero 32, which is stored above the range; the probe of 32 then fails and 33 hits.
        rig.Api.Catalogue = new() { [1] = "Abe", [5] = "Byt", [InitialMax + 2] = "Xyz", [InitialMax + 3] = "Tyz" };
        rig.Api.WrongIdAnswers[5] = InitialMax + 2;
        rig.Api.FailingIds.Add(InitialMax + 2);
        Assert.IsType<SweepStep.Done>((await rig.RunUntilIdle())[^1]);
        Assert.Equal(InitialMax + 3, rig.Store.Read(InitialMax).MaxKnownId);
        Assert.Equal("Xyz", rig.StoredHeroes()[InitialMax + 2]);
        Assert.Equal("invalid", rig.Absent()[InitialMax + 1]);
    }

    [Fact]
    public async Task R1_1_ProbeFindsAHeroAboveTheRange_WhoseNameHasNoneOfTheLetters()
    {
        using var rig = new Rig();
        rig.Api.Catalogue = new() { [1] = "Abe", [InitialMax + 4] = "Xyz", [InitialMax + 9] = "Byt" };
        await rig.RunUntilIdle();
        Assert.Equal([1, InitialMax + 4, InitialMax + 9], rig.StoredHeroes().Keys.Order());
        Assert.Equal((InitialMax + 9).ToString(System.Globalization.CultureInfo.InvariantCulture), rig.Kv(Model.Kv.MaxKnownId));
    }
}

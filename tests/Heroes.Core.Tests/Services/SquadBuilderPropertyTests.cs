using CsCheck;
using Heroes.Core.Model;
using Heroes.Core.Services;

namespace Heroes.Core.Tests.Services;

/// <summary>
/// OPT-SQUAD properties (design step 9 and "Squad (OPT-SQUAD)"; test basis Q1–Q7) over generated pools with shared
/// full names, unknown full names, unknown stats, every alignment and many ties. Written from the spec, not the code.
/// </summary>
public class SquadBuilderPropertyTests
{
    // Several spellings share the key "ann lee" or "bo ray"; null and blank full names have no key and are never grouped.
    static readonly string?[] FullNames = ["Ann Lee", "ann  lee", "ANN LEE ", "Bo Ray", "bo ray", "Cy Dee", "Eve", null, null, "  "];
    static readonly string?[] Alignments = ["good", "bad", "neutral", null];

    static readonly Gen<int?> StatValue = Gen.Frequency(
        (1, Gen.Const((int?)null)),
        (5, Gen.Int[0, 5].Select(i => (int?)new[] { 0, 20, 50, 80, 100, 110 }[i])),
        (3, Gen.Int[0, 120].Select(i => (int?)i)));

    static readonly Gen<Powerstats> Stats =
        from a in StatValue
        from b in StatValue
        from c in StatValue
        from d in StatValue
        from e in StatValue
        from f in StatValue
        select new Powerstats(a, b, c, d, e, f);

    static readonly Gen<Hero> AnyHero =
        from id in Gen.Int[1, 80]
        from name in Gen.Char["abc"].Array[1, 3].Select(c => new string(c))
        from fullName in Gen.Int[0, FullNames.Length - 1].Select(i => FullNames[i])
        from alignment in Gen.Int[0, Alignments.Length - 1].Select(i => Alignments[i])
        from stats in Stats
        select TestHeroes.Make(id, name, fullName, stats: stats, alignment: alignment);

    static readonly Gen<Hero[]> Pool = AnyHero.Array[1, 30].Select(hs => hs.DistinctBy(h => h.Id).ToArray());

    static readonly Gen<SquadRequest> Request =
        from size in Gen.Int[1, SquadBuilder.MaxSize]
        from count in Gen.Int[1, Powerstats.Names.Length]
        from shuffleSeed in Gen.Int
        from alignment in Gen.Frequency((2, Gen.Const((string?)null)), (1, Gen.Const<string?>("good")), (1, Gen.Const<string?>("bad")), (1, Gen.Const<string?>("neutral")))
        select new SquadRequest(size, Shuffled(Powerstats.Names, shuffleSeed).Take(count).ToArray(), alignment);

    static readonly Gen<SquadRequest> SingleStatRequest =
        from size in Gen.Int[1, SquadBuilder.MaxSize]
        from stat in Gen.Int[0, Powerstats.Names.Length - 1].Select(i => Powerstats.Names[i])
        from alignment in Gen.Frequency((2, Gen.Const((string?)null)), (1, Gen.Const<string?>("good")), (1, Gen.Const<string?>("bad")), (1, Gen.Const<string?>("neutral")))
        select new SquadRequest(size, [stat], alignment);

    static T[] Shuffled<T>(IEnumerable<T> items, int seed)
    {
        var array = items.ToArray();
        new Random(seed).Shuffle(array);
        return array;
    }

    // ---- The spec's definitions, written independently of the implementation ----

    /// <summary>The pool: every chosen stat known, and the alignment matches when one is given.</summary>
    static List<Hero> Eligible(IEnumerable<Hero> heroes, SquadRequest r) =>
        heroes.Where(h => r.Stats.All(s => h.Stats[s] is not null) && (r.Alignment is null || h.Alignment == r.Alignment)).ToList();

    /// <summary>Sum of the chosen stats: compares like the average, since every hero has the same number of stats.</summary>
    static int Sum(Hero h, SquadRequest r) => r.Stats.Sum(s => h.Stats[s]!.Value);

    /// <summary>How many members the squad can hold at most: one per non-null key, plus every hero with no key.</summary>
    static int Groups(IEnumerable<Hero> eligible) =>
        eligible.Count(h => h.FullNameKey is null) + eligible.Where(h => h.FullNameKey is not null).Select(h => h.FullNameKey).Distinct().Count();

    /// <summary>
    /// The greedy rule, stated directly: start with the highest average (ties to the lower id); then add the hero who
    /// raises the score (the mean of the per-stat bests) most, ties to the higher average and then the lower id;
    /// skip any hero whose non-null key is already in the squad. "Fill by average" falls out of the tie rule once
    /// every gain is 0.
    /// </summary>
    static List<int> ReferenceGreedy(IReadOnlyList<Hero> heroes, SquadRequest r)
    {
        var pool = Eligible(heroes, r);
        var squad = new List<Hero>();
        var keys = new HashSet<string>();
        while (squad.Count < r.Size)
        {
            var candidates = pool.Where(h => !squad.Contains(h) && (h.FullNameKey is null || !keys.Contains(h.FullNameKey))).ToList();
            if (candidates.Count == 0) break;
            Hero pick;
            if (squad.Count == 0)
                pick = candidates.OrderByDescending(h => Sum(h, r)).ThenBy(h => h.Id).First();
            else
            {
                var best = r.Stats.ToDictionary(s => s, s => squad.Max(m => m.Stats[s]!.Value));
                int Gain(Hero h) => r.Stats.Sum(s => Math.Max(0, h.Stats[s]!.Value - best[s]));
                pick = candidates.OrderByDescending(Gain).ThenByDescending(h => Sum(h, r)).ThenBy(h => h.Id).First();
            }
            squad.Add(pick);
            if (pick.FullNameKey is not null) keys.Add(pick.FullNameKey);
        }
        return squad.Select(h => h.Id).ToList();
    }

    sealed record Case(Hero[] Heroes, SquadRequest Request);

    static readonly Gen<Case> Cases = from heroes in Pool from request in Request select new Case(heroes, request);
    static readonly Gen<Case> SingleStatCases = from heroes in Pool from request in SingleStatRequest select new Case(heroes, request);

    // Q1: the squad is never larger than requested, and it fills when it can: its size is min(requested, the number
    // of eligible heroes left after full-name skipping).
    [Fact]
    public void OPT_SQUAD_Q1_Size_IsMinOfRequested_AndPoolAfterFullNameSkipping() =>
        Cases.Sample(c =>
        {
            var squad = SquadBuilder.Build(c.Heroes, c.Request);
            Assert.True(squad.Members.Count <= c.Request.Size);
            Assert.Equal(Math.Min(c.Request.Size, Groups(Eligible(c.Heroes, c.Request))), squad.Members.Count);
        }, iter: 400, seed: "0Qa1Hk7Rz3Tm");

    // Q2: no two members share a non-null full_name_key (and no hero appears twice).
    [Fact]
    public void OPT_SQUAD_Q2_NoTwoMembers_ShareANonNullFullNameKey() =>
        Cases.Sample(c =>
        {
            var members = SquadBuilder.Build(c.Heroes, c.Request).Members.Select(m => m.Hero).ToList();
            Assert.Equal(members.Count, members.Select(h => h.Id).Distinct().Count());
            var keys = members.Where(h => h.FullNameKey is not null).Select(h => h.FullNameKey!).ToList();
            Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
        }, iter: 400, seed: "0Qb2Il8Sa4Un");

    // Q3: deterministic: the same pool in any input order, with the same request, gives the same squad, reasons,
    // per-stat summary and pool report.
    [Fact]
    public void OPT_SQUAD_Q3_SamePool_AnyInputOrder_GivesTheSameResult() =>
        Gen.Select(Cases, Gen.Int).Sample((c, shuffleSeed) =>
        {
            var a = SquadBuilder.Build(c.Heroes, c.Request);
            var b = SquadBuilder.Build(Shuffled(c.Heroes, shuffleSeed), c.Request);
            Assert.Equal(a.Members.Select(m => (m.Hero.Id, m.Reason)), b.Members.Select(m => (m.Hero.Id, m.Reason)));
            Assert.Equal(a.PerStat.OrderBy(kv => kv.Key, StringComparer.Ordinal), b.PerStat.OrderBy(kv => kv.Key, StringComparer.Ordinal));
            Assert.Equal((a.Pool.Eligible, a.Pool.LeftOutUnknown, a.Pool.LeftOutAlignment), (b.Pool.Eligible, b.Pool.LeftOutUnknown, b.Pool.LeftOutAlignment));
            Assert.Equal(a.Pool.LeftOutSameFullName, b.Pool.LeftOutSameFullName);
        }, iter: 300, seed: "0Qc3Jm9Tb5Vo");

    // Q4: with a single stat, the squad is the top N by that stat, ties to the lower id, skipping a hero whose
    // non-null key is already in the squad. Reference: sort by stat desc then id asc, take while skipping seen keys.
    [Fact]
    public void OPT_SQUAD_Q4_SingleStat_IsTopN_TiesToLowerId_SkippingSeenKeys() =>
        SingleStatCases.Sample(c =>
        {
            var stat = c.Request.Stats[0];
            var expected = new List<int>();
            var seen = new HashSet<string>();
            foreach (var h in Eligible(c.Heroes, c.Request).OrderByDescending(h => h.Stats[stat]!.Value).ThenBy(h => h.Id))
            {
                if (expected.Count == c.Request.Size) break;
                if (h.FullNameKey is not null && !seen.Add(h.FullNameKey)) continue;
                expected.Add(h.Id);
            }
            Assert.Equal(expected, SquadBuilder.Build(c.Heroes, c.Request).Members.Select(m => m.Hero.Id).ToList());
        }, iter: 400, seed: "0Qd4Kn0Uc6Wp");

    // Q5 (proposed): every member has every chosen stat known, and matches the alignment when one is given.
    [Fact]
    public void OPT_SQUAD_Q5_EveryMember_HasEveryChosenStatKnown_AndTheAlignment() =>
        Cases.Sample(c =>
        {
            foreach (var m in SquadBuilder.Build(c.Heroes, c.Request).Members)
            {
                Assert.All(c.Request.Stats, s => Assert.NotNull(m.Hero.Stats[s]));
                if (c.Request.Alignment is { } alignment) Assert.Equal(alignment, m.Hero.Alignment);
            }
        }, iter: 400, seed: "0Qe5Lo1Vd7Xq");

    // Q6 (proposed): eligible + left_out_unknown + left_out_alignment = heroes given; eligible is exactly the heroes
    // with every chosen stat known and the alignment; nothing is left out for alignment without one; every
    // left_out_same_full_name label is an eligible non-member whose key a member holds, listed once.
    [Fact]
    public void OPT_SQUAD_Q6_PoolCounts_AddUpToTheHeroesGiven() =>
        Cases.Sample(c =>
        {
            var squad = SquadBuilder.Build(c.Heroes, c.Request);
            var pool = squad.Pool;
            var eligible = Eligible(c.Heroes, c.Request);
            Assert.Equal(c.Heroes.Length, pool.Eligible + pool.LeftOutUnknown + pool.LeftOutAlignment);
            Assert.Equal(eligible.Count, pool.Eligible);
            if (c.Request.Alignment is null) Assert.Equal(0, pool.LeftOutAlignment);

            var memberIds = squad.Members.Select(m => m.Hero.Id).ToHashSet();
            var memberKeys = squad.Members.Select(m => m.Hero.FullNameKey).Where(k => k is not null).ToHashSet();
            var allowed = eligible.Where(h => !memberIds.Contains(h.Id) && h.FullNameKey is not null && memberKeys.Contains(h.FullNameKey))
                .Select(h => h.Label).ToHashSet(StringComparer.Ordinal);
            Assert.Equal(pool.LeftOutSameFullName.Count, pool.LeftOutSameFullName.Distinct(StringComparer.Ordinal).Count());
            Assert.All(pool.LeftOutSameFullName, label => Assert.Contains(label, allowed));
        }, iter: 400, seed: "0Qf6Mp2We8Yr");

    // Q7 (proposed): per_stat has exactly the chosen stats, and each best is the max of the members' values; each
    // reason is "{stat} {value}, the squad's best" ("joint best" when another member ties) for the first chosen stat (request order) where the member holds
    // the squad's best; else "{stat} {value}" for one chosen stat, or "average {n} across {stats}" with n the member's
    // average rounded to an integer and {stats} the chosen stats in request order ("a, b and c"), or "all six stats".
    [Fact]
    public void OPT_SQUAD_Q7_PerStatBest_IsTheMembersMax_AndReasonsFollowTheRule() =>
        Cases.Sample(c =>
        {
            var squad = SquadBuilder.Build(c.Heroes, c.Request);
            if (squad.Members.Count == 0) return;
            var members = squad.Members.Select(m => m.Hero).ToList();
            Assert.Equal(c.Request.Stats.OrderBy(s => s, StringComparer.Ordinal), squad.PerStat.Keys.OrderBy(s => s, StringComparer.Ordinal));
            var best = c.Request.Stats.ToDictionary(s => s, s => members.Max(h => h.Stats[s]!.Value));
            foreach (var s in c.Request.Stats) Assert.Equal(best[s], squad.PerStat[s].Best);

            foreach (var m in squad.Members)
            {
                var holds = c.Request.Stats.FirstOrDefault(s => m.Hero.Stats[s] == best[s]);
                if (holds is not null)
                {
                    // "joint best" when another member has the same value for that stat (author, 2026-12-20).
                    var tied = squad.Members.Any(o => o != m && o.Hero.Stats[holds] == best[holds]);
                    Assert.Equal($"{holds} {best[holds]}, {(tied ? "joint best" : "the squad's best")}", m.Reason);
                }
                else
                {
                    var stats = c.Request.Stats;
                    if (stats.Count == 1)
                    {
                        Assert.Equal($"{stats[0]} {m.Hero.Stats[stats[0]]}", m.Reason);
                        continue;
                    }

                    var match = System.Text.RegularExpressions.Regex.Match(m.Reason, @"\Aaverage ([0-9]+) across (.+)\z");
                    Assert.True(match.Success, m.Reason);

                    // Accept either way at exactly .5; the examples pin half away from zero.
                    var mean = (double)Sum(m.Hero, c.Request) / stats.Count;
                    var accepted = new[] { Math.Round(mean, MidpointRounding.AwayFromZero), Math.Round(mean, MidpointRounding.ToEven) }
                        .Select(n => $"{(int)n}").Distinct().ToList();
                    Assert.Contains(match.Groups[1].Value, accepted);

                    var rest = match.Groups[2].Value;
                    if (stats.Count == Powerstats.Names.Length)
                        Assert.Equal("all six stats", rest);
                    else
                    {
                        // Taken apart, not rebuilt with a join, so the test doesn't repeat the code's own joining.
                        var parts = rest.Split(" and ");
                        Assert.Equal(2, parts.Length);
                        Assert.Equal(stats, parts[0].Split(", ").Append(parts[1]));
                    }
                }
            }
        }, iter: 400, seed: "0Qg7Nq3Xf9Zs");

    // Greedy, first step: the first member has the highest average in the pool, ties to the lower id.
    [Fact]
    public void OPT_SQUAD_Greedy_FirstMember_HasTheHighestAverage_TiesToLowerId() =>
        Cases.Sample(c =>
        {
            var eligible = Eligible(c.Heroes, c.Request);
            var squad = SquadBuilder.Build(c.Heroes, c.Request);
            if (eligible.Count == 0) { Assert.Empty(squad.Members); return; }
            var first = eligible.OrderByDescending(h => Sum(h, c.Request)).ThenBy(h => h.Id).First();
            Assert.Equal(first.Id, squad.Members[0].Hero.Id);
        }, iter: 400, seed: "0Qh8Or4Yg0At");

    // Greedy, every step: members come out in the order the greedy rule picks them (biggest score gain, ties to the
    // higher average then the lower id, skipping seen keys; filling by average once every gain is 0).
    [Fact]
    public void OPT_SQUAD_Greedy_EveryStep_PicksTheBiggestScoreGain_ThenHigherAverage_ThenLowerId() =>
        Cases.Sample(c =>
        {
            Assert.Equal(ReferenceGreedy(c.Heroes, c.Request), SquadBuilder.Build(c.Heroes, c.Request).Members.Select(m => m.Hero.Id).ToList());
        }, iter: 400, seed: "0Qi9Ps5Zh1Bu");
}

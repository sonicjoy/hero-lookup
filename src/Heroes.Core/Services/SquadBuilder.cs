using Heroes.Core.Model;

namespace Heroes.Core.Services;

/// <summary>A squad request: 1–10 members, 1–6 distinct stat names in order of priority, and an optional alignment.</summary>
public sealed record SquadRequest(int Size, IReadOnlyList<string> Stats, string? Alignment = null);

public sealed record SquadMember(Hero Hero, string Reason);

public sealed record StatSummary(int Best, double Average);

/// <summary>Who could be picked, and who was left out and why. <see cref="LeftOutSameFullName"/> holds hero labels.</summary>
public sealed record SquadPool(int Eligible, int LeftOutUnknown, int LeftOutAlignment, IReadOnlyList<string> LeftOutSameFullName);

public sealed record Squad(IReadOnlyList<SquadMember> Members, IReadOnlyDictionary<string, StatSummary> PerStat, SquadPool Pool);

/// <summary>OPT-SQUAD: a pure, deterministic greedy pick (design: step 9).</summary>
public static class SquadBuilder
{
    public const int MaxSize = 10;

    public static Squad Build(IReadOnlyList<Hero> heroes, SquadRequest request)
    {
        var stats = request.Stats;
        int Value(Hero h, string stat) => h.Stats[stat]!.Value;
        // Comparing sums of the chosen stats orders heroes the same as comparing their averages, without rounding.
        long Sum(Hero h) => stats.Sum(s => (long)Value(h, s));

        int leftOutUnknown = 0, leftOutAlignment = 0;
        var pool = new List<Hero>();
        foreach (var h in heroes.OrderBy(h => h.Id))
        {
            if (stats.Any(s => h.Stats[s] is null)) leftOutUnknown++;
            else if (request.Alignment is not null && h.Alignment != request.Alignment) leftOutAlignment++;
            else pool.Add(h);
        }

        var members = new List<Hero>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var best = new Dictionary<string, int>();
        while (members.Count < request.Size)
        {
            var open = pool.Where(h => !members.Contains(h) && (h.FullNameKey is null || !keys.Contains(h.FullNameKey))).ToList();
            if (open.Count == 0) break;
            // How much a hero raises the squad's score (the mean of each stat's best), times the number of stats.
            long Gain(Hero h) => members.Count == 0 ? 0 : stats.Sum(s => (long)Math.Max(0, Value(h, s) - best[s]));
            var pick = open.OrderByDescending(Gain).ThenByDescending(Sum).ThenBy(h => h.Id).First();
            members.Add(pick);
            if (pick.FullNameKey is not null) keys.Add(pick.FullNameKey);
            foreach (var s in stats) best[s] = members.Count == 1 ? Value(pick, s) : Math.Max(best[s], Value(pick, s));
        }

        string Reason(Hero h)
        {
            // "joint best" when another member has the same value for that stat.
            if (stats.FirstOrDefault(s => Value(h, s) == best[s]) is { } top)
                return $"{top} {Value(h, top)}, {(members.Any(o => o.Id != h.Id && Value(o, top) == best[top]) ? "joint best" : "the squad's best")}";
            // With one chosen stat there is nothing to average.
            if (stats.Count == 1) return $"{stats[0]} {Value(h, stats[0])}";
            var across = stats.Count == Powerstats.Names.Length ? "all six stats" : $"{string.Join(", ", stats.SkipLast(1))} and {stats[^1]}";
            return $"average {Math.Round((double)Sum(h) / stats.Count, MidpointRounding.AwayFromZero)} across {across}";
        }

        var perStat = members.Count == 0 ? new Dictionary<string, StatSummary>() :
            stats.ToDictionary(s => s, s => new StatSummary(best[s], Math.Round(members.Average(h => (double)Value(h, s)), 1, MidpointRounding.AwayFromZero)));
        var sameFullName = pool.Where(h => !members.Contains(h) && h.FullNameKey is not null && keys.Contains(h.FullNameKey)).Select(h => h.Label).ToList();
        return new Squad([.. members.Select(h => new SquadMember(h, Reason(h)))], perStat,
            new SquadPool(pool.Count, leftOutUnknown, leftOutAlignment, sameFullName));
    }
}

using System.Globalization;
using Heroes.Core.Api;
using Heroes.Core.Model;
using Heroes.Core.Storage;
using Microsoft.Extensions.Logging;

namespace Heroes.Core.Services;

public sealed class SweepOptions
{
    public const string Section = "Sweep";
    public bool Enabled { get; set; } = true;
    public TimeSpan Ttl { get; set; } = TimeSpan.FromDays(7);
    public int InitialMaxKnownId { get; set; } = Kv.DefaultMaxKnownId;

    /// <summary><c>Sweep:*</c> plus <c>Catalogue:MaxKnownId</c>, read the same way by both hosts.</summary>
    public static SweepOptions From(Microsoft.Extensions.Configuration.IConfiguration configuration)
    {
        var options = new SweepOptions();
        Microsoft.Extensions.Configuration.ConfigurationBinder.Bind(configuration.GetSection(Section), options);
        if (int.TryParse(configuration["Catalogue:MaxKnownId"], out var maxKnownId)) options.InitialMaxKnownId = maxKnownId;
        return options;
    }
}

public abstract record SweepStep
{
    public sealed record Called : SweepStep;
    public sealed record Waiting(DateTimeOffset Until) : SweepStep;
    public sealed record Stopped : SweepStep;
    public sealed record Done : SweepStep;
}

/// <summary>
/// Loads and refreshes the catalogue, at most one API call per <see cref="RunOnceAsync"/>. Keeps no state in memory:
/// every decision is read from the file. A cycle is letter searches, then gap-fill, then the probe, then Finish.
/// </summary>
public sealed class CatalogueSweep(IHeroApiClient api, IHeroRepository heroes, SweepStore store, SweepOptions options, ILogger<CatalogueSweep> logger)
{
    /// <summary>These 8 letters cover every name in akabab's data (measured 2026-12-20).</summary>
    public static readonly string[] Letters = ["a", "o", "e", "i", "-", "u", "s", "q"];
    public const int ProbeWindow = 5;
    static readonly long MinPauseMs = (long)TimeSpan.FromMinutes(1).TotalMilliseconds;
    static readonly long MaxPauseMs = (long)TimeSpan.FromMinutes(30).TotalMilliseconds;

    /// <summary>A search hit widens the range only when its id is at most this far above max_known_id.</summary>
    public const int SearchWindow = 100;

    enum Phase { Letter, GapFill, Probe }

    /// <summary>The next id to probe, or null when it would pass <see cref="int.MaxValue"/>.</summary>
    public static int? ProbeTarget(int maxKnownId, int probesDone)
    {
        var target = (long)maxKnownId + 1 + probesDone;
        return target <= int.MaxValue ? (int)target : null;
    }

    public async Task<SweepStep> RunOnceAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        var nowMs = now.ToUnixTimeMilliseconds();
        var state = store.Read(options.InitialMaxKnownId);

        if (state.Updates == UpdateState.Denied) return new SweepStep.Stopped();
        if (state.PausedUntilMs is { } until && until > nowMs) return new SweepStep.Waiting(DateTimeOffset.FromUnixTimeMilliseconds(until));

        var due = !state.Complete || state.SweepCompletedAtMs is null
            || state.SweepCompletedAtMs + (long)options.Ttl.TotalMilliseconds <= nowMs
            || state.LettersDone.Count > 0 || state.ProbesDone > 0;
        if (!due) return new SweepStep.Done();

        // 1. Letter searches.
        if (Letters.FirstOrDefault(l => !state.LettersDone.Contains(l)) is { } letter)
            return await HandleAsync(state, nowMs, Phase.Letter, letter, 0, await api.SearchAsync(letter, ct), ct);

        // 2. Gap-fill: every id in range this cycle hasn't touched.
        if (store.NextUntouchedId(state.MaxKnownId, state.SweepCompletedAtMs ?? 0) is { } gap)
            return await HandleAsync(state, nowMs, Phase.GapFill, null, gap, await api.GetAsync(gap, ct), ct);

        // 3. Probe the ids after max_known_id.
        if (state.ProbesDone < ProbeWindow && ProbeTarget(state.MaxKnownId, state.ProbesDone) is { } probe)
            return await HandleAsync(state, nowMs, Phase.Probe, null, probe, await api.GetAsync(probe, ct), ct);

        // 4. Finish.
        store.Set((Kv.CatalogueComplete, "1"), (Kv.SweepCompletedAt, Str(nowMs)), (Kv.LettersDone, null), (Kv.ProbesDone, null));
        logger.LogInformation("Sweep finished a cycle; max_known_id {MaxKnownId}", state.MaxKnownId);
        return new SweepStep.Done();
    }

    async Task<SweepStep> HandleAsync(SweepState state, long nowMs, Phase phase, string? letter, int id, ApiResult result, CancellationToken ct)
    {
        if (result is ApiResult.Refused refused)
        {
            store.Set((Kv.Updates, UpdateState.Paused), (Kv.PausedUntil, Str(refused.RetryAfter.ToUnixTimeMilliseconds())));
            return new SweepStep.Waiting(refused.RetryAfter);
        }
        if (result is ApiResult.Denied)
        {
            store.Set((Kv.Updates, UpdateState.Denied));
            logger.LogWarning("Sweep stopped: the API denied access");
            return new SweepStep.Stopped();
        }

        var found = (result as ApiResult.Found)?.Heroes ?? [];
        if (found.Count > 0) await heroes.UpsertAsync(found, ct);
        // An /id call counts as answered only by a hero with that id; anything else leaves the id untouched, so mark it.
        var idAnswered = found.Any(h => h.Id == id);
        var failed = result as ApiResult.Failed;

        var writes = new List<(string, string?)>();
        long? pauseUntil = null;
        if (failed is not null)
        {
            var pause = state.PauseMs <= 0 ? MinPauseMs : Math.Min(state.PauseMs * 2, MaxPauseMs);
            pauseUntil = nowMs + pause;
            writes.AddRange([(Kv.Updates, UpdateState.Paused), (Kv.PausedUntil, Str(pauseUntil.Value)), (Kv.PauseMs, Str(pause)), (Kv.LastFailureKind, failed.Kind)]);
            logger.LogWarning("Sweep paused for {PauseMinutes} min after {Kind}", pause / 60_000, failed.Kind);
        }
        else
        {
            writes.AddRange([(Kv.PauseMs, "0"), (Kv.LastSuccessAt, Str(nowMs)), (Kv.PausedUntil, null)]);
            if (state.Updates == UpdateState.Paused) writes.Add((Kv.Updates, UpdateState.Ok));
            // Only an answered probe, or a search hit at most SearchWindow above the range, widens it (author decision (a)):
            // any other id in an answer is stored but never makes gap-fill walk toward it.
            var widenTo = phase switch
            {
                Phase.Probe when idAnswered => id,
                Phase.Letter => found.Select(h => h.Id).Where(i => i > state.MaxKnownId && i <= (long)state.MaxKnownId + SearchWindow).DefaultIfEmpty(0).Max(),
                _ => 0,
            };
            if (widenTo > state.MaxKnownId) writes.Add((Kv.MaxKnownId, Str(widenTo)));
        }

        switch (phase)
        {
            case Phase.Letter:
                // One call per letter a cycle, even when it fails: gap-fill fetches whatever it would have returned.
                writes.Add((Kv.LettersDone, Join(state.LettersDone, letter!)));
                break;
            case Phase.GapFill when !idAnswered:
                store.MarkAbsent(id, result is ApiResult.Invalid ? "invalid" : "failed", nowMs);
                break;
            case Phase.Probe:
                // The probe ids this hit skipped were misses: record them as invalid so gap-fill doesn't call them again
                // this cycle (they are checked again next cycle). An id that already holds a hero is left alone.
                if (idAnswered && id > state.MaxKnownId + 1)
                {
                    var skipped = Enumerable.Range(state.MaxKnownId + 1, id - state.MaxKnownId - 1).ToList();
                    var stored = (await heroes.GetByIdsAsync(skipped, ct)).Select(h => h.Id).ToHashSet();
                    foreach (var miss in skipped.Where(i => !stored.Contains(i))) store.MarkAbsent(miss, "invalid", nowMs);
                }
                writes.Add((Kv.ProbesDone, idAnswered ? null : Str(state.ProbesDone + 1)));
                break;
        }
        store.Set([.. writes]);
        return pauseUntil is { } p ? new SweepStep.Waiting(DateTimeOffset.FromUnixTimeMilliseconds(p)) : new SweepStep.Called();
    }

    static string Join(IReadOnlyList<string> done, string letter) => string.Join(",", done.Append(letter));
    static string Str(long n) => n.ToString(CultureInfo.InvariantCulture);
}

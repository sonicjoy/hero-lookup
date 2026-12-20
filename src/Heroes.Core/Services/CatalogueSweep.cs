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
    public const int ProbeWindow = 5;
    static readonly long MinPauseMs = (long)TimeSpan.FromMinutes(1).TotalMilliseconds;
    static readonly long MaxPauseMs = (long)TimeSpan.FromMinutes(30).TotalMilliseconds;

    enum Phase { Letter, GapFill, Probe }

    public async Task<SweepStep> RunOnceAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        var nowMs = now.ToUnixTimeMilliseconds();
        var state = store.Read(options.InitialMaxKnownId);

        if (state.Updates == "denied") return new SweepStep.Stopped();
        if (state.PausedUntilMs is { } until && until > nowMs) return new SweepStep.Waiting(DateTimeOffset.FromUnixTimeMilliseconds(until));

        var due = !state.Complete || state.SweepCompletedAtMs is null
            || state.SweepCompletedAtMs + (long)options.Ttl.TotalMilliseconds <= nowMs
            || state.LettersDone.Count > 0 || state.ProbesDone > 0;
        if (!due) return new SweepStep.Done();

        // 1. Letter searches.
        if (RecordedFixtures.Letters.FirstOrDefault(l => !state.LettersDone.Contains(l)) is { } letter)
            return await HandleAsync(state, nowMs, Phase.Letter, letter, 0, await api.SearchAsync(letter, ct), ct);

        // 2. Gap-fill: every id in range this cycle hasn't touched.
        if (store.NextUntouchedId(state.MaxKnownId, state.SweepCompletedAtMs ?? 0) is { } gap)
            return await HandleAsync(state, nowMs, Phase.GapFill, null, gap, await api.GetAsync(gap, ct), ct);

        // 3. Probe the ids after max_known_id.
        if (state.ProbesDone < ProbeWindow)
        {
            var probe = state.MaxKnownId + 1 + state.ProbesDone;
            return await HandleAsync(state, nowMs, Phase.Probe, null, probe, await api.GetAsync(probe, ct), ct);
        }

        // 4. Finish.
        store.Set((Kv.CatalogueComplete, "1"), (Kv.SweepCompletedAt, Str(nowMs)), (Kv.LettersDone, null), (Kv.ProbesDone, null));
        logger.LogInformation("Sweep finished a cycle; max_known_id {MaxKnownId}", state.MaxKnownId);
        return new SweepStep.Done();
    }

    async Task<SweepStep> HandleAsync(SweepState state, long nowMs, Phase phase, string? letter, int id, ApiResult result, CancellationToken ct)
    {
        switch (result)
        {
            case ApiResult.Refused refused:
                store.Set((Kv.Updates, "paused"), (Kv.PausedUntil, Str(refused.RetryAfter.ToUnixTimeMilliseconds())));
                return new SweepStep.Waiting(refused.RetryAfter);

            case ApiResult.Denied:
                store.Set((Kv.Updates, "denied"));
                logger.LogWarning("Sweep stopped: the API denied access");
                return new SweepStep.Stopped();

            case ApiResult.Failed failed:
                {
                    var pause = state.PauseMs <= 0 ? MinPauseMs : Math.Min(state.PauseMs * 2, MaxPauseMs);
                    var until = nowMs + pause;
                    var writes = new List<(string, string?)>
                {
                    (Kv.Updates, "paused"), (Kv.PausedUntil, Str(until)), (Kv.PauseMs, Str(pause)), (Kv.LastFailureKind, failed.Kind),
                };
                    switch (phase)
                    {
                        // One call per letter a cycle: gap-fill fetches whatever this letter would have returned.
                        case Phase.Letter: writes.Add((Kv.LettersDone, Join(state.LettersDone, letter!))); break;
                        case Phase.GapFill: store.MarkAbsent(id, "failed", nowMs); break;
                        case Phase.Probe: writes.Add((Kv.ProbesDone, Str(state.ProbesDone + 1))); break;
                    }
                    store.Set([.. writes]);
                    logger.LogWarning("Sweep {Phase} {Target} failed ({Kind}); paused for {PauseMinutes} min", phase, letter ?? Str(id), failed.Kind, pause / 60_000);
                    return new SweepStep.Waiting(DateTimeOffset.FromUnixTimeMilliseconds(until));
                }
        }

        var success = new List<(string, string?)> { (Kv.PauseMs, "0"), (Kv.LastSuccessAt, Str(nowMs)), (Kv.PausedUntil, null) };
        if (state.Updates == "paused") success.Add((Kv.Updates, "ok"));
        var found = result as ApiResult.Found;
        if (found is { Heroes.Count: > 0 })
        {
            await heroes.UpsertAsync(found.Heroes, ct);
            var top = found.Heroes.Max(h => h.Id);
            if (top > state.MaxKnownId) success.Add((Kv.MaxKnownId, Str(top)));
        }

        switch (phase)
        {
            case Phase.Letter:
                success.Add((Kv.LettersDone, Join(state.LettersDone, letter!)));
                break;
            case Phase.GapFill when found is { Heroes.Count: > 0 }:
                break;
            case Phase.GapFill:
                store.MarkAbsent(id, result is ApiResult.Invalid ? "invalid" : "failed", nowMs);
                break;
            case Phase.Probe when found is { Heroes.Count: > 0 }:
                success.Add((Kv.ProbesDone, null));
                break;
            case Phase.Probe:
                success.Add((Kv.ProbesDone, Str(state.ProbesDone + 1)));
                break;
        }
        store.Set([.. success]);
        return new SweepStep.Called();
    }

    static string Join(IReadOnlyList<string> done, string letter) => string.Join(",", done.Append(letter));
    static string Str(long n) => n.ToString(CultureInfo.InvariantCulture);
}

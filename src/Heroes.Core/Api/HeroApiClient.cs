using System.Net;
using Heroes.Core.Budget;
using Heroes.Core.Mapping;
using Heroes.Core.Model;
using Microsoft.Extensions.Logging;

namespace Heroes.Core.Api;

/// <summary>Reserves budget, calls the API, completes the reservation and logs one line. Every API or transport failure
/// becomes a result; the caller's cancellation and a failure of the budget's own database still throw.</summary>
public sealed class HeroApiClient(HttpClient http, SuperheroApiOptions options, IRequestBudget budget, TimeProvider time, ILogger<HeroApiClient> logger) : IHeroApiClient
{
    public Task<ApiResult> SearchAsync(string letter, CancellationToken ct = default) =>
        CallAsync("search", letter, "search/" + Uri.EscapeDataString(letter), ct);

    public Task<ApiResult> GetAsync(int id, CancellationToken ct = default) =>
        CallAsync("id", id.ToString(System.Globalization.CultureInfo.InvariantCulture), id.ToString(System.Globalization.CultureInfo.InvariantCulture), ct);

    async Task<ApiResult> CallAsync(string kind, string target, string relativeUri, CancellationToken ct)
    {
        if (options.EffectiveToken is null)
        {
            logger.LogWarning("API {Kind} {Target}: no token configured in Live mode", kind, target);
            return new ApiResult.Denied();
        }

        var reservation = await budget.TryReserveAsync(kind, target, 1, ct);
        if (reservation is Reservation.Refused refused)
        {
            logger.LogInformation("API {Kind} {Target}: refused by the {Window} budget until {RetryAfter:O}", kind, target, refused.Window, refused.RetryAfter);
            return new ApiResult.Refused(refused.Window, refused.RetryAfter);
        }
        var reservationId = ((Reservation.Reserved)reservation).Id;

        var started = time.GetTimestamp();
        ApiResult result;
        // Logged for http_other so a live failure can be diagnosed: the status number is never secret, and
        // TokenHandler has already replaced the token in Location.
        int? status = null;
        string? redirectTo = null;
        try
        {
            using var response = await http.GetAsync(relativeUri, ct);
            status = (int)response.StatusCode;
            redirectTo = response.Headers.Location?.OriginalString;
            result = response.StatusCode switch
            {
                HttpStatusCode.OK => Interpret(await response.Content.ReadAsStringAsync(ct)),
                HttpStatusCode.TooManyRequests => new ApiResult.Failed("http_429"),
                HttpStatusCode.ServiceUnavailable => new ApiResult.Failed("http_503"),
                _ => new ApiResult.Failed("http_other"),
            };
        }
        catch (TimeoutException)
        {
            result = new ApiResult.Failed("timeout");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await budget.CompleteAsync(reservationId, "cancelled", (long)time.GetElapsedTime(started).TotalMilliseconds, 0, CancellationToken.None);
            throw;
        }
        catch (Exception e)
        {
            // The exception text may carry the request URI; only its type is logged.
            logger.LogWarning("API {Kind} {Target}: transport error {ErrorType}", kind, target, e.GetType().Name);
            result = new ApiResult.Failed("http_other");
        }

        var duration = (long)time.GetElapsedTime(started).TotalMilliseconds;
        var heroesReturned = result is ApiResult.Found f ? f.Heroes.Count : 0;
        var outcome = Outcome(result);
        await budget.CompleteAsync(reservationId, outcome, duration, heroesReturned, CancellationToken.None);

        var usage = budget.GetUsage();
        logger.LogInformation(
            "API {Kind} {Target}: {Outcome}{Detail} in {DurationMs} ms, {Heroes} heroes; budget left {MinuteLeft}/min {DayLeft}/day",
            kind, target, outcome, outcome == "http_other" && status is { } code ? (redirectTo is null ? $" ({code})" : $" ({code} → {redirectTo})") : "", duration, heroesReturned, BudgetLimits.PerMinute - usage.MinuteUsed, BudgetLimits.PerDay - usage.DayUsed);
        if (result is ApiResult.Found { Skipped: > 0 } skipped)
            logger.LogWarning("API {Kind} {Target}: {Skipped} records skipped by the mapper", kind, target, skipped.Skipped);
        return result;
    }

    ApiResult Interpret(string body)
    {
        var now = time.GetUtcNow().ToUnixTimeMilliseconds();
        switch (ApiEnvelope.Parse(body))
        {
            case Envelope.Heroes h:
                var heroes = new List<Hero>(h.Items.Count);
                foreach (var item in h.Items)
                    if (HeroMapper.Map(item, now) is { } hero) heroes.Add(hero);
                return new ApiResult.Found(heroes, h.Items.Count - heroes.Count);
            case Envelope.NotFound: return new ApiResult.NotFound();
            case Envelope.Invalid: return new ApiResult.Invalid();
            case Envelope.Denied: return new ApiResult.Denied();
            default: return new ApiResult.Failed("bad_body");
        }
    }

    static string Outcome(ApiResult result) => result switch
    {
        ApiResult.Found => "ok",
        ApiResult.NotFound => "not_found",
        ApiResult.Invalid => "invalid",
        ApiResult.Denied => "denied",
        ApiResult.Failed failed => failed.Kind,
        _ => "other",
    };
}

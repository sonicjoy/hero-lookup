using System.Globalization;
using Heroes.Core.Model;

namespace Heroes.Core.Services;

/// <summary>The status wording shared by the Web status line and the MCP <c>notice</c> (design: Reference, Status wording).</summary>
public static class StatusText
{
    public static string Notice(CatalogueStatus status, DateTimeOffset now, TimeSpan ttl)
    {
        var parts = new List<string>
        {
            !status.Complete
                ? $"Catalogue loading: {status.IdsChecked} of {status.MaxKnownId} ids checked. Heroes not loaded yet won't appear."
                : status.SweepCompletedAt is { } done
                    ? $"Catalogue: {status.HeroesCached} heroes, updated {Date(done)} UTC ({Age(done, now, ttl)})."
                    : $"Catalogue: {status.HeroesCached} heroes.",
        };
        switch (status.UpdatesAt(now))
        {
            case UpdateState.Paused:
                parts.Add($"Updates paused until {CeilingToMinute(status.PausedUntil!.Value).ToString("HH:mm", CultureInfo.InvariantCulture)} UTC.");
                break;
            case UpdateState.Denied:
                parts.Add("Live updates are unavailable; showing saved data.");
                break;
        }
        if (status.FailedIds > 0) parts.Add(FailedSentence(status.FailedIds));
        return string.Join(" ", parts);
    }

    public static string NotFound(string query, CatalogueStatus status) => Missing($"No hero matches \"{query}\".", status);

    /// <summary>The card panel's text for an <c>open</c> id that isn't stored, with the same loading and failed-ids notes.</summary>
    public static string NotStored(int id, CatalogueStatus status) => Missing($"No hero #{id} in the cache.", status);

    static string Missing(string headline, CatalogueStatus status)
    {
        var parts = new List<string> { headline };
        if (!status.Complete) parts.Add("The catalogue is still loading.");
        if (status.FailedIds > 0) parts.Add(FailedSentence(status.FailedIds));
        return string.Join(" ", parts);
    }

    /// <summary>"today", "1 day old", "n days old" (whole days), or "over 7 days old" once older than the TTL.</summary>
    public static string Age(DateTimeOffset fetchedAt, DateTimeOffset now, TimeSpan ttl)
    {
        var age = now - fetchedAt;
        if (age > ttl) return $"over {ttl.TotalDays:0} days old";
        var days = Math.Max(0, (int)Math.Floor(age.TotalDays));
        return days switch { 0 => "today", 1 => "1 day old", _ => $"{days} days old" };
    }

    /// <summary>"20 Dec 2026 14:02", in UTC.</summary>
    public static string Date(DateTimeOffset at) => at.ToUniversalTime().ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture);

    /// <summary>"2026-12-20T14:02:30Z", the timestamp form in /health and MCP results.</summary>
    public static string? Iso(DateTimeOffset? at) => at?.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    static string FailedSentence(int failed) => $"{failed} ids could not be loaded.";

    static DateTimeOffset CeilingToMinute(DateTimeOffset at)
    {
        var utc = at.ToUniversalTime();
        var floor = new DateTimeOffset(utc.Year, utc.Month, utc.Day, utc.Hour, utc.Minute, 0, TimeSpan.Zero);
        return floor == utc ? floor : floor.AddMinutes(1);
    }
}

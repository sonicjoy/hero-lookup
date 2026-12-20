using Heroes.Core.Services;

namespace Heroes.Core.Model;

/// <summary>The <c>catalogue</c> block shared by <c>/health</c> and every MCP result. Timestamps are <c>yyyy-MM-ddTHH:mm:ssZ</c>.</summary>
public sealed record CatalogueBlock(
    string Updates,
    string? PausedUntil,
    int HeroesCached,
    int IdsChecked,
    int MaxKnownId,
    bool Complete,
    int FailedIds,
    string? SweepCompletedAt,
    string Notice)
{
    public static CatalogueBlock From(CatalogueStatus status, DateTimeOffset now, TimeSpan ttl) => new(
        status.UpdatesAt(now),
        StatusText.Iso(status.PausedUntil),
        status.HeroesCached,
        status.IdsChecked,
        status.MaxKnownId,
        status.Complete,
        status.FailedIds,
        StatusText.Iso(status.SweepCompletedAt),
        StatusText.Notice(status, now, ttl));
}

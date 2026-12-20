using Heroes.Core.Model;

namespace Heroes.Web;

public sealed record HealthBudget(int MinuteUsed, int DayUsed, string? MinuteFreesAt, string? DayFreesAt);

/// <summary><c>/health</c>: the catalogue block plus the database path, budget use and the last success and failure. Read from SQLite only.</summary>
public sealed record HealthReport(CatalogueBlock Catalogue, string DatabasePath, HealthBudget Budget, string? LastSuccessAt, string? LastFailureKind)
{
    /// <summary>The catalogue block's fields at the top level, as the design's /health shape has them.</summary>
    public object Flatten() => new
    {
        Catalogue.Updates,
        Catalogue.PausedUntil,
        Catalogue.HeroesCached,
        Catalogue.IdsChecked,
        Catalogue.MaxKnownId,
        Catalogue.Complete,
        Catalogue.FailedIds,
        Catalogue.SweepCompletedAt,
        Catalogue.Notice,
        DatabasePath,
        Budget,
        LastSuccessAt,
        LastFailureKind,
    };
}

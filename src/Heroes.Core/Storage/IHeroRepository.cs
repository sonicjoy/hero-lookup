using Heroes.Core.Model;

namespace Heroes.Core.Storage;

public interface IHeroRepository
{
    /// <summary>Inserts or updates each hero, and deletes any <c>absent_ids</c> row for its id.</summary>
    Task UpsertAsync(IReadOnlyCollection<Hero> heroes, CancellationToken ct = default);

    /// <summary>Heroes whose <c>name_norm</c> contains <paramref name="normalisedQuery"/>, ordered by name then id.</summary>
    Task<(IReadOnlyList<Hero> Heroes, int Total)> SearchAsync(string normalisedQuery, int offset, int limit, CancellationToken ct = default);

    /// <summary>
    /// Heroes whose <c>name_norm</c> contains the query and whose <paramref name="stat"/> is known and at least
    /// <paramref name="min"/>; ordered by the stat descending then name then id, or by name then id. Also counts the
    /// query's matches whose stat is null.
    /// </summary>
    Task<(IReadOnlyList<Hero> Heroes, int Total, int ExcludedUnknown)> SearchByStatAsync(string normalisedQuery, string stat, int? min, bool sortByStat, int offset, int limit, CancellationToken ct = default);

    /// <summary>Every stored hero, by id, with <see cref="Hero.RawJson"/> empty: for reading the mapped fields only, never for writing back.</summary>
    Task<IReadOnlyList<Hero>> GetAllAsync(CancellationToken ct = default);

    Task<IReadOnlyList<Hero>> GetByIdsAsync(IReadOnlyCollection<int> ids, CancellationToken ct = default);

    Task<IReadOnlyList<Hero>> GetByFullNameKeyAsync(string fullNameKey, CancellationToken ct = default);

    Task<CatalogueStatus> GetStatusAsync(CancellationToken ct = default);
}

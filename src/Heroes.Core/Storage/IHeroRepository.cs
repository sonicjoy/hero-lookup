using Heroes.Core.Model;

namespace Heroes.Core.Storage;

public interface IHeroRepository
{
    /// <summary>Inserts or updates each hero, and deletes any <c>absent_ids</c> row for its id.</summary>
    Task UpsertAsync(IReadOnlyCollection<Hero> heroes, CancellationToken ct = default);

    /// <summary>Heroes whose <c>name_norm</c> contains <paramref name="normalisedQuery"/>, ordered by name then id.</summary>
    Task<(IReadOnlyList<Hero> Heroes, int Total)> SearchAsync(string normalisedQuery, int offset, int limit, CancellationToken ct = default);

    /// <summary>
    /// Heroes in one letter group, ordered as <see cref="SearchAsync"/> is. <paramref name="group"/> is <c>'a'</c>–<c>'z'</c>
    /// (<c>name_norm</c> starts with that letter) or <c>'0'</c>: every other hero (a digit, a non-ASCII letter, or an empty <c>name_norm</c>).
    /// </summary>
    Task<(IReadOnlyList<Hero> Heroes, int Total)> SearchByLetterAsync(char group, int offset, int limit, CancellationToken ct = default);

    /// <summary>How many heroes each letter group holds; groups with none are left out. Same grouping as <see cref="SearchByLetterAsync"/>.</summary>
    Task<IReadOnlyDictionary<char, int>> LetterCountsAsync(CancellationToken ct = default);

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

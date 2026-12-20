using Heroes.Core.Model;

namespace Heroes.Core.Storage;

public interface IHeroRepository
{
    /// <summary>Inserts or updates each hero, and deletes any <c>absent_ids</c> row for its id.</summary>
    Task UpsertAsync(IReadOnlyCollection<Hero> heroes, CancellationToken ct = default);

    /// <summary>Heroes whose <c>name_norm</c> contains <paramref name="normalisedQuery"/>, ordered by name then id.</summary>
    Task<(IReadOnlyList<Hero> Heroes, int Total)> SearchAsync(string normalisedQuery, int offset, int limit, CancellationToken ct = default);

    Task<IReadOnlyList<Hero>> GetByIdsAsync(IReadOnlyCollection<int> ids, CancellationToken ct = default);

    Task<IReadOnlyList<Hero>> GetByFullNameKeyAsync(string fullNameKey, CancellationToken ct = default);

    Task<CatalogueStatus> GetStatusAsync(CancellationToken ct = default);
}

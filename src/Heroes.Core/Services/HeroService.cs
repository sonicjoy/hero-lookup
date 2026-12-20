using Heroes.Core.Mapping;
using Heroes.Core.Model;
using Heroes.Core.Storage;

namespace Heroes.Core.Services;

public sealed record HeroPage(IReadOnlyList<Hero> Heroes, int Total, int Page, CatalogueStatus Status)
{
    public int? NextPage => (long)Page * HeroService.PageSize < Total ? Page + 1 : null;
}

public sealed record HeroLookup(IReadOnlyList<Hero> Heroes, IReadOnlyList<int> NotFound, CatalogueStatus Status);

/// <summary>Every lookup, for both hosts. Depends only on <see cref="IHeroRepository"/>: lookups never call the API.</summary>
public sealed class HeroService(IHeroRepository repository)
{
    public const int PageSize = 20;
    public const int MaxQueryLength = 50;

    /// <summary>Name contains the query, both normalised; ordered by name then id; 20 to a page. An empty query lists everyone.</summary>
    public async Task<HeroPage> SearchAsync(string? query, int page, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        var capped = (query ?? "").Length > MaxQueryLength ? query![..MaxQueryLength] : query ?? "";
        // In long, so a huge page number gives an empty page instead of wrapping round to page 1.
        var offset = (int)Math.Min((long)(page - 1) * PageSize, int.MaxValue);
        var (heroes, total) = await repository.SearchAsync(HeroMapper.NormaliseName(capped), offset, PageSize, ct);
        return new HeroPage(heroes, total, page, await repository.GetStatusAsync(ct));
    }

    public async Task<HeroLookup> GetAsync(IReadOnlyCollection<int> ids, CancellationToken ct = default)
    {
        var heroes = await repository.GetByIdsAsync(ids, ct);
        var found = heroes.Select(h => h.Id).ToHashSet();
        return new HeroLookup(heroes, [.. ids.Distinct().Where(id => !found.Contains(id))], await repository.GetStatusAsync(ct));
    }

    /// <summary>Other records with the same non-null full name, by id.</summary>
    public async Task<IReadOnlyList<Hero>> SameFullNameAsync(Hero hero, CancellationToken ct = default) =>
        hero.FullNameKey is null ? [] : [.. (await repository.GetByFullNameKeyAsync(hero.FullNameKey, ct)).Where(h => h.Id != hero.Id)];
}

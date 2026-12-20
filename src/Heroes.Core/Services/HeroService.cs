using Heroes.Core.Mapping;
using Heroes.Core.Model;
using Heroes.Core.Storage;

namespace Heroes.Core.Services;

/// <summary>A stat filter for search (X-STAT): <paramref name="Stat"/> is one of <see cref="Powerstats.Names"/>.</summary>
public sealed record StatQuery(string Stat, int? Min = null, bool SortByStat = true);

public sealed record HeroPage(IReadOnlyList<Hero> Heroes, int Total, int Page, CatalogueStatus Status, int ExcludedUnknown = 0, int PageSize = HeroService.PageSize)
{
    public int? NextPage => (long)Page * PageSize < Total ? Page + 1 : null;
}

public sealed record HeroLookup(IReadOnlyList<Hero> Heroes, IReadOnlyList<int> NotFound, CatalogueStatus Status);

/// <summary>Every lookup, for both hosts. Depends only on <see cref="IHeroRepository"/>: lookups never call the API.</summary>
public sealed class HeroService(IHeroRepository repository)
{
    public const int PageSize = 20;
    public const int MaxQueryLength = 50;
    /// <summary>The web list's rows a page: names only, so a whole letter fits on one page. MCP keeps <see cref="PageSize"/>.</summary>
    public const int WebPageSize = 100;

    /// <summary>The same search with its own page size (the web list uses <see cref="WebPageSize"/>).</summary>
    public async Task<HeroPage> SearchAsync(string? query, int page, int pageSize, CancellationToken ct = default)
    {
        var (q, offset) = Window(query, ref page, pageSize);
        var (heroes, total) = await repository.SearchAsync(q, offset, pageSize, ct);
        return new HeroPage(heroes, total, page, await repository.GetStatusAsync(ct), PageSize: pageSize);
    }

    /// <summary>One letter group (<c>'a'</c>–<c>'z'</c>, or <c>'0'</c> for every other first character), ordered as search is.</summary>
    public async Task<HeroPage> ListByLetterAsync(char group, int page, int pageSize, CancellationToken ct = default)
    {
        var offset = Offset(ref page, pageSize);
        var (heroes, total) = await repository.SearchByLetterAsync(group, offset, pageSize, ct);
        return new HeroPage(heroes, total, page, await repository.GetStatusAsync(ct), PageSize: pageSize);
    }

    /// <summary>Heroes per letter group; groups with none are left out.</summary>
    public Task<IReadOnlyDictionary<char, int>> LetterCountsAsync(CancellationToken ct = default) => repository.LetterCountsAsync(ct);

    /// <summary>Name contains the query, both normalised; ordered by name then id; 20 to a page. An empty query lists everyone.</summary>
    public Task<HeroPage> SearchAsync(string? query, int page, CancellationToken ct = default) => SearchAsync(query, page, PageSize, ct);

    /// <summary>
    /// The same search with a stat: only heroes whose stat is known and at least <see cref="StatQuery.Min"/>, sorted by
    /// the stat descending (then name, then id) unless <see cref="StatQuery.SortByStat"/> is false. The query's matches
    /// whose stat is unknown are counted in <see cref="HeroPage.ExcludedUnknown"/>.
    /// </summary>
    public async Task<HeroPage> SearchByStatAsync(string? query, int page, StatQuery stat, CancellationToken ct = default)
    {
        var (q, offset) = Window(query, ref page, PageSize);
        var (heroes, total, excluded) = await repository.SearchByStatAsync(q, stat.Stat, stat.Min, stat.SortByStat, offset, PageSize, ct);
        return new HeroPage(heroes, total, page, await repository.GetStatusAsync(ct), excluded);
    }

    public Task<CatalogueStatus> StatusAsync(CancellationToken ct = default) => repository.GetStatusAsync(ct);

    /// <summary>The normalised query (capped at 50 characters) and the page's offset; a page below 1 becomes 1.</summary>
    static (string Query, int Offset) Window(string? query, ref int page, int pageSize)
    {
        var capped = (query ?? "").Length > MaxQueryLength ? query![..MaxQueryLength] : query ?? "";
        return (HeroMapper.NormaliseName(capped), Offset(ref page, pageSize));
    }

    /// <summary>The page's offset; a page below 1 becomes 1.</summary>
    static int Offset(ref int page, int pageSize)
    {
        page = Math.Max(1, page);
        // In long, so a huge page number gives an empty page instead of wrapping round to page 1.
        return (int)Math.Min((long)(page - 1) * pageSize, int.MaxValue);
    }

    /// <summary>Every stored hero, with <see cref="Hero.RawJson"/> empty: the squad's pool, for reading only.</summary>
    public Task<IReadOnlyList<Hero>> AllAsync(CancellationToken ct = default) => repository.GetAllAsync(ct);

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

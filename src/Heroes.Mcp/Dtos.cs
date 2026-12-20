using System.Text.Json.Serialization;
using Heroes.Core.Model;

namespace Heroes.Mcp;

// Results of the MCP tools (design: Reference, MCP contract). Serialised in snake_case; null is written as null.

/// <summary>One search hit. <c>stat_value</c> appears only when the search names a stat.</summary>
public sealed record HeroSummary(int Id, string Name, string? FullName, string? Publisher, string? Alignment, string FetchedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? StatValue = null);

public sealed record SearchResult(IReadOnlyList<HeroSummary> Heroes, int Page, int Total, int? NextPage, int ExcludedUnknown, CatalogueBlock Catalogue);

public sealed record PowerstatsDto(int? Intelligence, int? Strength, int? Speed, int? Durability, int? Power, int? Combat);

public sealed record HeroRef(int Id, string Name);

public sealed record HeroDto(
    int Id,
    string Name,
    string? FullName,
    string? Publisher,
    string? Alignment,
    string? Gender,
    string? Race,
    int? HeightCm,
    int? WeightKg,
    string? EyeColour,
    string? HairColour,
    PowerstatsDto Powerstats,
    string? ImageUrl,
    string FetchedAt,
    int AgeDays,
    bool Stale,
    IReadOnlyList<string> UnknownFields,
    IReadOnlyList<HeroRef> SameFullName);

public sealed record GetHeroResult(IReadOnlyList<HeroDto> Heroes, IReadOnlyList<int> NotFound, string ServerTime, CatalogueBlock Catalogue);

/// <summary>A squad member: <c>stats</c> holds the chosen stats only.</summary>
public sealed record SquadMemberDto(int Id, string Name, string? FullName, string? Publisher, IReadOnlyDictionary<string, int> Stats, string Reason, string FetchedAt);

/// <summary>For one chosen stat: the squad's best value and the squad's mean, to one decimal place.</summary>
public sealed record StatSummaryDto(int Best, double Average);

public sealed record SquadPoolDto(int Eligible, int LeftOutUnknown, int LeftOutAlignment, IReadOnlyList<string> LeftOutSameFullName);

public sealed record SquadResult(IReadOnlyList<SquadMemberDto> Squad, IReadOnlyDictionary<string, StatSummaryDto> PerStat, SquadPoolDto Pool, CatalogueBlock Catalogue);

/// <summary>The structured content of an error result. Codes: <c>catalogue_loading</c>, <c>invalid_argument</c>, <c>internal_error</c>.</summary>
public sealed record ToolError(string Code, string Message);

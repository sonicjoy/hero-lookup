using System.ComponentModel;
using Heroes.Core.Model;
using Heroes.Core.Services;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Heroes.Mcp;

public sealed partial class HeroTools
{
    [McpServerTool(Name = "build_squad", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(SquadResult))]
    [Description("Pick a squad of 1 to 10 heroes that is strong across the chosen stats: it starts from the best all-rounder, then adds whoever raises the squad's best value per stat the most." +
        " Heroes with any chosen stat unknown are left out and counted, and only one record per full name is picked (the others are listed). Each member comes with a one-line reason." + Notes)]
    public Task<CallToolResult> BuildSquad(
        [Description("Squad size, 1 to 10.")] int? size = null,
        [Description("1 to 6 distinct stat names, most important first: intelligence, strength, speed, durability, power, combat.")] string[]? stats = null,
        [Description("good, bad or neutral. Leave out for any alignment.")] string? alignment = null,
        CancellationToken ct = default) => Run(async () =>
    {
        if (size is null or < 1 or > SquadBuilder.MaxSize) return Error("invalid_argument", $"size must be 1 to {SquadBuilder.MaxSize}.");
        if (stats is null || stats.Length is < 1 or > 6 || stats.Distinct().Count() != stats.Length || !stats.All(Powerstats.Names.Contains))
            return Error("invalid_argument", $"stats must hold 1 to 6 distinct names from {string.Join(", ", Powerstats.Names)}.");
        if (alignment is not null && !SquadBuilder.Alignments.Contains(alignment)) return Error("invalid_argument", "alignment must be good, bad or neutral.");
        var status = await heroes.StatusAsync(ct);
        if (status.HeroesCached == 0) return CatalogueLoading();
        var squad = SquadBuilder.Build(await heroes.AllAsync(ct), new SquadRequest(size.Value, stats, alignment));
        var catalogue = Catalogue(status);
        var members = squad.Members.Select(m => new SquadMemberDto(m.Hero.Id, m.Hero.Name, m.Hero.FullName, m.Hero.Publisher,
            stats.ToDictionary(s => s, s => m.Hero.Stats[s]!.Value), m.Reason, Iso(m.Hero.FetchedAtMs))).ToList();
        var pool = new SquadPoolDto(squad.Pool.Eligible, squad.Pool.LeftOutUnknown, squad.Pool.LeftOutAlignment, squad.Pool.LeftOutSameFullName);
        var perStat = squad.PerStat.ToDictionary(p => p.Key, p => new StatSummaryDto(p.Value.Best, p.Value.Average));
        return Ok(new SquadResult(members, perStat, pool, catalogue), catalogue.Notice, squad.Members.Select(m => $"{m.Hero.Label}: {m.Reason}"));
    }, ct);
}

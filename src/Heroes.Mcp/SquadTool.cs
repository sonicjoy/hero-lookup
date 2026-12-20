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
        [Description("1 to 6 distinct stat names (intelligence, strength, speed, durability, power, combat), most important first.")] string[]? stats = null,
        [Description("One of the alignments (good, bad, neutral). Leave out for any alignment.")] string? alignment = null,
        CancellationToken ct = default) => Run(async () =>
    {
        if (size is null or < 1 or > SquadBuilder.MaxSize) return Error(ToolErrorCode.InvalidArgument, $"size must be 1 to {SquadBuilder.MaxSize}.");
        if (stats is null || stats.Length < 1 || stats.Distinct().Count() != stats.Length || !stats.All(Powerstats.Names.Contains))
            return Error(ToolErrorCode.InvalidArgument, $"stats must hold 1 to {Powerstats.Names.Length} distinct names from {string.Join(", ", Powerstats.Names)}.");
        if (alignment is not null && !Alignments.All.Contains(alignment)) return Error(ToolErrorCode.InvalidArgument, $"alignment must be one of {string.Join(", ", Alignments.All)}.");
        var status = await heroes.StatusAsync(ct);
        if (status.HeroesCached == 0) return CatalogueLoading();
        var squad = SquadBuilder.Build(await heroes.AllAsync(ct), new SquadRequest(size.Value, stats, alignment));
        var catalogue = Catalogue(status);
        var members = squad.Members.Select(m => new SquadMemberDto(m.Hero.Id, m.Hero.Name, m.Hero.FullName, m.Hero.Publisher,
            stats.ToDictionary(s => s, s => m.Hero.Stats[s]!.Value), m.Reason, Iso(m.Hero.FetchedAtMs))).ToList();
        return Ok(new SquadResult(members, squad.PerStat, squad.Pool, catalogue), catalogue.Notice, squad.Members.Select(m => $"{m.Hero.Label}: {m.Reason}"));
    }, ct);
}

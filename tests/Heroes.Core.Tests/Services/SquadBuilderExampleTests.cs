using Heroes.Core.Model;
using Heroes.Core.Services;

namespace Heroes.Core.Tests.Services;

public class SquadBuilderExampleTests
{
    static Hero H(int id, int? speed, int? intelligence, string? fullName = null, string? alignment = "good") =>
        TestHeroes.Make(id, "Hero" + id, fullName, stats: new Powerstats(intelligence, 50, speed, 50, 50, 50), alignment: alignment);

    // A is the best all-rounder; C and D are specialists who each lift one stat to the pool best; B is a weaker all-rounder.
    static readonly Hero A = H(1, 90, 90), B = H(2, 80, 85), C = H(3, 100, 10), D = H(4, 10, 100);
    static readonly SquadRequest SpeedThenIntelligence = new(3, ["speed", "intelligence"]);

    [Fact]
    public void OPT_SQUAD_StartsWithTheBestAverage_ThenAddsWhoeverRaisesTheScoreMost()
    {
        var squad = SquadBuilder.Build([B, D, C, A], SpeedThenIntelligence);
        // A (average 90) first. C and D each add 5 to the score, B adds 0; C and D tie on average, so the lower id, C.
        Assert.Equal([1, 3, 4], squad.Members.Select(m => m.Hero.Id));
    }

    [Fact]
    public void OPT_SQUAD_Reasons_NameTheFirstStatTheMemberIsBestAt_ElseTheAverage()
    {
        var reasons = SquadBuilder.Build([A, B, C, D], SpeedThenIntelligence).Members.ToDictionary(m => m.Hero.Id, m => m.Reason);
        Assert.Equal("average 90 across speed and intelligence", reasons[1]);
        Assert.Equal("speed 100, the squad's best", reasons[3]);
        Assert.Equal("intelligence 100, the squad's best", reasons[4]);
    }

    [Fact]
    public void OPT_SQUAD_OnceEveryStatIsAtItsPoolBest_FillsByAverage_AndRoundsTheReasonsAverage()
    {
        var squad = SquadBuilder.Build([A, B, C, D, H(5, 60, 60)], SpeedThenIntelligence with { Size = 4 });
        Assert.Equal(2, squad.Members[^1].Hero.Id);   // average 82.5 beats 60
        Assert.Equal("average 83 across speed and intelligence", squad.Members[^1].Reason);   // 82.5 rounds half away from zero
    }

    [Fact]
    public void OPT_SQUAD_PerStat_IsTheSquadsBestAndMean()
    {
        var perStat = SquadBuilder.Build([A, B, C, D], SpeedThenIntelligence).PerStat;
        Assert.Equal(["speed", "intelligence"], perStat.Keys);
        Assert.Equal(new StatSummary(100, 66.7), perStat["speed"]);   // (90 + 100 + 10) / 3
        Assert.Equal(new StatSummary(100, 66.7), perStat["intelligence"]);
    }

    [Fact]
    public void OPT_SQUAD_ASecondRecordOfAFullName_IsSkipped_AndListed()
    {
        var older = H(6, 95, 95, fullName: "Tony Stark");
        var newer = H(7, 85, 85, fullName: "tony  stark");   // the same key
        var squad = SquadBuilder.Build([older, newer, B], new SquadRequest(3, ["speed", "intelligence"]));
        Assert.Equal([6, 2], squad.Members.Select(m => m.Hero.Id));
        Assert.Equal([newer.Label], squad.Pool.LeftOutSameFullName);
        Assert.Equal(3, squad.Pool.Eligible);
    }

    [Fact]
    public void OPT_SQUAD_UnknownFullNames_AreNeverGrouped()
    {
        var squad = SquadBuilder.Build([H(8, 70, 70), H(9, 60, 60)], new SquadRequest(2, ["speed"]));
        Assert.Equal([8, 9], squad.Members.Select(m => m.Hero.Id));
        Assert.Empty(squad.Pool.LeftOutSameFullName);
    }

    [Fact]
    public void OPT_SQUAD_ThePool_LeavesOutUnknownStats_ThenOtherAlignments_AndCountsThem()
    {
        var pool = new[] { A, H(10, null, 99), H(11, 99, 99, alignment: "bad"), H(12, null, 50, alignment: "bad"), H(13, 99, 99, alignment: null) };
        var squad = SquadBuilder.Build(pool, new SquadRequest(10, ["speed", "intelligence"], "good"));
        Assert.Equal(new SquadPool(1, 2, 2, []), squad.Pool with { LeftOutSameFullName = [] });
        Assert.Empty(squad.Pool.LeftOutSameFullName);
        Assert.Equal([1], squad.Members.Select(m => m.Hero.Id));
    }

    [Fact]
    public void OPT_SQUAD_AnUnknownStatThatIsNotChosen_DoesNotLeaveTheHeroOut()
    {
        var hero = TestHeroes.Make(14, "Solo", stats: new Powerstats(null, null, 70, null, null, null));
        Assert.Equal([14], SquadBuilder.Build([hero], new SquadRequest(1, ["speed"])).Members.Select(m => m.Hero.Id));
    }

    [Fact]
    public void OPT_SQUAD_Reasons_SayJointBest_WhenAnotherMemberTies()
    {
        // Both hold speed 100; E's intelligence (100) is its own, so E names intelligence.
        var squad = SquadBuilder.Build([H(21, 100, 50), H(22, 100, 40), H(23, 60, 100)], new SquadRequest(3, ["speed", "intelligence"]));
        var reasons = squad.Members.ToDictionary(m => m.Hero.Id, m => m.Reason);
        Assert.Equal("speed 100, joint best", reasons[21]);
        Assert.Equal("speed 100, joint best", reasons[22]);
        Assert.Equal("intelligence 100, the squad's best", reasons[23]);
    }

    [Fact]
    public void OPT_SQUAD_Reasons_OneStat_GivesTheStatAndValue()
    {
        var squad = SquadBuilder.Build([H(31, 70, 50), H(32, 60, 50)], new SquadRequest(2, ["speed"]));
        Assert.Equal([31, 32], squad.Members.Select(m => m.Hero.Id));
        Assert.Equal("speed 60", squad.Members[1].Reason);   // one stat: nothing is averaged
    }

    [Fact]
    public void OPT_SQUAD_Reasons_AllSixStats_SayAllSixStats()
    {
        var strong = TestHeroes.Make(33, "Strong", stats: new Powerstats(80, 80, 80, 80, 80, 80));
        var weaker = TestHeroes.Make(34, "Weaker", stats: new Powerstats(70, 70, 70, 70, 70, 70));
        var squad = SquadBuilder.Build([strong, weaker], new SquadRequest(2, Powerstats.Names));
        Assert.Equal([33, 34], squad.Members.Select(m => m.Hero.Id));
        Assert.Equal("average 70 across all six stats", squad.Members[1].Reason);
    }

    [Fact]
    public void OPT_SQUAD_Reasons_AMemberPickedForABestThenBeaten_NamesTheStatsInRequestOrder()
    {
        static Hero Make(int id, int speed, int intelligence, int combat) =>
            TestHeroes.Make(id, "Hero" + id, stats: new Powerstats(intelligence, 50, speed, 50, 50, combat));
        var squad = SquadBuilder.Build([Make(41, 60, 60, 100), Make(42, 80, 80, 0), Make(43, 95, 0, 0), Make(44, 0, 95, 0)],
            new SquadRequest(4, ["speed", "intelligence", "combat"]));
        // #42 is picked for raising speed and intelligence to 80; #43 and #44 then beat it on both.
        Assert.Equal([41, 42, 43, 44], squad.Members.Select(m => m.Hero.Id));
        Assert.Equal("average 53 across speed, intelligence and combat", squad.Members[1].Reason);   // 160 / 3
    }

    [Fact]
    public void OPT_SQUAD_ZeroIsAKnownValue()
    {
        var squad = SquadBuilder.Build([H(15, 0, 0)], new SquadRequest(1, ["speed"]));
        Assert.Equal(1, squad.Pool.Eligible);
        Assert.Equal("speed 0, the squad's best", squad.Members[0].Reason);
    }

    [Fact]
    public void OPT_SQUAD_AnEmptyPool_GivesAnEmptySquad()
    {
        var squad = SquadBuilder.Build([], new SquadRequest(4, ["speed"]));
        Assert.Empty(squad.Members);
        Assert.Equal(0, squad.Pool.Eligible);
    }
}

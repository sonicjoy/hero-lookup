using System.Text.Json;
using Heroes.Core.Api;
using Heroes.Core.Mapping;
using Heroes.Core.Model;

namespace Heroes.Core.Tests.Mapping;

public class HeroMapperExampleTests
{
    const long Now = 1_766_000_000_000;
    static readonly Lazy<Dictionary<int, Hero>> Recorded = new(() =>
        RecordedFixtures.HeroesById().ToDictionary(kv => kv.Key, kv =>
        {
            using var doc = JsonDocument.Parse(kv.Value);
            return HeroMapper.Map(doc.RootElement, Now)!;
        }));

    static Hero H(int id) => Recorded.Value[id];

    [Fact]
    public void R1_3_Census_EveryRecordedHeroMaps()
    {
        Assert.Equal(732, Recorded.Value.Count);
        Assert.All(Recorded.Value, kv =>
        {
            Assert.NotNull(kv.Value);
            Assert.Equal(kv.Key, kv.Value.Id);
            Assert.False(string.IsNullOrWhiteSpace(kv.Value.Name));
            Assert.Equal(Now, kv.Value.FetchedAtMs);
            Assert.NotEqual(0, kv.Value.HeightCm);
            Assert.NotEqual(0, kv.Value.WeightKg);
        });
    }

    static JsonElement Pair(string metric) => JsonDocument.Parse(JsonSerializer.Serialize(new[] { "x", metric })).RootElement.Clone();

    [Theory]
    [InlineData("\u0663 cm")]           // an Arabic-Indic digit: \d would match it, decimal.Parse wouldn't
    [InlineData("\u0663\u0660 meters")]
    public void R1_3_NonAsciiDigits_GiveAnUnknownHeight_NotAnException(string metric) => Assert.Null(HeroMapper.HeightCm(Pair(metric)));

    [Theory]
    [InlineData("1,000,000,000,000,000,000,000,000,000,000,000,000,000 tons")]
    [InlineData("\u0663 kg")]
    public void R1_3_OverlongOrNonAsciiWeights_AreUnknown_NotAnException(string metric) => Assert.Null(HeroMapper.WeightKg(Pair(metric)));

    // Hero text is third-party data: a line break in a name must not start a new line in MCP text or a label.
    [Theory]
    [InlineData("Bat\nman", "Bat man")]
    [InlineData("Bat\r\nman", "Bat  man")]
    [InlineData("\tBatman\u0007", "Batman")]
    [InlineData("Bat\u2028man", "Bat man")]
    public void R3_1_ControlCharacters_BecomeSpaces(string raw, string expected) => Assert.Equal(expected, HeroMapper.Text(raw));

    [Fact]
    public void R3_1_OnlyControlCharacters_IsUnknown() => Assert.Null(HeroMapper.Text("\n\r\t"));

    [Fact]
    public void R1_3_ABadHeight_KeepsTheHero()
    {
        var json = RecordedFixtures.HeroesById()[1].Replace("\"203 cm\"", "\"\u0663 cm\"");
        using var doc = JsonDocument.Parse(json);
        var hero = HeroMapper.Map(doc.RootElement, Now);
        Assert.NotNull(hero);
        Assert.Null(hero.HeightCm);
        Assert.Equal(441, hero.WeightKg);
    }

    [Fact]
    public void R1_3_AHeight_ArrayOfOne_IsNull_Dagger198() => Assert.Null(H(198).HeightCm);

    [Fact]
    public void R1_3_ZeroCmAndZeroKg_AreNull_Stardust631()
    {
        Assert.Null(H(631).HeightCm);
        Assert.Null(H(631).WeightKg);
        Assert.Null(H(631).FullName);
    }

    [Fact]
    public void R1_3_StatsHaveNoCap_Stardust631() => Assert.Equal(110, H(631).Stats.Durability);

    [Fact]
    public void R1_3_ZeroStatIsARealValue_FranklinStorm270() => Assert.Equal(0, H(270).Stats.Power);

    [Fact]
    public void R1_3_KnownValues_ABomb1()
    {
        var h = H(1);
        Assert.Equal((203, 441), (h.HeightCm, h.WeightKg));
        Assert.Equal(("Male", "good", "Human", "Yellow", "No Hair"), (h.Gender, h.Alignment, h.Race, h.EyeColour, h.HairColour));
        Assert.Equal(new Powerstats(38, 100, 17, 80, 24, 64), h.Stats);
        Assert.Equal("Marvel Comics", h.Publisher);
        Assert.Equal("Richard Milhouse Jones", h.FullName);
    }

    [Fact]
    public void R1_3_UnknownStatsAreNull_NotZero()
    {
        var withNullStats = Recorded.Value.Values.Where(h => h.Stats.Intelligence is null).ToList();
        Assert.NotEmpty(withNullStats);
    }

    [Fact]
    public void R1_3_MetresAndTonnes_FromRecordedData()
    {
        var giants = Recorded.Value.Values.Where(h => h.HeightCm > 1000).ToList();
        Assert.Contains(giants, h => h.HeightCm == 3050);
        Assert.Contains(Recorded.Value.Values, h => h.WeightKg == 90_000_000);
    }

    [Theory]
    [InlineData("0 kg")]
    [InlineData("- kg")]
    [InlineData("null")]
    [InlineData("about 80 kg")]
    public void R1_3_UnparseableWeight_IsNull(string metric)
    {
        using var doc = JsonDocument.Parse($"""["0 lb", "{metric}"]""");
        Assert.Null(HeroMapper.WeightKg(doc.RootElement));
    }

    [Theory]
    [InlineData("-", null)]
    [InlineData("null", null)]
    [InlineData("NULL", null)]
    [InlineData("", null)]
    [InlineData("  Marvel Comics ", "Marvel Comics")]
    public void R1_3_UnknownText_IsNull(string input, string? expected) => Assert.Equal(expected, HeroMapper.Text(input));

    [Fact]
    public void R1_3_GenderAndAlignment_OutsideTheKnownValues_AreNull()
    {
        Assert.Contains(Recorded.Value.Values, h => h.Gender is null);
        Assert.Contains(Recorded.Value.Values, h => h.Alignment is null);
    }

    [Fact]
    public void XDUP_IronMan346_AndIronman732_ShareAFullNameKey()
    {
        Assert.Equal("tony stark", H(346).FullNameKey);
        Assert.Equal(H(346).FullNameKey, H(732).FullNameKey);
    }

    [Fact]
    public void XDUP_Batman69_AndBatman70_AreDifferentPeople()
    {
        Assert.Equal(H(69).NameNorm, H(70).NameNorm);
        Assert.NotEqual(H(69).FullNameKey, H(70).FullNameKey);
    }

    [Fact]
    public void XDUP_HankPym_HasFourRecords()
    {
        var pym = Recorded.Value.Values.Where(h => h.FullNameKey == "hank pym").Select(h => h.Id).Order().ToArray();
        Assert.Equal([30, 282, 292, 726], pym);
    }

    [Fact]
    public void XDUP_NameNorm_MakesSpiderManMatchSpiderMan() =>
        Assert.Equal(HeroMapper.NormaliseName("spider man"), HeroMapper.NormaliseName("Spider-Man"));

    [Fact]
    public void R1_3_SkippedWhenNoUsableIdOrName()
    {
        using var noId = JsonDocument.Parse("""{"name":"X"}""");
        using var badId = JsonDocument.Parse("""{"id":"abc","name":"X"}""");
        using var noName = JsonDocument.Parse("""{"id":"5","name":"-"}""");
        Assert.Null(HeroMapper.Map(noId.RootElement, Now));
        Assert.Null(HeroMapper.Map(badId.RootElement, Now));
        Assert.Null(HeroMapper.Map(noName.RootElement, Now));
    }

    [Fact]
    public void R1_3_RawJson_IsKept()
    {
        using var doc = JsonDocument.Parse(RecordedFixtures.HeroesById()[69]);
        Assert.Equal(doc.RootElement.GetRawText(), HeroMapper.Map(doc.RootElement, Now)!.RawJson);
    }
}

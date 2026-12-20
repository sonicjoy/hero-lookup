using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using CsCheck;
using Heroes.Core.Model;
using ModelContextProtocol.Protocol;

namespace Heroes.Mcp.Tests;

/// <summary>
/// Step 8 properties for <c>search_heroes</c> and <c>get_hero</c>, written from the design (MCP contract, Unknowns and data age).
/// Results are read by JSON property name from <see cref="CallToolResult.StructuredContent"/>, never through the DTO types,
/// so a naming mistake in the serialised contract fails here. Expected values come from <see cref="SeededDb.Heroes"/>.
/// </summary>
public sealed class ToolPropertyTests(SeededDb db) : IClassFixture<SeededDb>
{
    static readonly Regex Timestamp = new(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ$", RegexOptions.CultureInvariant);

    /// <summary>The nullable text fields of HeroDto, by JSON name, with the model value.</summary>
    static readonly (string Json, Func<Hero, string?> Get)[] TextFields =
    [
        ("full_name", h => h.FullName),
        ("publisher", h => h.Publisher),
        ("alignment", h => h.Alignment),
        ("gender", h => h.Gender),
        ("race", h => h.Race),
        ("eye_colour", h => h.EyeColour),
        ("hair_colour", h => h.HairColour),
    ];

    /// <summary>The nullable number fields of HeroDto outside <c>powerstats</c>, by JSON name.</summary>
    static readonly (string Json, Func<Hero, int?> Get)[] NumberFields =
    [
        ("height_cm", h => h.HeightCm),
        ("weight_kg", h => h.WeightKg),
    ];

    Dictionary<int, Hero> ById => db.Heroes.ToDictionary(h => h.Id);

    // ---------- generators ----------

    const string Punctuation = " -_.,'\"!?#&()/:;*+%$@~`^[]{}|\\<>=";

    /// <summary>Queries up to 50 characters: empty, substrings of real names (sometimes upper-cased), punctuation and letter noise.</summary>
    Gen<string> Query
    {
        get
        {
            var names = db.Heroes.Select(h => h.Name).ToArray();
            var substring =
                from name in Gen.OneOf(names)
                from start in Gen.Int[0, name.Length]
                from length in Gen.Int[0, Math.Min(50, name.Length - start)]
                from upper in Gen.Bool
                let s = name.Substring(start, length)
                select upper ? s.ToUpperInvariant() : s;
            var noise = Gen.String[Gen.Char[Punctuation + "abcdefghijklmnopqrstuvwxyzABCXYZ0123456789"], 0, 50];
            var punctuationOnly = Gen.String[Gen.Char[Punctuation], 1, 50];
            return Gen.Frequency((1, Gen.Const("")), (5, substring), (2, noise), (1, punctuationOnly));
        }
    }

    static readonly Gen<int> Page = Gen.Int[1, 3];

    static readonly Gen<int[]> IdSet = Gen.Int[1, 800].HashSet[1, 10].Select(s => s.ToArray());

    // ---------- R3.1: null stays null ----------

    [Fact]
    public async Task R3_1_GetHero_NullStaysNull_ForEverySeededHero()
    {
        foreach (var batch in db.Heroes.Chunk(10))
        {
            var heroes = HeroesById(Structured(await db.Tools.GetHero([.. batch.Select(h => h.Id)])));
            Assert.Equal(batch.Select(h => h.Id).Order(), heroes.Keys.Order());

            foreach (var model in batch)
            {
                var dto = heroes[model.Id];
                var expectedUnknown = new HashSet<string>();

                Assert.Equal(model.Name, Prop(dto, "name").GetString());
                foreach (var (json, get) in TextFields)
                    if (CheckText(dto, json, get(model), model.Id)) expectedUnknown.Add(json);
                foreach (var (json, get) in NumberFields)
                    if (CheckNumber(dto, json, get(model), model.Id)) expectedUnknown.Add(json);

                var stats = Prop(dto, "powerstats");
                Assert.Equal(JsonValueKind.Object, stats.ValueKind);
                foreach (var stat in Powerstats.Names)
                    if (CheckNumber(stats, stat, model.Stats[stat], model.Id)) expectedUnknown.Add(stat);

                // unknown_fields lists exactly the model's null fields. image_url is not in the model, so it may be listed only when it is null.
                var listed = Prop(dto, "unknown_fields").EnumerateArray().Select(e => e.GetString()!).ToList();
                Assert.Equal(listed.Count, listed.Distinct().Count());
                var listedSet = listed.ToHashSet();
                if (listedSet.Remove("image_url"))
                    Assert.Equal(JsonValueKind.Null, Prop(dto, "image_url").ValueKind);
                Assert.True(expectedUnknown.SetEquals(listedSet),
                    $"#{model.Id}: unknown_fields [{string.Join(", ", listed)}], expected [{string.Join(", ", expectedUnknown.Order())}]");
            }
        }
    }

    // ---------- R3.1: every hero has id and fetched_at ----------

    [Fact]
    public async Task R3_1_GetHero_EveryHeroHasIdAndFetchedAt_EqualToTheModel()
    {
        var byId = ById;
        foreach (var batch in db.Heroes.Chunk(10))
        {
            var result = Structured(await db.Tools.GetHero([.. batch.Select(h => h.Id)]));
            var serverTime = Prop(result, "server_time").GetString()!;
            Assert.Matches(Timestamp, serverTime);
            Assert.Equal(Iso(SeededDb.Now), serverTime);

            foreach (var dto in Prop(result, "heroes").EnumerateArray())
            {
                var model = byId[AssertId(dto)];
                AssertFetchedAt(dto, model);
                // Age and staleness follow from fetched_at and the fixed clock (Sweep:Ttl is 7 days).
                var age = SeededDb.Now - DateTimeOffset.FromUnixTimeMilliseconds(model.FetchedAtMs);
                Assert.Equal((int)age.TotalDays, Prop(dto, "age_days").GetInt32());
                Assert.Equal(age > TimeSpan.FromDays(7), Prop(dto, "stale").GetBoolean());
            }
        }
    }

    [Fact]
    public async Task R3_1_SearchHeroes_EveryHeroHasIdAndFetchedAt_AndTheModelsValues()
    {
        var byId = ById;
        await Gen.Select(Query, Page).SampleAsync(async (query, page) =>
        {
            var result = Structured(await db.Tools.SearchHeroes(query, page));
            foreach (var summary in Prop(result, "heroes").EnumerateArray())
            {
                var id = AssertId(summary);
                Assert.True(byId.TryGetValue(id, out var model), $"search returned #{id}, which is not in the cache");
                AssertFetchedAt(summary, model!);
                Assert.Equal(model!.Name, Prop(summary, "name").GetString());
                CheckText(summary, "full_name", model.FullName, id);
                CheckText(summary, "publisher", model.Publisher, id);
                CheckText(summary, "alignment", model.Alignment, id);
            }
        }, iter: 100, seed: "0Rk7vQ2mXw4b");
    }

    // ---------- R3.1: text and structure agree ----------

    [Fact]
    public async Task R3_1_SearchHeroes_TextContentAgreesWithStructuredResult()
    {
        await Gen.Select(Query, Page).SampleAsync(async (query, page) =>
        {
            var result = await db.Tools.SearchHeroes(query, page);
            AssertTextAgrees(result, $"query \"{query}\", page {page}", allowNotFoundLine: true, query);
        }, iter: 150, seed: "0Tz3pLc8Nq5e");
    }

    [Fact]
    public async Task R3_1_GetHero_TextContentAgreesWithStructuredResult()
    {
        await IdSet.SampleAsync(async ids =>
        {
            var result = await db.Tools.GetHero(ids);
            AssertTextAgrees(result, $"ids [{string.Join(",", ids)}]", allowNotFoundLine: false, query: null);
        }, iter: 100, seed: "0Gh6sWd1Ky9r");
    }

    // ---------- R3.1: found ids and not_found ----------

    [Fact]
    public async Task R3_1_GetHero_ReturnsFoundIds_AndListsTheRestAsNotFound()
    {
        var known = db.Heroes.Select(h => h.Id).ToHashSet();
        await IdSet.SampleAsync(async ids =>
        {
            var result = Structured(await db.Tools.GetHero(ids));
            var returned = Prop(result, "heroes").EnumerateArray().Select(AssertId).ToList();
            var notFound = Prop(result, "not_found").EnumerateArray().Select(e => e.GetInt32()).ToList();

            Assert.Equal(returned.Count, returned.Distinct().Count());
            Assert.Equal(notFound.Count, notFound.Distinct().Count());
            Assert.Equal(ids.Where(known.Contains).Order(), returned.Order());
            Assert.Equal(ids.Where(id => !known.Contains(id)).Order(), notFound.Order());
        }, iter: 200, seed: "0Nf4bYt2Ue8a");
    }

    // ---------- X-DUP: same_full_name ----------

    [Fact]
    public async Task XDUP_GetHero_SameFullName_ListsExactlyTheOtherRecordsWithTheSameKey()
    {
        var sawALink = false;
        foreach (var batch in db.Heroes.Chunk(10))
        {
            var heroes = HeroesById(Structured(await db.Tools.GetHero([.. batch.Select(h => h.Id)])));
            foreach (var model in batch)
            {
                var expected = model.FullNameKey is null
                    ? []
                    : db.Heroes.Where(h => h.Id != model.Id && h.FullNameKey == model.FullNameKey)
                               .Select(h => (h.Id, h.Name)).Order().ToList();
                var listed = Prop(heroes[model.Id], "same_full_name").EnumerateArray()
                    .Select(e => (AssertId(e), Prop(e, "name").GetString()!)).ToList();

                Assert.Equal(listed.Count, listed.Distinct().Count());
                Assert.Equal(expected, listed.Order().ToList());
                sawALink |= expected.Count > 0;
            }
        }
        Assert.True(sawALink, "the seeded data should hold at least one shared full name (Iron Man #346 and #732)");
    }

    // ---------- helpers ----------

    static JsonElement Structured(CallToolResult result)
    {
        Assert.NotEqual(true, result.IsError);
        Assert.True(result.StructuredContent.HasValue, "the result has no structured content");
        var root = result.StructuredContent!.Value;
        Assert.Equal(JsonValueKind.Object, root.ValueKind);
        return root;
    }

    static JsonElement Prop(JsonElement obj, string name)
    {
        Assert.True(obj.TryGetProperty(name, out var value), $"missing property \"{name}\" in {obj.GetRawText()}");
        return value;
    }

    static Dictionary<int, JsonElement> HeroesById(JsonElement result)
    {
        var heroes = Prop(result, "heroes");
        Assert.Equal(JsonValueKind.Array, heroes.ValueKind);
        return heroes.EnumerateArray().ToDictionary(AssertId);
    }

    static int AssertId(JsonElement obj)
    {
        var id = Prop(obj, "id");
        Assert.Equal(JsonValueKind.Number, id.ValueKind);
        Assert.True(id.TryGetInt32(out var value), $"id {id.GetRawText()} is not an integer");
        return value;
    }

    static void AssertFetchedAt(JsonElement obj, Hero model)
    {
        var fetchedAt = Prop(obj, "fetched_at");
        Assert.Equal(JsonValueKind.String, fetchedAt.ValueKind);
        Assert.Matches(Timestamp, fetchedAt.GetString()!);
        Assert.Equal(Iso(DateTimeOffset.FromUnixTimeMilliseconds(model.FetchedAtMs)), fetchedAt.GetString());
    }

    static string Iso(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>Checks a nullable text field against the model; returns true when it is unknown.</summary>
    static bool CheckText(JsonElement obj, string json, string? expected, int id)
    {
        var value = Prop(obj, json);
        if (expected is null)
        {
            Assert.True(value.ValueKind == JsonValueKind.Null, $"#{id} {json}: expected null, got {value.GetRawText()}");
            return true;
        }
        Assert.True(value.ValueKind == JsonValueKind.String && value.GetString() == expected,
            $"#{id} {json}: expected \"{expected}\", got {value.GetRawText()}");
        return false;
    }

    /// <summary>Checks a nullable number field against the model; an unknown must be JSON null, never 0. Returns true when unknown.</summary>
    static bool CheckNumber(JsonElement obj, string json, int? expected, int id)
    {
        var value = Prop(obj, json);
        if (expected is null)
        {
            Assert.True(value.ValueKind == JsonValueKind.Null, $"#{id} {json}: unknown, so expected null, got {value.GetRawText()}");
            return true;
        }
        Assert.True(value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n) && n == expected,
            $"#{id} {json}: expected {expected}, got {value.GetRawText()}");
        return false;
    }

    /// <summary>"Name, Full name, Publisher, #id", with null parts left out.</summary>
    static string Label(JsonElement hero)
    {
        string?[] parts =
        [
            Prop(hero, "name").GetString(),
            Prop(hero, "full_name").ValueKind == JsonValueKind.Null ? null : Prop(hero, "full_name").GetString(),
            Prop(hero, "publisher").ValueKind == JsonValueKind.Null ? null : Prop(hero, "publisher").GetString(),
            "#" + AssertId(hero).ToString(CultureInfo.InvariantCulture),
        ];
        return string.Join(", ", parts.Where(p => p is not null));
    }

    static void AssertTextAgrees(CallToolResult result, string input, bool allowNotFoundLine, string? query)
    {
        var root = Structured(result);
        var block = Assert.Single(result.Content);
        var text = Assert.IsType<TextContentBlock>(block).Text;
        var lines = text.Replace("\r\n", "\n").Split('\n');

        var notice = Prop(Prop(root, "catalogue"), "notice").GetString();
        Assert.False(string.IsNullOrEmpty(notice), $"{input}: catalogue.notice is empty");
        Assert.Equal(notice, lines[0]);

        var labels = Prop(root, "heroes").EnumerateArray().Select(Label).ToList();
        var rest = lines.Skip(1).ToList();
        if (labels.Count == 0 && allowNotFoundLine && rest.Count == 1)
        {
            // The design gives a "No hero matches" sentence but doesn't say whether MCP text carries it; allow only that line.
            Assert.StartsWith($"No hero matches \"{query}\".", rest[0]);
            return;
        }
        Assert.Equal(labels, rest);
    }
}

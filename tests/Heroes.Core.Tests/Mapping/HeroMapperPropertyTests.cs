using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using CsCheck;
using Heroes.Core.Api;
using Heroes.Core.Mapping;

namespace Heroes.Core.Tests.Mapping;

public class HeroMapperPropertyTests
{
    const long Now = 1_766_000_000_000;

    // Strings the API is known to send, mixed with arbitrary text.
    static readonly Gen<string> ApiText = Gen.OneOf(
        Gen.String,
        Gen.OneOf<string>("null", "NULL", "-", "", " ", "0", "0 cm", "0 kg", "Male", "female", "good", "BAD", "neutral",
            "203 cm", "30.5 meters", "441 kg", "90,000 tons", "18 tons", "Shaker Heights, Ohio", "110", "-5", "1e3", "12.5"));

    static readonly Gen<JsonNode?> AnyValue = Gen.Frequency(
        (6, ApiText.Select(s => (JsonNode?)JsonValue.Create(s))),
        (1, Gen.Int.Select(i => (JsonNode?)JsonValue.Create(i))),
        (1, Gen.Const((JsonNode?)null)),
        (1, Gen.Bool.Select(b => (JsonNode?)JsonValue.Create(b))));

    static readonly Gen<JsonNode?> TextArray = Gen.Frequency(
        (5, ApiText.Array[0, 3].Select(a => (JsonNode?)new JsonArray([.. a.Select(s => (JsonNode?)JsonValue.Create(s))]))),
        (1, AnyValue));

    static JsonObject Obj(params (string Key, JsonNode? Value)[] props)
    {
        var o = new JsonObject();
        foreach (var (k, v) in props) o[k] = v;
        return o;
    }

    /// <summary>A hero-shaped object whose every leaf may be any API-like text, any JSON value, or missing.</summary>
    static readonly Gen<string> HeroJson =
        Gen.Select(AnyValue.Array[13], TextArray, TextArray, AnyValue.Array[6], Gen.Bool)
           .Select((v, h, w, s, dropAppearance) =>
           {
               var hero = Obj(("id", v[0]), ("name", v[1]),
                   ("powerstats", Obj(("intelligence", s[0]), ("strength", s[1]), ("speed", s[2]), ("durability", s[3]), ("power", s[4]), ("combat", s[5]))),
                   ("biography", Obj(("full-name", v[2]), ("publisher", v[3]), ("alignment", v[4]))),
                   ("image", Obj(("url", v[5]))));
               if (!dropAppearance)
                   hero["appearance"] = Obj(("gender", v[6]), ("race", v[7]), ("height", h), ("weight", w), ("eye-color", v[8]), ("hair-color", v[9]));
               return hero.ToJsonString();
           });

    static readonly Gen<string> HeroWithValidId =
        Gen.Select(HeroJson, Gen.Int[1, 2000], Gen.String[1, 30]).Select((json, id, name) =>
        {
            var o = JsonNode.Parse(json)!.AsObject();
            o["id"] = id.ToString(CultureInfo.InvariantCulture);
            o["name"] = name;
            return o.ToJsonString();
        });

    [Fact]
    public void R1_3_Map_NeverThrows_OnAnyHeroShape() =>
        HeroJson.Sample(json =>
        {
            using var doc = JsonDocument.Parse(json);
            HeroMapper.Map(doc.RootElement, Now);
        }, iter: 2000, seed: "0dD4jG9Q0b0t");

    [Fact]
    public void R1_3_Envelope_NeverThrows_OnAnyBody() =>
        Gen.OneOf(Gen.String, HeroJson, HeroJson.Select(h => $$"""{"response":"success","results":[{{h}}]}"""))
           .Sample(body => { ApiEnvelope.Parse(body); }, iter: 2000, seed: "05tYFl2K1g3d");

    // An unknown is never a number: a height or weight is set only when the metric text is a positive amount in a known unit.
    [Fact]
    public void R1_3_UnknownIsNeverANumber() =>
        HeroWithValidId.Sample(json =>
        {
            using var doc = JsonDocument.Parse(json);
            var hero = HeroMapper.Map(doc.RootElement, Now);
            if (hero is null)
            {
                // Skipped only because the name is unknown text.
                Assert.Null(HeroMapper.Text(doc.RootElement.GetProperty("name").GetString()));
                return;
            }
            var appearance = doc.RootElement.TryGetProperty("appearance", out var a) ? a : default;
            if (hero.HeightCm is { } cm)
            {
                Assert.True(cm > 0);
                Assert.Matches(@"^\d+(\.\d+)? (cm|meters)$", MetricText(appearance, "height"));
            }
            if (hero.WeightKg is { } kg)
            {
                Assert.True(kg > 0);
                Assert.Matches(@"^[\d,]+(\.\d+)? (kg|tons)$", MetricText(appearance, "weight"));
            }
            foreach (var stat in new[] { hero.Stats.Intelligence, hero.Stats.Strength, hero.Stats.Speed, hero.Stats.Durability, hero.Stats.Power, hero.Stats.Combat })
                Assert.True(stat is null or >= 0);
            foreach (var text in new[] { hero.FullName, hero.Publisher, hero.Race, hero.EyeColour, hero.HairColour })
                Assert.True(text is null || (text.Trim().Length > 0 && text.Trim() != "-" && !text.Trim().Equals("null", StringComparison.OrdinalIgnoreCase)));
            Assert.Contains(hero.Gender, new[] { null, "Male", "Female" });
            Assert.Contains(hero.Alignment, new[] { null, "good", "bad", "neutral" });
        }, iter: 2000, seed: "0LHqzGfmTN7u");

    static string MetricText(JsonElement appearance, string field) =>
        appearance.ValueKind == JsonValueKind.Object && appearance.TryGetProperty(field, out var arr)
        && arr.ValueKind == JsonValueKind.Array && arr.GetArrayLength() == 2 && arr[1].ValueKind == JsonValueKind.String
            ? arr[1].GetString()! : "<no metric text>";

    [Fact]
    public void R1_3_MetresAndTonnes_ScaleToCentimetresAndKilograms() =>
        Gen.Select(Gen.Int[1, 99_999], Gen.Int[0, 9], Gen.Int[1, 99_999]).Sample((whole, tenth, tons) =>
        {
            var metres = whole + tenth / 10m;
            using var h = JsonDocument.Parse($"""["x", "{metres.ToString(CultureInfo.InvariantCulture)} meters"]""");
            Assert.Equal((int)Math.Round(metres * 100, MidpointRounding.AwayFromZero), HeroMapper.HeightCm(h.RootElement));

            using var w = JsonDocument.Parse($"""["x", "{tons.ToString("N0", CultureInfo.InvariantCulture)} tons"]""");
            Assert.Equal(tons * 1000, HeroMapper.WeightKg(w.RootElement));
        }, iter: 500, seed: "0Y5h2XU4pXAa");

    [Fact]
    public void XDUP_Normalisation_IsIdempotent() =>
        Gen.String.Sample(s =>
        {
            var norm = HeroMapper.NormaliseName(s);
            Assert.Equal(norm, HeroMapper.NormaliseName(norm));
            Assert.All(norm, c => Assert.True(char.IsLetterOrDigit(c) && !char.IsUpper(c)));
            var key = HeroMapper.FullNameKey(s);
            Assert.Equal(key, HeroMapper.FullNameKey(key));
            if (key is not null) Assert.Equal(key, key.Trim());
        }, iter: 2000, seed: "0aZ0F7Hj2uLm");
}

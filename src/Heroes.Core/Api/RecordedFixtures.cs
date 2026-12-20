using System.Reflection;
using System.Text.Json;

namespace Heroes.Core.Api;

/// <summary>The API responses recorded before the build, embedded in Core. Each file is the spike recording wrapper; <see cref="Body"/> returns its body.</summary>
public static class RecordedFixtures
{
    public static readonly string[] Letters = ["a", "o", "e", "i", "-", "u", "s", "q"];

    public static string LetterFile(string letter) => letter == "-" ? "search_dash.json" : $"search_{letter}.json";

    public static string Body(string fileName)
    {
        using var stream = typeof(RecordedFixtures).Assembly.GetManifestResourceStream($"Fixtures/{fileName}")
            ?? throw new FileNotFoundException($"No embedded fixture {fileName}");
        using var doc = JsonDocument.Parse(stream);
        return doc.RootElement.GetProperty("body").GetRawText();
    }

    /// <summary>Every hero in the union of the letter files, by id, as the flat /id body shape.</summary>
    public static IReadOnlyDictionary<int, string> HeroesById()
    {
        var byId = new SortedDictionary<int, string>();
        foreach (var letter in Letters)
        {
            using var doc = JsonDocument.Parse(Body(LetterFile(letter)));
            foreach (var hero in doc.RootElement.GetProperty("results").EnumerateArray())
            {
                var id = int.Parse(hero.GetProperty("id").GetString()!);
                using var flat = JsonDocument.Parse(FlatBody(hero));
                byId[id] = flat.RootElement.GetRawText();
            }
        }
        return byId;
    }

    static string FlatBody(JsonElement hero)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("response", "success");
            foreach (var p in hero.EnumerateObject()) p.WriteTo(w);
            w.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }
}

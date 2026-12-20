using System.Text.Json;

namespace Heroes.Mcp.Tests;

/// <summary>
/// A small JSON Schema checker for the keywords the tool schemas use: type (one or a list), properties, required,
/// items, anyOf, enum and local $ref. Unknown keywords are ignored. Returns the errors, with their paths.
/// </summary>
public static class MiniSchema
{
    public static List<string> Validate(JsonElement schema, JsonElement value) { var errors = new List<string>(); Check(schema, schema, value, "$", errors); return errors; }

    static void Check(JsonElement root, JsonElement schema, JsonElement value, string path, List<string> errors)
    {
        if (schema.ValueKind == JsonValueKind.True) return;
        if (schema.TryGetProperty("$ref", out var reference)) { Check(root, Resolve(root, reference.GetString()!), value, path, errors); return; }
        if (schema.TryGetProperty("anyOf", out var anyOf))
        {
            var branches = anyOf.EnumerateArray().Select(s => { var e = new List<string>(); Check(root, s, value, path, e); return e; }).ToList();
            if (branches.All(e => e.Count > 0)) errors.Add($"{path}: matches no anyOf branch ({string.Join("; ", branches.Select(e => e[0]))})");
        }
        if (schema.TryGetProperty("type", out var type))
        {
            var types = type.ValueKind == JsonValueKind.Array ? type.EnumerateArray().Select(t => t.GetString()!).ToList() : [type.GetString()!];
            if (!types.Any(t => Is(t, value))) { errors.Add($"{path}: is {value.ValueKind}, schema says {string.Join("|", types)}"); return; }
        }
        if (schema.TryGetProperty("enum", out var values) && !values.EnumerateArray().Any(v => v.GetRawText() == value.GetRawText()))
            errors.Add($"{path}: {value.GetRawText()} is not in the enum");
        if (value.ValueKind == JsonValueKind.Object)
        {
            if (schema.TryGetProperty("required", out var required))
                foreach (var name in required.EnumerateArray().Select(r => r.GetString()!))
                    if (!value.TryGetProperty(name, out _)) errors.Add($"{path}: required '{name}' is missing");
            if (schema.TryGetProperty("properties", out var properties))
                foreach (var p in properties.EnumerateObject())
                    if (value.TryGetProperty(p.Name, out var v)) Check(root, p.Value, v, $"{path}.{p.Name}", errors);
        }
        if (value.ValueKind == JsonValueKind.Array && schema.TryGetProperty("items", out var items))
        {
            var i = 0;
            foreach (var v in value.EnumerateArray()) Check(root, items, v, $"{path}[{i++}]", errors);
        }
    }

    static bool Is(string type, JsonElement v) => type switch
    {
        "object" => v.ValueKind == JsonValueKind.Object,
        "array" => v.ValueKind == JsonValueKind.Array,
        "string" => v.ValueKind == JsonValueKind.String,
        "integer" => v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out _),
        "number" => v.ValueKind == JsonValueKind.Number,
        "boolean" => v.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "null" => v.ValueKind == JsonValueKind.Null,
        _ => false,
    };

    static JsonElement Resolve(JsonElement root, string reference)
    {
        if (!reference.StartsWith('#')) throw new NotSupportedException($"non-local $ref {reference}");
        var node = root;
        foreach (var part in reference.TrimStart('#').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var key = part.Replace("~1", "/").Replace("~0", "~");
            node = node.ValueKind == JsonValueKind.Array ? node[int.Parse(key)] : node.GetProperty(key);
        }
        return node;
    }
}

public class MiniSchemaTests
{
    static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();

    // The checker itself must be able to fail, or a green schema test proves nothing.
    [Theory]
    [InlineData("""{"type":"object","required":["next_page"]}""", """{"nextPage":1}""")]
    [InlineData("""{"type":"object","properties":{"a":{"type":"integer"}}}""", """{"a":"x"}""")]
    [InlineData("""{"type":"object","properties":{"a":{"type":["string","null"]}}}""", """{"a":1}""")]
    [InlineData("""{"type":"object","anyOf":[{"required":["x"]},{"required":["y"]}]}""", """{"z":1}""")]
    [InlineData("""{"type":"array","items":{"$ref":"#/$defs/n"},"$defs":{"n":{"type":"integer"}}}""", """[1,"a"]""")]
    [InlineData("""{"type":"string","enum":["a","b"]}""", "\"c\"")]
    public void MiniSchema_Rejects(string schema, string value) => Assert.NotEmpty(MiniSchema.Validate(J(schema), J(value)));

    [Theory]
    [InlineData("""{"type":"object","required":["next_page"],"properties":{"next_page":{"type":["integer","null"]}}}""", """{"next_page":null}""")]
    [InlineData("""{"type":"object","anyOf":[{"required":["x"]},{"required":["y"]}]}""", """{"y":1}""")]
    public void MiniSchema_Accepts(string schema, string value) => Assert.Empty(MiniSchema.Validate(J(schema), J(value)));
}

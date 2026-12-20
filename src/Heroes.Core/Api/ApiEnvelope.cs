using System.Text.Json;

namespace Heroes.Core.Api;

/// <summary>What a superheroapi.com body says. Every error the spike saw came back as HTTP 200.</summary>
public abstract record Envelope
{
    public sealed record Heroes(IReadOnlyList<JsonElement> Items) : Envelope;
    public sealed record NotFound : Envelope;
    public sealed record Invalid : Envelope;
    public sealed record Denied : Envelope;
    public sealed record BadBody : Envelope;
}

public static class ApiEnvelope
{
    /// <summary>Reads a search or /id body. Never throws. The returned elements own a copy of the JSON.</summary>
    public static Envelope Parse(string? body)
    {
        JsonElement root;
        try
        {
            using var doc = JsonDocument.Parse(body ?? "");
            root = doc.RootElement.Clone();
        }
        catch (JsonException) { return new Envelope.BadBody(); }

        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("response", out var response) || response.ValueKind != JsonValueKind.String)
            return new Envelope.BadBody();

        if (response.GetString() == "error")
        {
            var error = root.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            return error switch
            {
                "character with given name not found" => new Envelope.NotFound(),
                "invalid id" => new Envelope.Invalid(),
                "access denied" => new Envelope.Denied(),
                _ => new Envelope.BadBody(),
            };
        }

        if (response.GetString() != "success") return new Envelope.BadBody();
        if (root.TryGetProperty("results", out var results))
            return results.ValueKind == JsonValueKind.Array ? new Envelope.Heroes([.. results.EnumerateArray()]) : new Envelope.BadBody();
        return root.TryGetProperty("id", out _) ? new Envelope.Heroes([root]) : new Envelope.BadBody();
    }
}

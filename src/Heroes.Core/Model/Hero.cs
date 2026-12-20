namespace Heroes.Core.Model;

/// <summary>Our own model of a hero. Every unknown value is null, never 0.</summary>
public sealed record Hero(
    int Id,
    string Name,
    string NameNorm,
    string? FullName,
    string? FullNameKey,
    string? Publisher,
    string? Alignment,
    string? Gender,
    string? Race,
    int? HeightCm,
    int? WeightKg,
    string? EyeColour,
    string? HairColour,
    Powerstats Stats,
    string RawJson,
    long FetchedAtMs)
{
    /// <summary>"Name, Full name, Publisher, #id", with unknown parts left out. Names repeat, so the id is always shown.</summary>
    public string Label => string.Join(", ", new[] { Name, FullName, Publisher }.Where(p => p is not null)) + $", #{Id}";
}

public sealed record Powerstats(int? Intelligence, int? Strength, int? Speed, int? Durability, int? Power, int? Combat)
{
    public static readonly string[] Names = ["intelligence", "strength", "speed", "durability", "power", "combat"];

    public int? this[string stat] => stat switch
    {
        "intelligence" => Intelligence,
        "strength" => Strength,
        "speed" => Speed,
        "durability" => Durability,
        "power" => Power,
        "combat" => Combat,
        _ => throw new ArgumentOutOfRangeException(nameof(stat), stat, "Unknown stat"),
    };
}

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Heroes.Core.Model;

namespace Heroes.Core.Mapping;

/// <summary>Maps one API hero to our model. Never throws; a value it can't parse becomes null.</summary>
public static partial class HeroMapper
{
    /// <summary>Returns null when the record has no usable id or name: the hero is skipped.</summary>
    public static Hero? Map(JsonElement hero, long fetchedAtMs)
    {
        try
        {
            if (hero.ValueKind != JsonValueKind.Object) return null;
            if (!int.TryParse(Str(hero, "id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return null;
            var name = Text(Str(hero, "name"));
            if (name is null) return null;

            var bio = Child(hero, "biography");
            var look = Child(hero, "appearance");
            var stats = Child(hero, "powerstats");
            var fullName = Text(Str(bio, "full-name"));

            return new Hero(
                id, name, NormaliseName(name), fullName, FullNameKey(fullName),
                Publisher: Text(Str(bio, "publisher")),
                Alignment: OneOf(Str(bio, "alignment"), "good", "bad", "neutral"),
                Gender: OneOf(Str(look, "gender"), "Male", "Female"),
                Race: Text(Str(look, "race")),
                HeightCm: HeightCm(Child(look, "height")),
                WeightKg: WeightKg(Child(look, "weight")),
                EyeColour: Text(Str(look, "eye-color")),
                HairColour: Text(Str(look, "hair-color")),
                Stats: new Powerstats(
                    Stat(Str(stats, "intelligence")), Stat(Str(stats, "strength")), Stat(Str(stats, "speed")),
                    Stat(Str(stats, "durability")), Stat(Str(stats, "power")), Stat(Str(stats, "combat"))),
                RawJson: hero.GetRawText(),
                FetchedAtMs: fetchedAtMs);
        }
        catch (Exception e) when (e is InvalidOperationException or FormatException or OverflowException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Lower-cased, with every character that isn't a letter or digit removed.</summary>
    public static string NormaliseName(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var c in name.ToLowerInvariant())
            if (char.IsLetterOrDigit(c) && !char.IsUpper(c)) sb.Append(c);
        return sb.ToString();
    }

    /// <summary>The full name lower-cased with whitespace collapsed; null when the full name is unknown.</summary>
    public static string? FullNameKey(string? fullName)
    {
        var text = Text(fullName);
        return text is null ? null : Whitespace().Replace(text.ToLowerInvariant(), " ").Trim() is { Length: > 0 } key ? key : null;
    }

    /// <summary>The metric element of <c>[imperial, metric]</c>: "N cm" or "N meters". "0 cm", any other form, or an array that isn't 2 long → null.</summary>
    public static int? HeightCm(JsonElement heightArray) => Metric(heightArray) is { } m ? m switch
    {
        _ when CmForm().Match(m) is { Success: true } x => Positive(Dec(x.Groups[1].Value)),
        _ when MetresForm().Match(m) is { Success: true } x => Positive(Dec(x.Groups[1].Value) * 100),
        _ => null,
    } : null;

    /// <summary>"N kg" → N; "N tons" → N×1000 with commas stripped. "0 kg" or any other form → null.</summary>
    public static int? WeightKg(JsonElement weightArray) => Metric(weightArray) is { } m ? m switch
    {
        _ when KgForm().Match(m) is { Success: true } x => Positive(Dec(x.Groups[1].Value)),
        _ when TonsForm().Match(m) is { Success: true } x => Positive(Dec(x.Groups[1].Value) * 1000),
        _ => null,
    } : null;

    /// <summary>Integer text → int, with no cap; "0" is a real value. Anything else → null.</summary>
    public static int? Stat(string? text) =>
        Text(text) is { } t && int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>
    /// <c>null</c>, <c>""</c>, <c>"-"</c> and <c>"null"</c> (any case) → null; otherwise the trimmed text, with control
    /// characters and line breaks made spaces (hero text is third-party data: it must not start a line of its own).
    /// </summary>
    public static string? Text(string? value)
    {
        var t = value is null ? null : new string([.. value.Select(c => char.IsControl(c) || c is '\u2028' or '\u2029' ? ' ' : c)]).Trim();
        return string.IsNullOrEmpty(t) || t == "-" || t.Equals("null", StringComparison.OrdinalIgnoreCase) ? null : t;
    }

    static string? OneOf(string? value, params string[] allowed) =>
        Text(value) is { } t ? allowed.FirstOrDefault(a => a.Equals(t, StringComparison.OrdinalIgnoreCase)) : null;

    static string? Metric(JsonElement array) =>
        array.ValueKind == JsonValueKind.Array && array.GetArrayLength() == 2 && array[1].ValueKind == JsonValueKind.String
            ? array[1].GetString()!.Trim() : null;

    static decimal? Dec(string digits) =>
        decimal.TryParse(digits.Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : null;

    static int? Positive(decimal? maybe)
    {
        if (maybe is not { } value) return null;
        if (value <= 0 || value > int.MaxValue) return null;
        var rounded = (int)Math.Round(value, MidpointRounding.AwayFromZero);
        return rounded > 0 ? rounded : null;
    }

    static JsonElement Child(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var v) ? v : default;

    static string? Str(JsonElement parent, string name) =>
        Child(parent, name) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;

    [GeneratedRegex(@"\s+")] private static partial Regex Whitespace();
    [GeneratedRegex(@"^([0-9]{1,9}(?:\.[0-9]{1,6})?) cm$")] private static partial Regex CmForm();
    [GeneratedRegex(@"^([0-9]{1,9}(?:\.[0-9]{1,6})?) meters$")] private static partial Regex MetresForm();
    [GeneratedRegex(@"^([0-9]{1,9}(?:\.[0-9]{1,6})?) kg$")] private static partial Regex KgForm();
    [GeneratedRegex(@"^((?:[0-9]{1,3}(?:,[0-9]{3}){1,2}|[0-9]{1,9})(?:\.[0-9]{1,6})?) tons$")] private static partial Regex TonsForm();
}

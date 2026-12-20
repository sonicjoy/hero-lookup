using System.Text.Json;
using System.Text.RegularExpressions;

namespace Heroes.Core.Images;

/// <summary>akabab's <c>.backup/images/lg</c> files by hero id, from the folder listing recorded before the build.</summary>
public static partial class ImageIndex
{
    public const string BaseUrl = "https://raw.githubusercontent.com/akabab/superhero-api/master/.backup/images/lg/";

    static readonly Lazy<IReadOnlyDictionary<int, string>> Files = new(Load);

    /// <summary>The file for an id, or null when the folder has none.</summary>
    public static string? FileFor(int id) => Files.Value.TryGetValue(id, out var file) ? file : null;

    /// <summary>The image URL for an id, the file name escaped; null when the folder has no file.</summary>
    public static string? UrlFor(int id) => FileFor(id) is { } file ? BaseUrl + Uri.EscapeDataString(file) : null;

    static IReadOnlyDictionary<int, string> Load()
    {
        using var stream = typeof(ImageIndex).Assembly.GetManifestResourceStream("Images/images-lg.json")
            ?? throw new FileNotFoundException("No embedded image index");
        var names = JsonSerializer.Deserialize<string[]>(stream) ?? [];
        var byId = new Dictionary<int, string>();
        foreach (var name in names.Order(StringComparer.Ordinal))
            if (IdPrefix().Match(name) is { Success: true } m && int.TryParse(m.Groups[1].Value, out var id))
                byId.TryAdd(id, name);
        return byId;
    }

    [GeneratedRegex(@"^([0-9]+)-")] private static partial Regex IdPrefix();
}

using System.Text.RegularExpressions;

namespace Heroes.Web;

/// <summary>Kestrel listens on localhost only: any configured URL with another host fails startup.</summary>
public static partial class LocalhostOnly
{
    static readonly string[] Allowed = ["localhost", "127.0.0.1", "[::1]"];

    public static void Check(string? urls)
    {
        foreach (var url in (urls ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var host = Host().Match(url) is { Success: true } m ? m.Groups[1].Value : url;
            if (!Allowed.Contains(host, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Heroes.Web listens on localhost only; '{url}' is not a local address.");
        }
    }

    [GeneratedRegex(@"^[a-zA-Z]+://(\[[^\]]*\]|[^:/]+)")] private static partial Regex Host();
}

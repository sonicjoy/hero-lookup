using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace Heroes.Web;

/// <summary>
/// Kestrel listens on localhost only. Every way configuration can give Kestrel an address is checked before anything
/// binds, and the addresses actually bound are checked again after start, so a route missed here still stops the app.
/// </summary>
public static partial class LocalhostOnly
{
    /// <summary>A URL whose host is <c>localhost</c> or a loopback IP. Wildcards (<c>*</c>, <c>+</c>, 0.0.0.0, [::]) are not.</summary>
    public static bool IsLocal(string address)
    {
        var host = Host().Match(address) is { Success: true } m ? m.Groups[1].Value.Trim('[', ']') : address;
        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || (IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip));
    }

    /// <summary>Before start: <c>urls</c>, every <c>Kestrel:Endpoints:*:Url</c>, and <c>HTTP_PORTS</c>/<c>HTTPS_PORTS</c> (which bind every interface).</summary>
    public static void Check(IConfiguration configuration)
    {
        foreach (var url in (configuration[WebHostDefaults.ServerUrlsKey] ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            Require(url);
        foreach (var endpoint in configuration.GetSection("Kestrel:Endpoints").GetChildren())
            if (endpoint["Url"] is { } url) Require(url);
        foreach (var key in new[] { "HTTP_PORTS", "HTTPS_PORTS" })
            if (!string.IsNullOrWhiteSpace(configuration[key]))
                throw new InvalidOperationException($"Heroes.Web listens on localhost only; {key} binds every interface. Use urls=http://localhost:<port> instead.");
    }

    /// <summary>After start: the addresses the server really bound.</summary>
    public static void CheckBound(IServer server)
    {
        foreach (var address in server.Features.Get<IServerAddressesFeature>()?.Addresses ?? [])
            Require(address);
    }

    static void Require(string url)
    {
        if (!IsLocal(url)) throw new InvalidOperationException($"Heroes.Web listens on localhost only; '{url}' is not a local address.");
    }

    [GeneratedRegex(@"^[a-zA-Z]+://(\[[^\]]*\]|[^:/]+)")] private static partial Regex Host();
}

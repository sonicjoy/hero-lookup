namespace Heroes.Core.Api;

/// <summary>The <c>SuperheroApi</c> settings. Only Heroes.Web binds them.</summary>
public sealed class SuperheroApiOptions
{
    public const string Section = "SuperheroApi";
    public const string FixturesSentinelToken = "SENTINEL-TOKEN-7f3c9a1e";

    /// <summary><c>Fixtures</c> (the default everywhere) or <c>Live</c>, which must be set explicitly.</summary>
    public string Mode { get; set; } = "Fixtures";
    public string? Token { get; set; }
    /// <summary><c>none</c>, <c>timeout</c>, <c>error_body</c>, <c>bad_json</c>, <c>html</c>, <c>http_429</c>, <c>http_503</c> or <c>access_denied</c>.</summary>
    public string Fault { get; set; } = "none";

    public bool IsLive => string.Equals(Mode, "Live", StringComparison.OrdinalIgnoreCase);

    /// <summary>The token to send: the configured one, or the sentinel in Fixtures mode. Null in Live mode with no token.</summary>
    public string? EffectiveToken => !string.IsNullOrWhiteSpace(Token) ? Token : IsLive ? null : FixturesSentinelToken;

    public static readonly string[] Faults = ["none", "timeout", "error_body", "bad_json", "html", "http_429", "http_503", "access_denied"];
}

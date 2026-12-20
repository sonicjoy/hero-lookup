using System.Net;
using System.Text;

namespace Heroes.Core.Api;

/// <summary>Builds the handler chain: Timeout → Token → Fault/Fixture (Fixtures mode) or the real handler (Live mode).</summary>
public static class HeroApiHttp
{
    /// <summary>The path segment before the token. The API moved here from <c>superheroapi.com/api/</c>, which now redirects (2026-12-20).</summary>
    public const string ApiSegment = "api.php";
    public static readonly Uri BaseAddress = new("https://www.superheroapi.com/" + ApiSegment + "/");
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    public const string UserAgent = "hero-lookup/1.0";

    /// <summary>No redirects: a redirect is an upstream request nobody reserved, and could carry the token to another host. A 3xx is <c>http_other</c>.</summary>
    public static SocketsHttpHandler LiveHandler() => new() { PooledConnectionLifetime = TimeSpan.FromMinutes(5), AllowAutoRedirect = false };

    /// <summary>No IHttpClientFactory, so no HttpClient logging handlers ever see the token.</summary>
    public static HttpClient CreateClient(SuperheroApiOptions options, TimeProvider time, HttpMessageHandler? live = null)
    {
        HttpMessageHandler inner = options.IsLive
            ? live ?? LiveHandler()
            : new FaultFixtureHandler(options.Fault, time);
        var chain = new TimeoutHandler(time) { InnerHandler = new TokenHandler(options.EffectiveToken ?? "") { InnerHandler = inner } };
        var client = new HttpClient(chain) { BaseAddress = BaseAddress, Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        // The API redirects requests that carry no User-Agent (live run 2026-12-20: 302); these match what the spike sent.
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return client;
    }
}

/// <summary>Cancels the call after 10 s on <see cref="TimeProvider"/>, and reports it as <see cref="TimeoutException"/>.</summary>
public sealed class TimeoutHandler(TimeProvider time) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var timer = new CancellationTokenSource(HeroApiHttp.Timeout, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timer.Token);
        try
        {
            var response = await base.SendAsync(request, linked.Token);
            await response.Content.LoadIntoBufferAsync(linked.Token);
            return response;
        }
        catch (OperationCanceledException) when (timer.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new TimeoutException("The API call timed out.");
        }
    }
}

/// <summary>The only code that sees the token: inserts it after <c>/api.php/</c> and restores the token-free URI in <c>finally</c>.</summary>
public sealed class TokenHandler(string token) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var original = request.RequestUri!;
        var relative = HeroApiHttp.BaseAddress.MakeRelativeUri(original).OriginalString;
        request.RequestUri = new Uri(HeroApiHttp.BaseAddress, Uri.EscapeDataString(token) + "/" + relative);
        try
        {
            var response = await base.SendAsync(request, ct);
            // A redirect target may echo the token; replace it here, the only place that knows it, so the client can log it.
            // Matched case-insensitively, plain and escaped; a target that no longer parses afterwards is dropped.
            if (response.Headers.Location is { } location && token.Length > 0)
            {
                var redacted = location.OriginalString
                    .Replace(Uri.EscapeDataString(token), "REDACTED", StringComparison.OrdinalIgnoreCase)
                    .Replace(token, "REDACTED", StringComparison.OrdinalIgnoreCase);
                response.Headers.Location = Uri.TryCreate(redacted, UriKind.RelativeOrAbsolute, out var safe) ? safe : null;
            }
            return response;
        }
        finally
        {
            request.RequestUri = original;
        }
    }
}

/// <summary>
/// Fixtures mode: checks the token is the sentinel, applies <c>SuperheroApi:Fault</c>, then serves the recorded bodies.
/// Routes match the path after <c>/api.php/{token}/</c>.
/// </summary>
public sealed class FaultFixtureHandler : HttpMessageHandler
{
    readonly string fault;
    readonly TimeProvider time;
    readonly Lazy<IReadOnlyDictionary<int, string>> heroes = new(RecordedFixtures.HeroesById);

    public FaultFixtureHandler(string fault, TimeProvider time)
    {
        if (!SuperheroApiOptions.Faults.Contains(fault))
            throw new InvalidOperationException($"SuperheroApi:Fault must be one of {string.Join(", ", SuperheroApiOptions.Faults)}.");
        (this.fault, this.time) = (fault, time);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var segments = request.RequestUri!.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToArray();
        if (segments is not [HeroApiHttp.ApiSegment, var token, .. var rest] || rest.Length == 0)
            throw new InvalidOperationException("Fixtures: unexpected path shape.");
        if (token != SuperheroApiOptions.FixturesSentinelToken)
            return Ok(RecordedFixtures.Body("bad_token.json"));

        switch (fault)
        {
            case "timeout":
                await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, time, ct);
                break;
            case "error_body": return Ok("""{"response":"error","error":"unexpected"}""");
            case "bad_json": return Ok("""{"response":"succ""");
            case "html": return Ok("<html><body><h1>Just a moment...</h1></body></html>");
            case "http_429": return new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            case "http_503": return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            case "access_denied": return Ok(RecordedFixtures.Body("bad_token.json"));
        }

        return rest switch
        {
            ["search", var letter] when RecordedFixtures.Letters.Contains(letter) => Ok(RecordedFixtures.Body(RecordedFixtures.LetterFile(letter))),
            [var id] when int.TryParse(id, out var n) => Ok(heroes.Value.TryGetValue(n, out var body) ? body : RecordedFixtures.Body("id_0_invalid.json")),
            _ => throw new InvalidOperationException("Fixtures: no recorded response for this path."),
        };
    }

    static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}

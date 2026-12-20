using System.Net;
using CsCheck;
using Heroes.Core.Api;
using Heroes.Core.Budget;
using Heroes.Core.Storage;
using Microsoft.Extensions.Time.Testing;

namespace Heroes.Core.Tests.Api;

public class HeroApiClientTests
{
    const string Sentinel = "SENTINEL-TOKEN-7f3c9a1e";
    static readonly DateTimeOffset T0 = new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);

    sealed class Rig : IDisposable
    {
        readonly TempDb db = new();
        public FakeTimeProvider Clock { get; } = new(T0);
        public ListLogger Logs { get; } = new();
        public SqliteConnectionFactory Connections { get; }
        public SqliteRequestBudget Budget { get; }
        public HeroApiClient Client { get; }

        public Rig(SuperheroApiOptions options, HttpMessageHandler? live = null)
        {
            Connections = new SqliteConnectionFactory(db.DbPath);
            SchemaInitializer.Initialize(Connections);
            Budget = new SqliteRequestBudget(Connections, Clock);
            Client = new HeroApiClient(HeroApiHttp.CreateClient(options, Clock, live), options, Budget, Clock, Logs.For<HeroApiClient>());
        }

        public static Rig Fixtures(string fault = "none", string? token = Sentinel) => new(new SuperheroApiOptions { Mode = "Fixtures", Token = token, Fault = fault });

        /// <summary>Runs a call, advancing the fake clock so the 10 s timeout can fire.</summary>
        public async Task<ApiResult> Call(Func<IHeroApiClient, Task<ApiResult>> call)
        {
            var task = call(Client);
            for (var i = 0; i < 40 && !task.IsCompleted; i++)
            {
                await Task.Delay(5);
                Clock.Advance(TimeSpan.FromSeconds(1));
            }
            return await task;
        }

        public long Rows(string? outcome = null)
        {
            using var c = Connections.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = outcome is null ? "SELECT COUNT(*) FROM api_calls;" : "SELECT COUNT(*) FROM api_calls WHERE outcome = $o;";
            cmd.Parameters.AddWithValue("$o", outcome ?? "");
            return (long)cmd.ExecuteScalar()!;
        }

        public void Dispose() => db.Dispose();
    }

    static Type Expected(string fault) => fault switch
    {
        "access_denied" => typeof(ApiResult.Denied),
        _ => typeof(ApiResult.Failed),
    };

    static string? ExpectedKind(string fault) => fault switch
    {
        "timeout" => "timeout",
        "error_body" or "bad_json" or "html" => "bad_body",
        "http_429" => "http_429",
        "http_503" => "http_503",
        _ => null,
    };

    // Property: every Fault value except none maps to the result in Reference, the client never throws,
    // and (S2) the sentinel token appears in no log line, exception or result.
    [Fact]
    public async Task R1_5_R1_6_EveryFault_MapsToItsResult_AndTheTokenAppearsNowhere()
    {
        var faults = SuperheroApiOptions.Faults.Where(f => f != "none").ToArray();
        var call = Gen.OneOf(
            Gen.OneOf(RecordedFixtures.Letters).Select(l => (Search: true, Letter: l, Id: 0)),
            Gen.Int[0, 800].Select(id => (Search: false, Letter: "", Id: id)));
        await Gen.Select(Gen.OneOf(faults), call).SampleAsync(async (fault, c) =>
        {
            using var rig = Rig.Fixtures(fault);
            var result = await rig.Call(api => c.Search ? api.SearchAsync(c.Letter) : api.GetAsync(c.Id));

            Assert.IsType(Expected(fault), result);
            if (ExpectedKind(fault) is { } kind) Assert.Equal(kind, ((ApiResult.Failed)result).Kind);
            Assert.Equal(1, rig.Rows());
            Assert.DoesNotContain(Sentinel, rig.Logs.All);
            Assert.DoesNotContain(Sentinel, result.ToString());
        }, iter: 60, seed: "0Mx2fZq8bR1c");
    }

    [Fact]
    public async Task R1_1_Search_ReturnsMappedHeroes()
    {
        using var rig = Rig.Fixtures();
        var found = Assert.IsType<ApiResult.Found>(await rig.Call(api => api.SearchAsync("a")));
        Assert.Equal(481, found.Heroes.Count);
        Assert.Equal(1, rig.Rows("ok"));
    }

    [Fact]
    public async Task R1_1_Get_ReturnsOneHero()
    {
        using var rig = Rig.Fixtures();
        var found = Assert.IsType<ApiResult.Found>(await rig.Call(api => api.GetAsync(69)));
        Assert.Equal(("Batman", "Terry McGinnis"), (found.Heroes[0].Name, found.Heroes[0].FullName));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(733)]
    public async Task R1_1_Get_UnknownId_IsInvalid(int id)
    {
        using var rig = Rig.Fixtures();
        Assert.IsType<ApiResult.Invalid>(await rig.Call(api => api.GetAsync(id)));
        Assert.Equal(1, rig.Rows("invalid"));
    }

    [Fact]
    public async Task R1_6_FixturesMode_IgnoresAConfiguredToken_AndSendsTheSentinel()
    {
        // A real token in user secrets must not reach the fixture handler: Fixtures mode always uses the sentinel.
        using var rig = Rig.Fixtures(token: "a-real-looking-token");
        Assert.IsType<ApiResult.Found>(await rig.Call(api => api.GetAsync(1)));
    }

    [Fact]
    public async Task R1_6_FixtureHandler_AnswersAWrongTokenWithAccessDenied()
    {
        var handler = new TokenHandler("not-the-sentinel") { InnerHandler = new FaultFixtureHandler("none", TimeProvider.System) };
        using var http = new HttpClient(handler) { BaseAddress = HeroApiHttp.BaseAddress };
        var body = await http.GetStringAsync("search/a");
        Assert.IsType<Envelope.Denied>(ApiEnvelope.Parse(body));
    }

    [Fact]
    public void R1_2_LiveHandler_FollowsNoRedirects()
    {
        // A redirect would be an extra upstream request that was never reserved, and could carry the token to another host.
        using var handler = HeroApiHttp.LiveHandler();
        Assert.False(handler.AllowAutoRedirect);
    }

    [Fact]
    public async Task R1_6_FixturesWithNoToken_UsesTheFixturesSentinel()
    {
        using var rig = Rig.Fixtures(token: null);
        Assert.IsType<ApiResult.Found>(await rig.Call(api => api.GetAsync(1)));
    }

    [Fact]
    public async Task R1_6_LiveWithNoToken_IsDenied_WithoutACall()
    {
        var live = new Recorder(HttpStatusCode.OK, "{}");
        using var rig = new Rig(new SuperheroApiOptions { Mode = "Live", Token = null }, live);
        Assert.IsType<ApiResult.Denied>(await rig.Call(api => api.SearchAsync("a")));
        Assert.Equal(0, rig.Rows());
        Assert.Empty(live.Uris);
    }

    [Fact]
    public async Task R1_2_BudgetRefusal_MakesNoCall()
    {
        var live = new Recorder(HttpStatusCode.OK, """{"response":"success","results":[]}""");
        using var rig = new Rig(new SuperheroApiOptions { Mode = "Live", Token = Sentinel }, live);
        for (var i = 0; i < 10; i++) await rig.Call(api => api.SearchAsync("q"));
        var refused = Assert.IsType<ApiResult.Refused>(await rig.Call(api => api.SearchAsync("q")));
        Assert.Equal("minute", refused.Window);
        Assert.Equal(10, live.Uris.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "http_other")]
    [InlineData(HttpStatusCode.InternalServerError, "http_other")]
    [InlineData(HttpStatusCode.TooManyRequests, "http_429")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "http_503")]
    public async Task R1_5_NonOkStatus_IsFailed(HttpStatusCode status, string kind)
    {
        using var rig = new Rig(new SuperheroApiOptions { Mode = "Live", Token = Sentinel }, new Recorder(status, "nope"));
        Assert.Equal(kind, Assert.IsType<ApiResult.Failed>(await rig.Call(api => api.GetAsync(1))).Kind);
        Assert.Equal(1, rig.Rows(kind));
    }

    [Fact]
    public async Task R1_5_AnOtherStatus_IsLoggedWithItsNumber_NeverTheToken()
    {
        // Any status that isn't 200, 429 or 503 is http_other; the log line names the number so a live failure can be diagnosed.
        await Gen.Int[300, 599].Where(s => s is not 429 and not 503).SampleAsync(async code =>
        {
            using var rig = new Rig(new SuperheroApiOptions { Mode = "Live", Token = Sentinel }, new Recorder((HttpStatusCode)code, $"see /api/{Sentinel}/"));
            Assert.Equal("http_other", Assert.IsType<ApiResult.Failed>(await rig.Call(api => api.SearchAsync("a"))).Kind);
            Assert.Equal(1, rig.Rows("http_other"));
            Assert.Contains($"http_other ({code})", rig.Logs.All);
            Assert.DoesNotContain(Sentinel, rig.Logs.All);
        }, iter: 40, seed: "0St4tC0d3Lg9");
    }

    [Fact]
    public async Task R1_5_EveryLiveCall_SendsUserAgentAndAccept()
    {
        // The API redirects requests without a User-Agent (live run 2026-12-20: 302); the spike's headers got 200.
        var call = Gen.OneOf(Gen.OneOf("a", "o", "-", "q").Select(l => (Search: true, Letter: l, Id: 0)), Gen.Int[1, 800].Select(i => (Search: false, Letter: "", Id: i)));
        await call.SampleAsync(async c =>
        {
            var live = new Recorder(HttpStatusCode.OK, """{"response":"success","results":[]}""");
            using var rig = new Rig(new SuperheroApiOptions { Mode = "Live", Token = Sentinel }, live);
            await rig.Call(api => c.Search ? api.SearchAsync(c.Letter) : api.GetAsync(c.Id));
            var sent = live.Last!.Headers;
            Assert.Equal("hero-lookup/1.0", sent.UserAgent.ToString());
            Assert.Equal("application/json", Assert.Single(sent.Accept).MediaType);
        }, iter: 20, seed: "0Ua9Hd2Ac7Pt");
    }

    [Fact]
    public async Task R1_5_ARedirect_LogsItsTarget_WithTheTokenRemoved()
    {
        // Live run 2026-12-20 got 302s; the target says why. It may echo the token, plain or escaped, so that is replaced.
        var redirect = Gen.Select(Gen.OneOf(301, 302, 303, 307, 308), Gen.OneOf("superheroapi.com", "www.superheroapi.com", "other.example"),
            Gen.OneOf("/api/{0}/search/a", "/api/{1}/search/a?x={0}", "/login", "/"));
        await redirect.SampleAsync(async (code, host, path) =>
        {
            var location = "https://" + host + string.Format(path, Sentinel, Uri.EscapeDataString(Sentinel));
            var live = new Recorder((HttpStatusCode)code, "", location: location);
            using var rig = new Rig(new SuperheroApiOptions { Mode = "Live", Token = Sentinel }, live);
            Assert.Equal("http_other", Assert.IsType<ApiResult.Failed>(await rig.Call(api => api.SearchAsync("a"))).Kind);
            var expected = "https://" + host + string.Format(path, "REDACTED", "REDACTED");
            Assert.Contains($"http_other ({code} → {expected})", rig.Logs.All);
            Assert.DoesNotContain(Sentinel, rig.Logs.All);
        }, iter: 40, seed: "0Rd1rLc4t0n2");
    }

    [Theory]
    [InlineData("a/b+c d", "https://www.superheroapi.com/api.php/a%2Fb%2Bc%20d/search/a")]   // escaped
    [InlineData("a/b+c d", "https://www.superheroapi.com/api.php/a%2fb%2bc%20d/search/a")]   // escaped, lower case
    [InlineData("AbC123", "https://www.superheroapi.com/api.php/abc123/search/a")]              // case changed
    public async Task R1_6_TokenHandler_RemovesEveryFormOfTheTokenFromLocation(string token, string location)
    {
        using var invoker = new HttpMessageInvoker(new TokenHandler(token) { InnerHandler = new Recorder(HttpStatusCode.Found, "", location: location) });
        using var response = await invoker.SendAsync(new HttpRequestMessage(HttpMethod.Get, new Uri(HeroApiHttp.BaseAddress, "search/a")), CancellationToken.None);
        var redacted = response.Headers.Location!.OriginalString;
        Assert.Contains("REDACTED", redacted);
        Assert.DoesNotContain(token, redacted, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Uri.EscapeDataString(token), redacted, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task R1_6_ALocationThatCantBeRedacted_IsDropped_AndTheStatusStillReturns()
    {
        // A numeric token that is also the port: replacing it leaves "host:REDACTED", which isn't a URI.
        using var invoker = new HttpMessageInvoker(new TokenHandler("8080") { InnerHandler = new Recorder(HttpStatusCode.Found, "", location: "https://other.example:8080/api.php/8080/x") });
        using var response = await invoker.SendAsync(new HttpRequestMessage(HttpMethod.Get, new Uri(HeroApiHttp.BaseAddress, "1")), CancellationToken.None);
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task R1_6_TokenGoesInThePath_AndIsRemovedAfterTheCall()
    {
        var live = new Recorder(HttpStatusCode.OK, """{"response":"success","results":[]}""");
        using var rig = new Rig(new SuperheroApiOptions { Mode = "Live", Token = Sentinel }, live);
        await rig.Call(api => api.SearchAsync("-"));
        Assert.Equal($"https://www.superheroapi.com/api.php/{Sentinel}/search/-", Assert.Single(live.Uris));
        Assert.DoesNotContain(Sentinel, live.Last!.RequestUri!.ToString());
    }

    [Fact]
    public async Task R1_5_TransportError_IsFailed_AndTheTokenAppearsNowhere()
    {
        var live = new Recorder(HttpStatusCode.OK, "", throwWith: new HttpRequestException($"connection to https://superheroapi.com/api/{Sentinel}/1 failed"));
        using var rig = new Rig(new SuperheroApiOptions { Mode = "Live", Token = Sentinel }, live);
        var result = await rig.Call(api => api.GetAsync(1));
        Assert.Equal("http_other", Assert.IsType<ApiResult.Failed>(result).Kind);
        Assert.DoesNotContain(Sentinel, rig.Logs.All);
    }

    sealed class Recorder(HttpStatusCode status, string body, Exception? throwWith = null, string? location = null) : HttpMessageHandler
    {
        public List<string> Uris { get; } = [];
        public HttpRequestMessage? Last { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Last = request;
            Uris.Add(request.RequestUri!.ToString());
            if (throwWith is not null) throw throwWith;
            var response = new HttpResponseMessage(status) { Content = new StringContent(body), RequestMessage = request };
            if (location is not null) response.Headers.Location = new Uri(location);
            return Task.FromResult(response);
        }
    }
}

using Heroes.Core.Api;

namespace Heroes.Core.Tests.Mapping;

public class ApiEnvelopeTests
{
    [Fact]
    public void R1_5_ErrorBodies_MapToTheirKinds()
    {
        Assert.IsType<Envelope.NotFound>(ApiEnvelope.Parse(RecordedFixtures.Body("search_no_match.json")));
        Assert.IsType<Envelope.Invalid>(ApiEnvelope.Parse(RecordedFixtures.Body("id_0_invalid.json")));
        Assert.IsType<Envelope.Denied>(ApiEnvelope.Parse(RecordedFixtures.Body("bad_token.json")));
    }

    [Theory]
    [InlineData("""{"response":"error","error":"unexpected"}""")]
    [InlineData("<html><body>Cloudflare</body></html>")]
    [InlineData("{not json")]
    [InlineData("")]
    [InlineData("""{"response":"success"}""")]
    [InlineData("""{"response":"success","results":"nope"}""")]
    public void R1_5_OtherBodies_AreBadBody(string body) => Assert.IsType<Envelope.BadBody>(ApiEnvelope.Parse(body));

    [Fact]
    public void R1_1_SearchBody_ReturnsEveryResult()
    {
        var parsed = Assert.IsType<Envelope.Heroes>(ApiEnvelope.Parse(RecordedFixtures.Body("search_a.json")));
        Assert.Equal(481, parsed.Items.Count);
    }

    [Fact]
    public void R1_1_IdBody_ReturnsOneHero()
    {
        var parsed = Assert.IsType<Envelope.Heroes>(ApiEnvelope.Parse(RecordedFixtures.HeroesById()[69]));
        Assert.Equal("69", Assert.Single(parsed.Items).GetProperty("id").GetString());
    }
}

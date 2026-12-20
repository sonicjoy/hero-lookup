using Heroes.E2E.Harness;

namespace Heroes.E2E;

public class SmokeTests
{
    [Fact]
    public async Task Smoke_Web_GetRoot_Returns200()
    {
        await using var host = new WebHost();
        using var client = host.CreateClient();
        var response = await client.GetAsync("/");
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.True(File.Exists(host.DatabasePath), "Web creates the database file at startup");
    }
}

using AngleSharp.Html.Parser;
using Heroes.Core.Model;
using Heroes.Core.Storage;
using Heroes.Web;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;

namespace Heroes.Web.Tests;

public sealed class HomePagingTests : IDisposable
{
    readonly Heroes.Core.Tests.TempDbShim db = new();

    sealed class Host(string databasePath) : WebApplicationFactory<WebMarker>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("Heroes:DatabasePath", databasePath);
            builder.UseSetting("SuperheroApi:Mode", "Fixtures");
            builder.UseSetting("Sweep:Enabled", "false");
        }
    }

    public void Dispose() { SqliteConnection.ClearAllPools(); db.Dispose(); }

    [Fact]
    public async Task R2_1_APagePastTheLast_SaysSo_NotNoHeroMatches()
    {
        var connections = new SqliteConnectionFactory(db.DbPath);
        SchemaInitializer.Initialize(connections);
        await new SqliteHeroRepository(connections, new SweepStore(connections), Kv.DefaultMaxKnownId)
            .UpsertAsync([TestHero.Make(7) with { Name = "Bat Lash", NameNorm = "batlash" }]);
        using var host = new Host(db.DbPath);

        var html = await host.CreateClient().GetStringAsync("/?q=bat&page=2");

        var page = new HtmlParser().ParseDocument(html);
        Assert.DoesNotContain("No hero matches", page.Body!.TextContent);
        Assert.Contains("Page 2 is past the last page (1).", page.QuerySelector(".not-found")!.TextContent);
        Assert.Equal("/?q=bat&page=1", page.QuerySelector(".not-found a")!.GetAttribute("href"));
    }
}

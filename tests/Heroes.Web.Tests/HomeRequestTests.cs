using System.Net;
using AngleSharp.Html.Parser;
using Heroes.Web;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;

namespace Heroes.Web.Tests;

/// <summary>Requests to Heroes.Web through its whole pipeline, on an empty database with the sweep off.</summary>
public sealed class HomeRequestTests : IDisposable
{
    readonly Heroes.Core.Tests.TempDbShim db = new();
    readonly Host host;

    sealed class Host(string databasePath) : WebApplicationFactory<WebMarker>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("Heroes:DatabasePath", databasePath);
            builder.UseSetting("SuperheroApi:Mode", "Fixtures");
            builder.UseSetting("Sweep:Enabled", "false");
            builder.UseSetting("AllowedHosts", "*");   // so only the list set in code can refuse a host
        }
    }

    public HomeRequestTests() => host = new Host(db.DbPath);

    public void Dispose()
    {
        host.Dispose();
        SqliteConnection.ClearAllPools();
        db.Dispose();
    }

    async Task<HttpStatusCode> Get(string path, string? hostHeader = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (hostHeader is not null) request.Headers.Host = hostHeader;
        return (await host.CreateClient().SendAsync(request)).StatusCode;
    }

    // Allowed hosts are set in code, so they hold whatever folder the app starts from.
    [Theory]
    [InlineData("localhost")]
    [InlineData("localhost:5125")]
    [InlineData("127.0.0.1:5125")]
    [InlineData("[::1]:5125")]
    public async Task R1_6_LocalHostHeaders_AreServed(string hostHeader) => Assert.Equal(HttpStatusCode.OK, await Get("/", hostHeader));

    [Theory]
    [InlineData("evil.example")]
    [InlineData("192.168.1.10:5125")]
    [InlineData("127.0.0.2:5125")]
    public async Task R1_6_OtherHostHeaders_AreRefused(string hostHeader) => Assert.Equal(HttpStatusCode.BadRequest, await Get("/", hostHeader));

    [Theory]
    [InlineData("/?page=abc")]
    [InlineData("/?page=99999999999")]
    [InlineData("/?page=-5")]
    [InlineData("/?q=bat&page=1.5")]
    public async Task R2_1_AnUnreadablePage_ShowsPageOne_NotAnError(string path) => Assert.Equal(HttpStatusCode.OK, await Get(path));
}

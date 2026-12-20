using Heroes.Web;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Heroes.Web.Tests;

public class StartupTests
{
    sealed class Host(string? databasePath) : WebApplicationFactory<WebMarker>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("Heroes:DatabasePath", databasePath);
            builder.UseSetting("Sweep:Enabled", "false");
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("heroes.db")]
    public void R1_4_Web_WithUnsetOrRelativeDatabasePath_FailsAtStartup(string? databasePath)
    {
        using var host = new Host(databasePath);
        var ex = Assert.ThrowsAny<Exception>(() => host.CreateClient());
        Assert.Contains("Heroes:DatabasePath", ex.ToString());
    }
}

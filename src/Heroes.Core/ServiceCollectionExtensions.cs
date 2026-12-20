using Heroes.Core.Api;
using Heroes.Core.Budget;
using Heroes.Core.Services;
using Heroes.Core.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Heroes.Core;

public static class ServiceCollectionExtensions
{
    /// <summary>Lookups only: the connection factory, repository and HeroService. Both hosts use this.</summary>
    public static IServiceCollection AddHeroesLookups(this IServiceCollection services, string databasePath, bool readOnly, int initialMaxKnownId)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(new SqliteConnectionFactory(databasePath, readOnly));
        services.AddSingleton<SweepStore>();
        services.AddSingleton<IHeroRepository>(sp => new SqliteHeroRepository(sp.GetRequiredService<SqliteConnectionFactory>(), sp.GetRequiredService<SweepStore>(), initialMaxKnownId));
        services.AddSingleton<HeroService>();
        return services;
    }

    /// <summary>The API client, budget and sweep. Heroes.Web only: MCP never gets a token or a client.</summary>
    public static IServiceCollection AddHeroesSweep(this IServiceCollection services, SuperheroApiOptions api, SweepOptions sweep)
    {
        services.AddSingleton(api);
        services.AddSingleton(sweep);
        services.AddSingleton<IRequestBudget, SqliteRequestBudget>();
        services.AddSingleton<IHeroApiClient>(sp => new HeroApiClient(
            HeroApiHttp.CreateClient(api, sp.GetRequiredService<TimeProvider>()), api,
            sp.GetRequiredService<IRequestBudget>(), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<HeroApiClient>>()));
        services.AddSingleton<CatalogueSweep>();
        return services;
    }
}

using Heroes.Core.Model;

namespace Heroes.Core.Api;

/// <summary>The only way to call superheroapi.com. Each call reserves budget first; there are no automatic retries.</summary>
public interface IHeroApiClient
{
    Task<ApiResult> SearchAsync(string letter, CancellationToken ct = default);
    Task<ApiResult> GetAsync(int id, CancellationToken ct = default);
}

public abstract record ApiResult
{
    /// <param name="Skipped">Records in the response that the mapper couldn't use.</param>
    public sealed record Found(IReadOnlyList<Hero> Heroes, int Skipped) : ApiResult;
    public sealed record NotFound : ApiResult;
    public sealed record Invalid : ApiResult;
    public sealed record Denied : ApiResult;
    public sealed record Refused(string Window, DateTimeOffset RetryAfter) : ApiResult;
    /// <param name="Kind"><c>timeout</c>, <c>bad_body</c>, <c>http_429</c>, <c>http_503</c> or <c>http_other</c>.</param>
    public sealed record Failed(string Kind) : ApiResult;
}

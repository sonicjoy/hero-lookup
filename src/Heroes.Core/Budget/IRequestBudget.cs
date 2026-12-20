namespace Heroes.Core.Budget;

/// <summary>The API's limits: 10 requests in any 60 s and 500 in any 24 h, kept in <c>api_calls</c> so they survive restarts.</summary>
public interface IRequestBudget
{
    /// <summary>Reserves a request before it is made. Every attempt counts.</summary>
    Task<Reservation> TryReserveAsync(string kind, string target, int units = 1, CancellationToken ct = default);

    /// <summary>Records how a reserved request ended.</summary>
    Task CompleteAsync(long id, string outcome, long durationMs, int heroesReturned, CancellationToken ct = default);

    BudgetUsage GetUsage();
}

public abstract record Reservation
{
    public sealed record Reserved(long Id) : Reservation;

    /// <param name="Window">"day" whenever the day window refuses, otherwise "minute". Used for wording only.</param>
    /// <param name="RetryAfter">The earliest moment the same request would be accepted.</param>
    public sealed record Refused(string Window, DateTimeOffset RetryAfter) : Reservation;
}

public static class BudgetLimits
{
    public const int PerMinute = 10;
    public const int PerDay = 500;
    public const long MinuteMs = 60_000;
    public const long DayMs = 86_400_000;
}

/// <summary>What /health shows: units used in each window, and when the oldest row leaves it.</summary>
public sealed record BudgetUsage(int MinuteUsed, int DayUsed, DateTimeOffset? MinuteFreesAt, DateTimeOffset? DayFreesAt);

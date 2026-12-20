namespace Heroes.Web;

/// <summary>The <c>budget</c> object of <c>/health</c>.</summary>
public sealed record HealthBudget(int MinuteUsed, int DayUsed, string? MinuteFreesAt, string? DayFreesAt);

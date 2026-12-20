namespace Heroes.Core.Model;

/// <summary>The sweep's state as stored in <c>kv</c>, plus counts. Shared by the status line, /health and the MCP <c>catalogue</c> block.</summary>
public sealed record CatalogueStatus(
    string Updates,
    DateTimeOffset? PausedUntil,
    int HeroesCached,
    int IdsChecked,
    int MaxKnownId,
    bool Complete,
    int FailedIds,
    DateTimeOffset? SweepCompletedAt,
    DateTimeOffset? LastSuccessAt,
    string? LastFailureKind)
{
    /// <summary><c>paused</c> only while <see cref="PausedUntil"/> is in the future; <c>ok</c> otherwise. <c>denied</c> stays.</summary>
    public string UpdatesAt(DateTimeOffset now) => Updates switch
    {
        UpdateState.Denied => UpdateState.Denied,
        UpdateState.Paused when PausedUntil > now => UpdateState.Paused,
        _ => UpdateState.Ok,
    };
}

/// <summary>The values of the <c>updates</c> key.</summary>
public static class UpdateState
{
    public const string Ok = "ok";
    public const string Paused = "paused";
    public const string Denied = "denied";
}

/// <summary>The <c>kv</c> keys.</summary>
public static class Kv
{
    public const string Updates = "updates";
    public const string PausedUntil = "paused_until";
    public const string PauseMs = "pause_ms";
    public const string LettersDone = "letters_done";
    public const string ProbesDone = "probes_done";
    public const string CatalogueComplete = "catalogue_complete";
    public const string MaxKnownId = "max_known_id";
    public const string SweepCompletedAt = "sweep_completed_at";
    public const string LastSuccessAt = "last_success_at";
    public const string LastFailureKind = "last_failure_kind";
    public const int DefaultMaxKnownId = 732;
}

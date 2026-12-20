namespace Heroes.Core.Storage;

/// <summary>Validates <c>Heroes:DatabasePath</c>. A missing or relative setting fails fast; a missing file is valid.</summary>
public static class DatabasePath
{
    public const string SettingName = "Heroes:DatabasePath";

    public static string Validate(string? configured)
    {
        if (string.IsNullOrWhiteSpace(configured))
            throw new InvalidOperationException($"{SettingName} is not set. Set it to an absolute path outside synced folders, through user secrets or the environment variable Heroes__DatabasePath.");
        if (!Path.IsPathFullyQualified(configured))
            throw new InvalidOperationException($"{SettingName} must be an absolute path; got a relative one.");
        return Path.GetFullPath(configured);
    }
}

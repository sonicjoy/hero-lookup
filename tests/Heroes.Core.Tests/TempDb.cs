using Microsoft.Data.Sqlite;

namespace Heroes.Core.Tests;

/// <summary>A database path in its own temporary folder, deleted on dispose.</summary>
public sealed class TempDb : IDisposable
{
    public string Folder { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "heroes-tests", Guid.NewGuid().ToString("N"));
    public string DbPath => System.IO.Path.Combine(Folder, "heroes.db");

    public TempDb() => Directory.CreateDirectory(Folder);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(Folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

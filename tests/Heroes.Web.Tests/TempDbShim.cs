namespace Heroes.Core.Tests;

/// <summary>A temporary folder and database path for one test.</summary>
public sealed class TempDbShim : IDisposable
{
    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "heroes-web-tests", Guid.NewGuid().ToString("N"));
    public string DbPath => Path.Combine(Folder, "heroes.db");
    public TempDbShim() => Directory.CreateDirectory(Folder);
    public void Dispose() { try { Directory.Delete(Folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
}

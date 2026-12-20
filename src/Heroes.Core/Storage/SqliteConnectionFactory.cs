using Microsoft.Data.Sqlite;

namespace Heroes.Core.Storage;

/// <summary>Opens connections to the one SQLite file. MCP uses <see cref="ReadOnly"/>.</summary>
public sealed class SqliteConnectionFactory(string databasePath, bool readOnly = false)
{
    public string DatabasePath { get; } = databasePath;
    public bool ReadOnly { get; } = readOnly;

    public string ConnectionString => new SqliteConnectionStringBuilder
    {
        DataSource = DatabasePath,
        Mode = ReadOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
        DefaultTimeout = 5,
    }.ToString();

    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        using var busy = connection.CreateCommand();
        busy.CommandText = "PRAGMA busy_timeout = 5000;";
        busy.ExecuteNonQuery();
        return connection;
    }
}

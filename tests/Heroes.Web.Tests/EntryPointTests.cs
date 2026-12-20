using System.Diagnostics;
using Heroes.Core.Model;
using Heroes.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Heroes.Web.Tests;

/// <summary>Runs the built Heroes.Web.dll as its own process, so the real entry point and its arguments are tested.</summary>
public class EntryPointTests
{
    static async Task<(int Exit, string Output)> Run(string databasePath, string args, IDictionary<string, string>? env = null)
    {
        var dll = Path.Combine(AppContext.BaseDirectory, "Heroes.Web.dll");
        var psi = new ProcessStartInfo("dotnet", $"\"{dll}\" {args}") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        psi.Environment["ASPNETCORE_ENVIRONMENT"] = "Testing";
        psi.Environment["Heroes__DatabasePath"] = databasePath;
        psi.Environment["SuperheroApi__Mode"] = "Fixtures";
        psi.Environment["Sweep__Enabled"] = "false";
        foreach (var (k, v) in env ?? new Dictionary<string, string>()) psi.Environment[k] = v;
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) { p.Kill(true); throw new Xunit.Sdk.XunitException("Heroes.Web did not exit within 60 s"); }
        return (p.ExitCode, await stdout + await stderr);
    }

    static long Count(string db, string table)
    {
        using var c = new SqliteConnection($"Data Source={db}");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM {table};";
        return (long)cmd.ExecuteScalar()!;
    }

    [Fact]
    public async Task R1_4_ResetCache_ClearsHeroesAndSweepState_KeepsApiCalls_Exits0()
    {
        using var db = new Heroes.Core.Tests.TempDbShim();
        var connections = new SqliteConnectionFactory(db.DbPath);
        SchemaInitializer.Initialize(connections);
        using (var c = connections.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO heroes(id, name, name_norm, raw_json, fetched_at) VALUES (1, 'A', 'a', '{}', 1);
                INSERT INTO absent_ids(id, kind, checked_at) VALUES (2, 'invalid', 1);
                INSERT INTO kv(key, value) VALUES ('catalogue_complete', '1'), ('updates', 'denied');
                INSERT INTO api_calls(at_ms, kind, target, units, outcome) VALUES (1, 'id', '1', 1, 'ok');
                """;
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();

        var (exit, output) = await Run(db.DbPath, "--reset-cache");

        Assert.True(exit == 0, output);
        Assert.Equal((0L, 0L, 0L, 1L), (Count(db.DbPath, "heroes"), Count(db.DbPath, "absent_ids"), Count(db.DbPath, "kv"), Count(db.DbPath, "api_calls")));
        SqliteConnection.ClearAllPools();
    }

    [Theory]
    [InlineData("http://0.0.0.0:5197")]
    [InlineData("http://*:5197")]
    [InlineData("http://localhost:5197;http://192.168.1.10:5197")]
    public async Task R1_6_NonLocalUrl_FailsAtStartup(string urls)
    {
        using var db = new Heroes.Core.Tests.TempDbShim();
        var (exit, output) = await Run(db.DbPath, "", new Dictionary<string, string> { ["ASPNETCORE_URLS"] = urls });
        Assert.NotEqual(0, exit);
        Assert.Contains("localhost only", output);
        SqliteConnection.ClearAllPools();
    }
}

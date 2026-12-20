using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Heroes.E2E.Harness;

/// <summary>
/// Heroes.Mcp started as its own process (<c>dotnet Heroes.Mcp.dll</c>) over stdio, on its own temporary folder.
/// The sentinel token is put in its environment so S2 can show it never comes out; stderr is captured.
/// </summary>
public sealed class McpHost : IAsyncDisposable
{
    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "heroes-e2e", Guid.NewGuid().ToString("N"));
    public string DatabasePath => Path.Combine(Folder, "heroes.db");
    public ConcurrentQueue<string> Stderr { get; } = new();
    McpClient? client;

    public McpHost() => Directory.CreateDirectory(Folder);

    public static string DllPath => typeof(McpHost).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(a => a.Key == "HeroesMcpDll").Value!;

    public async Task<McpClient> StartAsync()
    {
        client = await McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "heroes-mcp",
            Command = "dotnet",
            Arguments = [DllPath],
            EnvironmentVariables = new Dictionary<string, string?>
            {
                ["Heroes__DatabasePath"] = DatabasePath,
                ["DOTNET_ENVIRONMENT"] = "Testing",
                ["SuperheroApi__Token"] = WebHost.SentinelToken,
            },
            StandardErrorLines = Stderr.Enqueue,
        }));
        return client;
    }

    /// <summary>Calls a tool and checks S2 on the result: the sentinel never appears in text or structure.</summary>
    public async Task<CallToolResult> CallAsync(string tool, Dictionary<string, object?> args)
    {
        var result = await client!.CallToolAsync(tool, args);
        Assert.DoesNotContain(WebHost.SentinelToken, JsonSerializer.Serialize(result));
        return result;
    }

    public static JsonElement Structured(CallToolResult result) => result.StructuredContent ?? throw new Xunit.Sdk.XunitException("no structured content");
    public static string Text(CallToolResult result) => string.Concat(result.Content.OfType<TextContentBlock>().Select(t => t.Text));

    public async ValueTask DisposeAsync()
    {
        if (client is not null) await client.DisposeAsync();
        Assert.DoesNotContain(Stderr, line => line.Contains(WebHost.SentinelToken));   // S2: MCP logs
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(Folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

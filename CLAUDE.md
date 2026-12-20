# Hero lookup: rules for the coding agent

This repo builds the design in [docs/designs/hero-lookup.md](docs/designs/hero-lookup.md), approved by the author on 2026-12-20. Read it before any step.

## Authority

*   **The design wins.** If code, a test or this file disagrees with it, stop and say so. Don't quietly pick one.
*   **Tests are the contract.** A failing test is fixed in the code, never by weakening, skipping or deleting the test. The only allowed skip is a cut extra's CUJ test: `[Fact(Skip = "cut: see NEXT.md")]`.
*   **The author decides.** When you disagree, say so plainly and recommend. Each time the author overrules you, add a line to `docs/decisions.md`.
*   **The process.** dev-flow's skills apply (`change-intake`, `test-rigor`, `pre-mr-review`). Any change beyond the approved design goes through `change-intake` first.

## Order of work

*   **Steps:** work the design's steps 1–10 in order. Each step ends with a full `dotnet test` green, then a commit, made only when the author says go.
*   **The floor before the extras:** no work on X-STAT or OPT-SQUAD until steps 1–8 are green. The cut triggers in "Schedule and cuts" are binding.
*   **Test order in every step:**
    1.  The step's CUJ end-to-end test, if it has one, written red.
    2.  Property tests (CsCheck, with pinned seeds).
    3.  Examples for the named cases.
    4.  The code.

    Run the new tests and show them failing before writing the code. Test names start with the goal ID (`R1_3_…`, `XDUP_…`), or `E2E_CUJn_` for end-to-end tests.

## Hard rules

*   **The token.** Never open, print, log or commit `spike/token.txt` or the `SuperheroApi:Token` value.
    *   Only the Token handler in Heroes.Web reads the token.
    *   Tests use the sentinel token, and S2 checks that it appears nowhere.
    *   The secrets scan prints counts, never matches.
*   **The live API.**
    *   Every test runs in Fixtures mode, and Fixtures is the default everywhere.
    *   Live mode is set explicitly and only for the live smoke run.
    *   Ask the author before any call that spends the 10-a-minute, 500-a-day budget.
*   **MCP never writes.** Heroes.Mcp has no token, no API client and no budget. It opens SQLite read-only and never creates the schema.
*   **Lookups never call the API.** Only `SweepWorker` and `CatalogueSweep` in Heroes.Web make API calls, each reserved through `IRequestBudget` first. There are no automatic retries.
*   **Unknown means null.** Never show or return 0 for an unknown height, weight or stat. The mapper never throws.
*   **Heroes.Web.**
    *   Blazor static SSR: no `@rendermode`, and no page script except the image `onerror`.
    *   Keep `blazor.web.js`.
    *   Kestrel listens on localhost only.
*   **Paths.** `Heroes:DatabasePath` is absolute and lives outside synced folders such as OneDrive. Never commit `*.db*` files.

## Toolchain (pinned 2026-12-20)

*   **SDK:** .NET SDK 10.0.405, set in `global.json`. Every package version lives in `Directory.Packages.props`, so a `.csproj` never carries a `Version=`. The props file explains why everything stays on the .NET 10 line and why ModelContextProtocol is at 2.4.1.
*   **Tests:** xUnit v2 (2.9.3), with CsCheck for properties and AngleSharp for parsing rendered HTML.
*   **Mutation testing:** Stryker.NET 5.2.0, run through `dotnet tool restore` and then `dotnet stryker`. It is used only in review round 3, and only if there is time.
*   **MCP SDK 2.4.1 names,** checked against the source at tag `v2.4.1`:
    *   **Server:** `AddMcpServer().WithStdioServerTransport().WithToolsFromAssembly()`. Tools take `[McpServerToolType]` on the class and `[McpServerTool(Name = …, ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false, UseStructuredContent = true)]` on the method.
    *   **Results:** `CallToolResult` has `Content` (`IList<ContentBlock>`), `StructuredContent` (`JsonElement?`) and `IsError` (`bool?`). A tool may return `CallToolResult` directly.
    *   **Client (E2E):** `await McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions { Command = "dotnet", Arguments = [dll], EnvironmentVariables = …, StandardErrorLines = line => … }))`, then `client.CallToolAsync(name, args)` and `client.ListToolsAsync()`.
    *   **Logging:** MCP logs go to stderr only, through `builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace)`. stdout carries the protocol.
    *   These calls were compiled against the pinned packages on 2026-12-20, in a throwaway solution.

## Commands

```powershell
dotnet build
dotnet test
dotnet run --project src/Heroes.Web
dotnet run --project src/Heroes.Web -- --reset-cache
dotnet publish src/Heroes.Mcp -o publish/mcp
```

## Don't

*   Add a package, project or setting that the design doesn't name, without asking.
*   Commit, push or open a PR unless the author asks.
*   Edit the spike folder, the review record (`docs/designs/review/`) or `concepts_brief.md`. They're history.

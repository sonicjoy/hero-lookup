# Goldfish Review Report: Stage 9, Implementation Readiness

**Target:** `docs/designs/hero-lookup.md` (lines 312–405: Detailed Implementation Plan, tiers, end-to-end test table, Files, Verification Plan)

**Standard:** `resources/document_standards/implementation-readiness-standard.md` (egm-implementation-readiness, egm-codebase-details); egm-style used its own rules.

**Verdict:** not ready. An engineer could not build this plan without making impactful decisions. The three blockers are: the tier/time decision is still open and the numbers don't fit; the E2E harness runs two clocks against one database; and fixtures mode is undefined.

## Reviewer Status

| Reviewer | Status |
| --- | --- |
| `egm-implementation-readiness` | completed |
| `egm-codebase-details` | completed |
| `egm-style` | completed |

**Severity breakdown (after deduplication):** 3 Blocker, 24 Major, 22 Nit.

Notes on triage:
- Each finding lists every lens that raised it.
- egm-style rated the list-numbering issue a Blocker. It is downgraded to Major here, because the step names are still readable and the fix is mechanical.
- Library claims marked *[assumption]* rest on the reviewers' knowledge of a library, not on repo files. Check them against the pinned versions.
- Fixture facts were verified against `spike/spike-output/fixtures/`. The fixtures support the named cases: 481 heroes; #346 Iron Man and #732 Ironman are both "Tony Stark"; #149 Captain America; #198 Dagger with "Shaker Heights, Ohio"; #270 Franklin Storm; #631 Stardust; 28 heroes with intelligence of 91 or more and 110 with null; `bad_token.json`; and `assets/placeholder/placeholder-{xs,sm,md,lg}.jpg`.

---

## Prioritized Findings (Blockers -> Major -> Nits)

### B1. The tier and time decision is open, and the plan does not fit the schedule - Severity: Blocker
* **Reviewer Lens:** `egm-implementation-readiness`, `egm-codebase-details`, `egm-style`
* **Affected Scope:** Lines 316, 330–333, 342, 353 (and line 66, "Open Questions: None")
* **Problem:** Line 353 says the tiers cost more than the schedule holds and leaves the choice to "the approver". No decision is recorded, no deadline is set, and nothing says what happens by default. Only step 3 has a cost (about 15 minutes). The "roughly 20 more minutes" for the two rules has no source.
* **The arithmetic:**
  - The brief's blocks are: skeleton 15, Core 75, review 15, hosts 60, review 15, extras 25, review 15, write-up 20.
  - The plan adds roughly 87–125 minutes:
    - step 3 at critical: +15;
    - four Stryker gates, each a run plus a round of killing survivors with SQLite- and CsCheck-backed tests: +32–60;
    - two model tests: +20–30;
    - the E2E and property rules: +20.
  - The most slack available is 55 minutes: all extras plus reviews 2 and 3.
  - That leaves a 30–70 minute shortfall even after those cuts. The floor runs into the write-up, which cannot be cut. No cut trigger says which test obligation to drop at 1:30.
* **Why it matters:** This breaks the zero-decision rule at the plan's biggest cost lever. It also contradicts "Open Questions: None".
* **Fix:** Record the decision before step 1. Either:
  - lower steps 3, 4, 6 and 8 to standard (keep the two-connection race and the sentinel test), and move Stryker and the model tests to NEXT.md or review round 3; or
  - keep the tiers and add a trigger that protects the floor, for example: "At 1:30, if Core is not green, drop Stryker and the model tests for the remaining Core steps."

  Give each of steps 3, 4, 6 and 8 a cost in minutes. Name the role that decides and the default if nobody does.

### B2. FakeTimeProvider cannot reach the MCP child process, so two clocks write to one database - Severity: Blocker
* **Reviewer Lens:** `egm-implementation-readiness`, `egm-codebase-details`, `egm-style`
* **Affected Scope:** Lines 357, 364–368
* **Problem:** Heroes.Web runs in-process on `FakeTimeProvider`, which defaults to 2000-01-01. Heroes.Mcp is a separate `dotnet` process on the system clock. Both write `api_calls.at_ms`, `fetched_at` and `paused_until`, and both read the rolling windows and data ages.
* **Effects:**
  - Web's minute window counts MCP's "future" rows forever.
  - MCP never sees web spend, or sees fake-future rows after the clock is advanced.
  - Heroes swept under fake time look decades old to MCP, so `stale` is true.
  - CUJ 4's "no later rows" cannot be ordered by `at_ms`.
* **Why it matters:** CUJ 4–7 cannot pass reliably. The implementer would have to invent a clock seam in production code.
* **Fix:** Choose and write down one of these:
  - (a) A test-only clock setting that both hosts honour, for example `Heroes:ClockStartUtc` plus an offset, passed to MCP through `StdioClientTransportOptions.EnvironmentVariables`. List it in the config table.
  - (b) Never advance the web clock in tests that also start MCP. Seed the catalogue directly (M4), and start `FakeTimeProvider` at real `UtcNow`.

  Either way, CUJ 4 should assert "no `api_calls` row with an id above the first denied row", not compare times.

### B3. Fixtures mode is undefined: routing, envelope unwrapping and the token gate - Severity: Blocker
* **Reviewer Lens:** `egm-implementation-readiness`, `egm-codebase-details`
* **Affected Scope:** Lines 357, 362, 378 (config table lines 255–258)
* **Problem: the fixtures don't cover the sweep, and their format isn't handled.**
  - Only these fixtures exist [verified]: `search_a`, `search_batman`, `search_spid`, `search_no_match`, `id_1_full`, `id_69_batman`, `id_1_powerstats`, the invalid-id files and `bad_token`.
  - Each file is a spike envelope (`{request, status, duration_ms, headers, rate_limit_headers, transport_error, body}`). The handler must return only `body`, and the plan never says so.
  - Nothing defines the response for `/search/{o,e,i,-,u,s,q}`, for `/{id}` with no fixture, or for an arbitrary miss search.
  - The "about 250 tombstones" claim implies a rule ("no fixture means invalid id"), but the plan never states it.
* **Problem: the token gate blocks every fixtures run.** The sweep and the lookups need `auth_state = ok` (lines 144, 154). A fixtures run or fresh clone with no `SuperheroApi:Token` sets `auth_state = missing`, so CUJ 2 never loads anything.
* **Why it matters:** Every E2E test and step 6's model test depend on this handler, and the implementer has to design it.
* **Fix:**
  - Add a routing table for the Fault/Fixture handler:
    - `/search/{q}` returns the `search_a` records whose name contains q, or "not found";
    - `/{id}` returns the `search_a` record, otherwise `id_99999_invalid`;
    - ids 1 and 69 return their own fixtures.
  - State that the handler unwraps `body`.
  - State the packaging (EmbeddedResource in Heroes.Core).
  - State either "Fixtures mode treats the token as present" or "fixtures runs set `SuperheroApi__Token` to a sentinel". The sentinel option also serves the R1.6 test.

---

### M1. The step list renders with the wrong numbers - Severity: Major
* **Reviewer Lens:** `egm-style` (raised as Blocker; downgraded)
* **Affected Scope:** Lines 318–328, with references at 334, 343, 353, 359–368 and 398
* **Problem:** The two rules are "1." and "2.", and the steps start again at "1." after a single blank line. CommonMark treats them as one ordered list, so the steps render as 3–12.
* **Why it matters:** Every "step N" reference and the "Written in step" column point at the wrong item when the doc is rendered.
* **Fix:** Make the rules a bullet list, or label them Rule A and Rule B. Put a `### Steps` heading before step 1. Move the italic review-round lines out of the list items as well (see N9).

### M2. Launching the built MCP DLL from tests, and `.mcp.json`, are unspecified - Severity: Major
* **Reviewer Lens:** `egm-implementation-readiness`, `egm-codebase-details`
* **Affected Scope:** Lines 342, 357, 385, 388
* **Problem:** The implementer would have to make all of these choices:
  - **Program clash:** both hosts have a global top-level `Program`, so `WebApplicationFactory<Program>` and `AddUserSecrets<Program>` are ambiguous in Heroes.E2E (CS0433).
  - **Build order and path:** nothing guarantees the DLL is built, or says how the test finds its path. Use a ProjectReference with `ReferenceOutputAssembly="false"` and an `AssemblyMetadata` path built from `$(Configuration)` and `$(TargetFramework)`.
  - **Content root:** `Host.CreateApplicationBuilder` uses the current directory as its content root, so a launch from the repo root misses `bin/.../appsettings.json`. Set `ContentRootPath = AppContext.BaseDirectory`, or set `WorkingDirectory`.
  - **Config passing:** pass `Heroes__DatabasePath`, `SuperheroApi__Mode`, `SuperheroApi__Fault`, `SuperheroApi__Token` and `DOTNET_ENVIRONMENT` through `EnvironmentVariables`. Capture stderr through the `StandardErrorLines` callback for the sentinel check.
  - **Windows DLL lock:** if `.mcp.json` points at the same `bin/` DLL, a running Claude Code session locks it and E2E builds fail. Point it at a publish folder instead.
  - **`.mcp.json`:** a committed file cannot hold an absolute `Heroes:DatabasePath`. Give the exact file (for example with `${HEROES_DB_PATH}`) and the Debug or Release path. Claude Code's env expansion is *[assumption]*.
  - **SDK version:** "ModelContextProtocol at an exact version" names no version. The client API changed between previews: `McpClientFactory` became `McpClient.CreateAsync` *[assumption]*.
* **Why it matters:** These choices decide whether CUJ 4–8 run at all, and on a fresh clone.
* **Fix:** Add an "E2E harness" paragraph to step 1 that records these choices. Pin the SDK version and name its client API.

### M3. User secrets override environment variables, so the E2E sentinel test can hold the real token - Severity: Major
* **Reviewer Lens:** `egm-codebase-details`
* **Affected Scope:** Lines 342 ("explicit user secrets"), 399 (and 256)
* **Problem:** An explicit `AddUserSecrets` call added after the environment-variable source wins, because the last configuration source added wins. A developer's real token then beats `SuperheroApi__Token` from the test, in the MCP child and in WebApplicationFactory, which runs in Development. [verified ordering semantics]
* **Why it matters:** The sentinel-token test would pass without proving anything, and E2E runs could spend real budget.
* **Fix:** Add user secrets before the environment variables, or call `AddEnvironmentVariables()` again afterwards. Have E2E set the mode and the sentinel token explicitly for both hosts.

### M4. No way to seed "catalogue complete", no switch to stop the sweep, and "one temporary database" is ambiguous - Severity: Major
* **Reviewer Lens:** `egm-implementation-readiness`, `egm-codebase-details`, `egm-style`
* **Affected Scope:** Lines 357, 361, 363, 365–368
* **Problem:**
  - CUJ 1, 5, 6 and 7 need a complete catalogue. Running the sweep takes about 259 calls, or about 42 fake minutes, and runs into B2.
  - CUJ 3 needs the worker idle, but there is no setting to disable `SweepWorker`, so it would race the test for the minute window.
  - CUJ 2 and 8 need empty databases, which one shared file cannot give.
* **Fix:**
  - Add a seeding helper to Heroes.E2E. Before the host starts, it upserts the 481 `search_a` records through `SqliteHeroRepository`, writes `absent_ids` for the rest of 1–732, and sets `catalogue_complete`, `max_known_id`, `sweep_completed_at` and `auth_state`.
  - Add a config switch that disables the sweep, and put it in the config table.
  - State: "Each test creates its own temporary database file, shared by both hosts within that test." Say whether E2E tests run in parallel.

### M5. The CUJ 2 sweep cannot be synchronised with the fake clock, and the earlier sweep-trigger defect makes it fail - Severity: Major
* **Reviewer Lens:** `egm-implementation-readiness`, `egm-codebase-details`
* **Affected Scope:** Lines 333, 357, 362
* **Problem:**
  - `FakeTimeProvider` exposes no count of pending timers. The test would need about 42 rounds of "advance, then wait for the worker to drain". The plan doesn't state the worker's wait primitive or how the test knows the worker is blocked.
  - An advance can land before the worker registers its delay.
  - The trigger defect reported in an earlier stage means the sweep runs only when the table is empty or past its time-to-live. After letter `a` the table isn't empty, so the worker stops at its first refusal. CUJ 2 and step 6's "every valid id eventually stored" property then cannot pass.
* **Fix:**
  - State `Task.Delay(retryAfter - now, timeProvider)` and the idle poll interval.
  - Add a seam (for example an `ISweepObserver`), or have the test poll `kv` and `api_calls` with a real-time timeout after each advance.
  - Restate the trigger as "run while `catalogue_complete` ≠ 1 or the oldest data is past the time-to-live".

### M6. CUJ 4 is written in step 7 but needs MCP from step 8, which breaks "each step ends green" - Severity: Major
* **Reviewer Lens:** `egm-implementation-readiness`, `egm-codebase-details`, `egm-style`
* **Affected Scope:** Lines 314, 326, 342, 364
* **Problem:** "One test per CUJ, written red at the start of its step" and "each step ends green" cannot both hold for a test written in "7 and 8".
* **Fix:** Either split the test into `E2E_CUJ4a_Web_AccessDenied` (step 7) and `E2E_CUJ4b_Mcp_AccessDenied` (step 8), or say that step 8 adds the MCP assertions to the step-7 test.

### M7. CUJ 8 asserts `catalogue_loading`, which contradicts the lookup rule and is missing from the failure table - Severity: Major
* **Reviewer Lens:** `egm-implementation-readiness`, `egm-codebase-details`, `egm-style`
* **Affected Scope:** Line 368 (against lines 182–184 and 191–199)
* **Problem:**
  - A miss before the catalogue is complete makes one `/search` call. In fixtures mode, `search_heroes("batman")` on an empty database therefore returns 3 heroes, not `catalogue_loading`.
  - The code is not among the MCP error codes in the failure table.
  - The plan gives no test query, and doesn't say whether this is an `isError` result or a success that carries status.
  - This is the earlier-reported gap, and it breaks this specific test.
* **Fix:** State the rule, for example "MCP on an empty heroes table returns error `catalogue_loading`, retryable, and makes no call". Add the code to the failure table with its wording, and give the query the test sends.

### M8. CUJ 7 asserts `person_key`, which `build_squad` does not return - Severity: Major
* **Reviewer Lens:** `egm-implementation-readiness`, `egm-codebase-details`, `egm-style`
* **Affected Scope:** Line 367 (against lines 216, 278)
* **Problem:**
  - The squad output has no `person_key`, and null keys are never grouped, so "4 distinct" is undefined for them (Stardust has an empty full name).
  - "The pool line" is undefined.
  - `pool.left_out_same_person` (line 278) is missing from the output contract (line 216).
* **Fix:** Either add `person_key` to the output, or assert from the database by id that no two members share a non-null key. Name the pool fields the test checks, and reconcile lines 216 and 278.

### M9. CUJ 1 depends on the `open=` extra - Severity: Major
* **Reviewer Lens:** `egm-implementation-readiness`, `egm-codebase-details`
* **Affected Scope:** Line 361
* **Problem:**
  - "The open card's 7 fields" needs `open=`, which is a cuttable step-9 extra. Over HTTP a closed `<details>` cannot be opened.
  - The summary also carries " · alignment" (line 235), so an exact-match assertion on it fails.
  - No HTML parser is chosen.
* **Fix:** Assert on the `<details>` body of row #69, which renders either way. Use a "starts with" match on the summary. Name and pin AngleSharp, or whichever parser you choose.

### M10. The CUJ 2 and CUJ 3 assertions cannot be checked exactly - Severity: Major
* **Reviewer Lens:** `egm-implementation-readiness`
* **Affected Scope:** Lines 362–363
* **Problem:**
  - **CUJ 2:** N in "N of 732 ids checked" is undefined, and so is what counts as "checked".
  - **CUJ 3:**
    - The time shown depends on the fake start instant and on a rounding rule that isn't stated. Rounding 10:01:30 down to "10:01" tells the user to retry too early.
    - The test fills the minute window but doesn't say with which rows. Warmer rows are capped at 6, so the web caller would still have 4 free.
* **Fix:**
  - For CUJ 2, assert a regex at a defined point.
  - For CUJ 3, fix the start instant and seed "10 rows of caller `web` at T". Expect ceiling(T + 60 s) as HH:MM, and state the rounding rule in step 7.

### M11. Step 1: SQLite initializer ordering and timeouts are unspecified, so the concurrency property may fail - Severity: Major
* **Reviewer Lens:** `egm-implementation-readiness`, `egm-codebase-details`
* **Affected Scope:** Line 328 (with line 100)
* **Problem:**
  - `PRAGMA journal_mode=WAL` cannot run inside a transaction, and needs an exclusive lock. With 1–8 concurrent initializers it can fail with "database is locked".
  - `busy_timeout` applies per connection, so `SchemaInitializer` cannot set it for later connections. No connection factory is named. [verified]
  - Microsoft.Data.Sqlite retries SQLITE_BUSY until `Default Timeout` (30 s by default), so the effective wait isn't 5 s *[assumption]*.
  - `BEGIN IMMEDIATE` is issued only by `BeginTransaction()`.
  - "Any mix of empty and existing files" is ambiguous.
* **Fix:**
  - Specify the order: open; set `busy_timeout`; set WAL outside the transaction, with a bounded retry; `BeginTransaction()`; read `user_version`; run the DDL with `IF NOT EXISTS`; set `user_version`; commit.
  - Use `Default Timeout=5` in the connection string, and add a connection factory to the Files table.
  - Define the property's input as "N initializers on one path that is absent, empty, or already at the current version".

### M12. Step 3: the budget interface, refusal precedence and transaction mode are undefined - Severity: Major
* **Reviewer Lens:** `egm-implementation-readiness`
* **Affected Scope:** Line 330
* **Problem:**
  - There is no method signature, for example `TryReserveAsync(caller, kind, target, units) → Reserved(id) | Refused(kind, retryAfter)`.
  - When several conditions fail, nothing says which window sets `retry_after`, or whether `budget_minute` or `budget_day` wins.
  - An autocommit `INSERT…SELECT` under WAL can fail with SQLITE_BUSY_SNAPSHOT without calling the busy handler. Only an explicit `BeginTransaction()` gives `BEGIN IMMEDIATE`.
* **Fix:** Give the signature, the precedence rule, and "the reservation runs inside an explicit `BeginTransaction()`".

### M13. The CsCheck parallel-check parameters are not feasible, and the check is not bounded model checking - Severity: Major
* **Reviewer Lens:** `egm-codebase-details`, `egm-style`
* **Affected Scope:** Lines 316, 330
* **Problem:**
  - `Check.SampleParallel` searches orderings of the operations it runs in parallel, so its cost grows factorially. Its default number of parallel operations is small (about 5).
  - "2–3 callers, up to 12 operations each" means 24–36 parallel operations, which is infeasible *[assumption on exact defaults]*.
  - It is randomized sampling with shrinking, not exhaustive, so "critical = + bounded model checking" is overstated.
* **Fix:**
  - State the parameters: `threads: 3`, at most 6 parallel operations, 12 sequential operations.
  - Use one connection per operation and a fresh temporary database per sample.
  - Hold the clock fixed during the parallel phase, and make the caller an operation parameter.
  - Call it "randomized linearizability testing", or add a real exhaustive check.

### M14. The Stryker gates cannot be run as written, and 90% on the budget class would prove little - Severity: Major
* **Reviewer Lens:** `egm-codebase-details`, `egm-implementation-readiness`, `egm-style`
* **Affected Scope:** Lines 330, 331, 333, 342, 375, 398
* **Problem:**
  - Thresholds apply per run, not per class. The plan needs a `--mutate` filter and `--break-at` per target, or a config file per target, and none are in the Files table.
  - Targets are vague ("the budget class", "the error mapping", "DTO mapping"), and step 6 names none.
  - The reservation logic lives in a SQL string, which Stryker mutates only as a whole literal. 90% is then easy to reach and says little about the windows and caps.
  - CsCheck seeds need pinning for repeatable runs, and `StrykerOutput/` is not git-ignored.
  - Support for xunit v3 and Microsoft Testing Platform is unconfirmed *[assumption]*.
* **Fix:**
  - Name the classes: `SqliteRequestBudget` 90, the `HeroApiClient` failure mapping 80, `CatalogueSweep` 80, the `HeroTools` DTO mapping 80.
  - Give one command or config per target.
  - Move the caps and windows into C# parameters, or add hand-written SQL mutants.
  - Pin seeds, git-ignore `StrykerOutput/`, and choose xunit v2 with VSTest, or confirm v3 support.

### M15. Step 4: client boundaries, fault modes and the auth_state transitions are undefined - Severity: Major
* **Reviewer Lens:** `egm-implementation-readiness`
* **Affected Scope:** Line 331 (with line 258)
* **Problem:**
  - `IHeroApiClient` has no signatures and no stated failure representation (exceptions or a result type). Nothing says which component reserves budget, writes the outcome update, writes `auth_state` and `paused_until`, or logs.
  - The fault list has no 429, 503, HTML or 5xx modes, so those failure rows and "sentinel over every fault mode" cannot be driven.
  - `budget_exhausted` cannot be injected by an HTTP handler, because the budget refuses before any HTTP call.
  - The timeout handler must use `TimeProvider`, or each timeout test waits 10 real seconds.
  - The auth_state model test needs the transitions, which is the earlier-reported lifecycle gap.
* **Fix:** Specify all of these in step 4. Add the missing fault modes and say where `budget_exhausted` is injected.

### M16. Step 5: name normalisation, LIKE escaping, negative-cache storage and the `HeroService` interface are undefined - Severity: Major
* **Reviewer Lens:** `egm-implementation-readiness`
* **Affected Scope:** Line 332
* **Problem:**
  - `name_norm` is undefined: case folding, trimming, whitespace and diacritics are all open.
  - How `%` and `_` in user queries are escaped is not stated.
  - The negative cache could live in memory per process or in SQLite. Nothing says which, or how MCP learns that the sweep has ended.
  - `HeroService` has no method signatures or result types, yet both hosts build on it.
  - Web has no query-length limit; MCP has 50.
* **Fix:** Specify each of these in step 5.

### M17. Steps 7–8: rendering approach, `/health` shape, wording, configuration and the MCP error mechanism are open - Severity: Major
* **Reviewer Lens:** `egm-implementation-readiness`, `egm-codebase-details`, `egm-style`
* **Affected Scope:** Lines 335–342, 401
* **Problem:**
  - **Rendering:** the property tests need either `HtmlRenderer` or bUnit, and bUnit is not pinned.
  - **`/health`:** the JSON shape is undefined. CUJ 4 asserts `denied`, and line 401 asserts `catalogue.complete`, against the kv key `catalogue_complete`.
  - **Wording:** the complete-catalogue status line and the not-found message have no exact text, and the "n days old" rule isn't stated.
  - **`--reset-cache`:** the plan doesn't say which host handles it, or whether it exits.
  - **Database path:** the committed `appsettings.json` cannot hold the absolute `Heroes:DatabasePath`.
  - **MCP errors:** throwing `McpException` gives only a message. Coded errors need a `CallToolResult { IsError = true, StructuredContent }` helper, and the structured-output setting must be chosen *[assumption on exact SDK API]*.
* **Fix:** Define the `/health` JSON to match the MCP `catalogue` block, and use one external name. Fill in the missing wording. Say "path via user secrets or environment" and add it as a README step. Name the error helper and the renderer.

### M18. Step 9 extras lack contracts and do not fit their 25-minute block - Severity: Major
* **Reviewer Lens:** `egm-implementation-readiness`
* **Affected Scope:** Lines 344–349
* **Problem:**
  - **X-STAT:** default `sort_by` and `order`, the error for `min` without `stat`, and `stat_value` presence are undefined.
  - **Squad:** the reason text format is undefined.
  - **`open=`:** behaviour for an unknown id is undefined.
  - **Image cache:** the storage path, the fetch policy, and whether tests hit GitHub are undefined.
  - **Snapshot paging:** the parameter format and the banner text are undefined.
  - **Time:** the brief gives 10 + 25 minutes for stat filter plus squad, against a 25-minute block. That is before the E2E tests and properties this plan adds.
  - **Cut rule:** the squad tool starts at 3:00 (so it isn't cut) but is unfinished at 3:25, which contradicts "a cut means not started".
* **Fix:** Add the missing contract lines. Move the squad trigger earlier, or plan for stat filter only.

### M19. The Files table cannot serve as a write allowlist - Severity: Major
* **Reviewer Lens:** `egm-implementation-readiness`, `egm-codebase-details`
* **Affected Scope:** Lines 372–392
* **Problem:**
  - **Missing:**
    - the `.csproj` files (`UserSecretsId`, the EmbeddedResource entries, the ProjectReference flags from M2);
    - `global.json`;
    - `stryker-config` files;
    - a `.gitignore` row for bin/obj, `*.db*` and `StrykerOutput/` (the folder is not yet a git repo, so step 1 also needs `git init`);
    - the connection factory;
    - the files `dotnet new blazor` generates, with keep or delete for each.
  - Several rows are directories, or lists in parentheses, rather than exact paths.
  - The placeholder glob should name the four known files.
  - **`images-lg.json`:** its source is `spike/spike-output/fixtures/akabab/backup_images_listing.json`, a flat array of 667 filenames that includes `no-portrait.jpg`, not an id → file map. The transform is not stated. [verified]
  - `design_draft.md` and `docs/designs/review/*` have no row.
* **Fix:** List exact paths, using globs only for template output. State the packaging (embedded or copied) and the `images-lg.json` transform (parse the `^(\d+)-` prefix and skip names that don't match).

### M20. `Directory.Packages.props` is incomplete and has no versions - Severity: Major
* **Reviewer Lens:** `egm-codebase-details`, `egm-implementation-readiness`
* **Affected Scope:** Line 374
* **Problem:**
  - **Missing packages:**
    - Microsoft.NET.Test.Sdk;
    - the xunit runner, or `xunit.v3` (the choice also decides Stryker compatibility);
    - Microsoft.Extensions.Hosting for the MCP generic host;
    - Microsoft.Extensions.Http, unless Core takes a FrameworkReference to `Microsoft.AspNetCore.App`;
    - Microsoft.Extensions.Configuration.UserSecrets;
    - the HTML parser or bUnit.
  - No versions are given for ModelContextProtocol, CsCheck or dotnet-stryker.
* **Fix:** List every package with an exact version, and record the xunit and test-platform choice.

### M21. The verification plan has gaps: the cold start can't finish, the secrets scan has no token, and sentinel coverage is partial - Severity: Major
* **Reviewer Lens:** `egm-implementation-readiness`, `egm-style`, `egm-codebase-details`
* **Affected Scope:** Lines 351, 397–401
* **Problem:**
  - "`/health` shows `catalogue.complete = true`" after a fixtures cold start takes about 42 real minutes, which doesn't fit step 10's 20.
  - Step 10 says "E2E suite green" while line 401 says `/health`. Neither states the mode.
  - The secrets scan looks for "the configured token", which fixtures runs and fresh clones don't have, and no step owns it.
  - R1.6's sentinel test must cover pages, `/health` and MCP results, but only step 4 owns it, before those surfaces exist.
  - The MCP Inspector check has no pass criterion.
* **Fix:**
  - Give one cold-start criterion, with its mode: Live with its budget cost, or accept "loading".
  - Assign the secrets scan to a step, name its token source, and add a skip rule.
  - Extend the sentinel test in steps 7 and 8.
  - Add an Inspector pass criterion.

### M22. Most steps have no time box and no done-check - Severity: Major
* **Reviewer Lens:** `egm-style`, `egm-implementation-readiness`
* **Affected Scope:** Lines 314, 328–351
* **Problem:**
  - Only step 1, step 10 and the review rounds have times. "The cut triggers there apply" is not defined in this doc.
  - "Ends green" has no command, and the Stryker floors have no enforcing flag.
  - Step 1's harness has no check. Step 8 leaves out the Inspector check that the 2:45 trigger depends on.
* **Fix:** Use one header form per step, `N. Name [IDs] (start–end)`, with the times copied from the brief. Add a one-line done-check per step, for example "`dotnet test --filter Step=3` green; `dotnet stryker -f stryker-budget.json` ≥ 90". Link the cut order.

### M23. The plan doesn't say what happens to a cut journey's red E2E test - Severity: Major
* **Reviewer Lens:** `egm-style`, `egm-implementation-readiness`
* **Affected Scope:** Lines 326, 397
* **Problem:** "Moves to NEXT.md with its test" doesn't say whether the test is deleted, skipped or left failing. That conflicts with "every step ends green", with a green suite, and with "a cut means not started".
* **Fix:** "A cut journey's test is committed with `[Fact(Skip = "cut: see NEXT.md")]`, or not written; NEXT.md names it."

### M24. Requirement-ID naming in tests is unusable, and the promised traceability table is missing - Severity: Major
* **Reviewer Lens:** `egm-style`
* **Affected Scope:** Line 386 (with lines 34, 351)
* **Problem:**
  - "Requirement IDs in the test names" gives no format, and "R1.3" is not a valid C# identifier.
  - Steps 1 and 10 cite no IDs, so DOC-README and DOC-NEXT have no step.
  - Line 34 promises a traceability table that the plan doesn't contain.
* **Fix:** State the convention (for example `R1_3_…`, `XDUP_…`). Add DOC-README and DOC-NEXT to step 10. Add the table, or remove the promise.

---

### Nits

Each nit gives its lens, its line(s), the problem and the fix.

1. **`egm-implementation-readiness`, `egm-codebase-details`, line 365: CUJ 5's "`height_cm` or null" asserts almost nothing.**
   Fixtures allow exact values: 198 for #346 and 188 for #149. Also assert `fetched_at` as ISO 8601 with Z, and `{id: 732, name: "Ironman"}`.
2. **`egm-codebase-details`, lines 329, 336: Dagger and Shaker Heights are the same live record, #198.**
   Dagger's "0 kg" exists only in akabab `all.json`, which isn't copied. State that this case uses a synthetic input or the akabab file.
3. **`egm-implementation-readiness`, line 329: "Re-map on startup" needs the repository (step 5) and host startup (steps 7–8).**
   Move it to step 5 and wire it in steps 7–8.
4. **`egm-implementation-readiness`, line 337: "Heroes sharing a name never render the same summary text" is trivially true, because `#id` is in the summary.**
   Strengthen it: the summaries must differ in more than `#id` when the full name or publisher differs.
5. **`egm-implementation-readiness`, line 396: `-warnaserror` duplicates TreatWarningsAsErrors in `Directory.Build.props`.**
   Keep only one.
6. **`egm-codebase-details`, line 374: the .NET 10 `dotnet new sln` creates `.slnx` by default *[assumption]*.**
   Name `Heroes.slnx`, or use `--format sln`.
7. **`egm-codebase-details`, line 357: WebApplicationFactory may not apply settings read before `Build()`, and `MapStaticAssets` needs its manifest under WAF *[assumption]*.**
   Use `UseSetting` or environment variables, and add a "host boots, GET / returns 200" smoke test to step 1.
8. **`egm-codebase-details`, line 357: temporary database cleanup on Windows needs `SqliteConnection.ClearAllPools()` or `Pooling=False`, and the MCP child must exit first.**
   State this in the harness.
9. **`egm-style`, lines 334, 343, 350: the italic review-round lines render inside the step above them; line 350 renders inside the "Snapshot paging" bullet.**
   Move them out of the list.
10. **`egm-style`, lines 331, 357, 378, 397: "fixtures mode", "Fixture mode" and "Fixtures mode" all appear.**
    Use `Mode=Fixtures` throughout.
11. **`egm-style`, lines 398, 344, 389, 397: "floor" means both required scope and mutation thresholds, and the scope meaning is defined only in the brief.**
    Define it once. On line 398, write "mutation-score thresholds".
12. **`egm-style`, line 397: "Every step starts with failing property tests" contradicts the step 10 exemption.**
    Add "except step 10".
13. **`egm-style`, line 357: "tombstones about 250 ids" is jargon.**
    Write "adds about 250 ids to `absent_ids` (732 minus 481)".
14. **`egm-style`, lines 326, 355, 359: "user journey", "journey" and "CUJ" are mixed.**
    Use "CUJ" after the first mention and link it to the CUJ table.
15. **`egm-style`, line 342: step 8 is labelled high but drops the model test that high requires.**
    Label it "high (model test waived: stateless)".
16. **`egm-style`, line 316: "standard = + property tests" is cryptic, and the test-rigor skill reference has no link.**
    Write "basic plus property tests".
17. **`egm-style`, lines 325, 318, 351: "rule" means both a process rule and a testable invariant, and step 10's reason is circular.**
    Use "invariant" for the second meaning.
18. **`egm-style`, lines 328–351: the tier text has no fixed order.**
    Use one template per step: Tier / Why / E2E / Properties / Examples / Mutation / Cost.
19. **`egm-style`, lines 365, 367: the tool calls mix positional and named arguments, and #149 is unnamed.**
    Write `get_hero(ids=[346, 149])`, noting that #149 is Captain America, and `build_squad(size=4, stats=[...])`.
20. **`egm-style`, line 397: "8 for the floor and extras" is ambiguous.**
    Write "6 floor (CUJ 1–5, 8) + 2 extras (CUJ 6, 7)".
21. **`egm-style`, line 328: "three test projects" plus the E2E harness make four test projects in the Files table; line 330 also lists CsCheck as a step-3 cost although every step needs it.**
    Fix the count and the cost line.
22. **`egm-style`, lines 314, 344, 389–391, 402: wording.**
    - Line 314: "written before it" has an unclear "it".
    - Lines 389–390: "before the clock".
    - Line 389: "wins over".
    - Line 389: "E2E test before its step is done" doesn't match rule 2, which says the test is written red at the start of the step.
    - Line 391: "overrule log" is undefined.
    - Line 344: "the 3:25 stop" doesn't match the brief's 4-hour stop.
    - Line 402: "EGM" is undefined.

    Fix each.

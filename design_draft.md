# Hero lookup: agent-ready, honest about unknowns and data age

*   **Author:** Joe Luo
*   **Status:** Draft
*   **Date:** 2026-12-20

--------------------------------------------------------------------------------

## Overview

A small product over [superheroapi.com](https://superheroapi.com/) for two users: a person checking a hero's details, and an AI agent acting for them. One .NET 10 solution holds three projects:

*   **Heroes.Core:** the model, mapper, API client, request budget, SQLite store and catalogue sweep.
*   **Heroes.Web:** a server-rendered web UI.
*   **Heroes.Mcp:** an MCP server over stdio.

Both hosts read one SQLite cache and share one request budget. The product says when a value is unknown and how old each record is, rather than spending budget to keep data fresh. Background and the reasoning behind each decision are in [concepts_brief.md](concepts_brief.md).

## The Problem

The source API is slow (0.8–1.6 s a call) and its data is messy:

*   Heights and weights come as strings in two units.
*   `"null"` and `"-"` appear as text.
*   Names repeat: 13 repeated names in `/search/a` alone.
*   Every error comes back as HTTP 200.

We may spend only 10 requests a minute and 500 a day. The token can only be sent in the URL path.

A person who reads an unknown height as 0 cm, or picks the wrong Batman, carries a wrong fact into their work. An agent does the same at scale: it repeats what it is given, so a null read as zero, or a record with no age, travels further. The product has to answer lookups from its own cache, label every unknown and every record's age, and keep working when the API or the budget runs out.

## Goals

Each goal has an ID that tests and the traceability table refer to. The first nine come from the brief.

| ID | Goal | Measured by |
| --- | --- | --- |
| R1.1 | Fetch heroes with name, appearance and powerstats | Every hero the sweep finds is stored and mapped |
| R1.2 | Never exceed 10 requests in any 60 s or 500 in any 24 h, across both processes | Two processes racing for the last slot: exactly one wins; `api_calls` never shows an 11th call in a minute |
| R1.3 | Use our own model; unknown is never shown as a value | A census test over the 481 live records: every height, weight and stat parses or is classed as unknown |
| R1.4 | Serve repeated queries from the cache, and record when each hero was fetched | With a complete catalogue, a search miss or a hero lookup reserves zero requests; every card and tool result shows `fetched_at` |
| R1.5 | Rate limits, timeouts and bad responses don't crash the product or show raw errors | Each fault mode shows fixed wording in the UI and a coded MCP error; the hosts keep running |
| R1.6 | The token is never committed, logged or shown | A sentinel-token test across every fault mode finds it in no log, exception, page, /health output or MCP result |
| R2.1 | A list of heroes with search and paging | Search by name over the cache; 20 a page |
| R2.2 | A hero card with image, gender, race, height, weight, eye and hair colour | The card renders all seven fields, with "Unknown" or a placeholder where needed |
| R3.1 | Hero search and details for an agent, from the same cache | `search_heroes` and `get_hero` work in MCP Inspector and in Claude Code |
| OPT-SQUAD | A squad tool: size and stats in, team with a reason per hero out | Deterministic table tests; one live call from Claude Code |
| X-STAT | Agents can ask stat questions ("intelligence over 90") | `search_heroes` filters and sorts by a stat, excluding and counting unknowns |
| X-DUP | Heroes who share a name are never confused, and one person under several ids is shown as one person | Every row, card, squad line and tool result shows name, full name (if any), publisher and `#id`. Cards and `get_hero` list the person's other records ("Also appears as: Giant-Man #282 …"). A squad never holds two records of one person |
| DOC-README | Setup, run, runbook, and how the time was spent | A cold start from a fresh clone, following only the README |
| DOC-NEXT | What we'd do next, including every cut item | NEXT.md exists and has a line for each cut |

## Non-Goals

*   Login or user accounts. Kestrel listens on localhost only.
*   MCP authentication or network transport. It runs over stdio only.
*   Hosting, containers, CI and deployment.
*   More than one instance of each host. Postgres and a shared limiter are named swaps behind the seams.
*   Editing hero data.
*   Seeding from akabab's dataset. We have a token, and the brief gives akabab the same budget.
*   OpenTelemetry tracing.
*   Counting the budget in heroes rather than requests. The `units` seam keeps that change small.

## Open Questions

*   None. The brainstorm resolved every open decision; see the brief's "Key Decisions".

## Critical User Journeys (CUJs)

| # | Given | When | Then |
| --- | --- | --- | --- |
| 1 | The catalogue is complete | A person searches "batman" and opens #69 | Rows read "Batman, Terry McGinnis, DC Comics, #69" and "Batman, Bruce Wayne, DC Comics, #70". The card shows 7 appearance fields, with "Unknown" where needed, plus "Data from … UTC (n days old)". No API call |
| 2 | An empty database and a valid token | Web starts | The sweep loads the catalogue in about 10–20 requests, at most 6 a minute. The list shows "Catalogue loading: N of 732 ids checked" until it finishes |
| 3 | The minute or day budget is spent | A person searches for a name the cache lacks before the catalogue is complete | The cached results still show, with the fixed budget message and a "try again after HH:MM UTC" time |
| 4 | The token is rejected ("access denied") | Any process tries a call | Both processes stop calling the API. The UI shows saved data with "Live lookups are unavailable"; MCP returns `config_error`; /health shows `denied` |
| 5 | The catalogue is complete | An agent asks "who is taller, Iron Man or Captain America?" | One `get_hero` call with both ids returns `height_cm` (or null, stated as unknown), `fetched_at`, and Iron Man's `also_appears_as` (Ironman #732) |
| 6 | The catalogue is complete | An agent asks for heroes with intelligence over 90 | `search_heroes(stat=intelligence, min=91)` returns matches, plus `excluded_unknown` |
| 7 | The catalogue is complete | An agent asks for a squad of 4 for speed and intelligence | `build_squad` returns 4 labelled heroes, a reason for each, and a pool line |
| 8 | Web has never run (empty database) | The agent client starts the MCP server and searches | It returns `catalogue_loading` with "start the web app once to load the catalogue" |

## Technical Plan (Architecture)

```text
 Person ──HTTP──> Heroes.Web (Blazor static SSR, localhost)       Agent ──stdio──> Heroes.Mcp
                    │  SweepWorker (BackgroundService)                              │
                    └──────────────┬───────────────────────────────────────────────┘
                                   v
                    Heroes.Core: HeroService · CatalogueSweep · HeroMapper · SquadBuilder
                                   │                         │
                     IHeroRepository + IRequestBudget     IHeroApiClient
                                   │                         │ handlers: Timeout → Fault/Fixture → Token
                      SQLite file (WAL), one absolute path   v
                                                        superheroapi.com
```

Both hosts call the same Core. Only Web runs the sweep. Both may call the API on a cache miss before the catalogue is complete, and every call passes through one reservation in SQLite.

### Storage

SQLite in WAL mode with `busy_timeout=5000`. Timestamps are Unix milliseconds in UTC. A `SchemaInitializer` in Core runs under `BEGIN IMMEDIATE`, sets `PRAGMA user_version` and only adds tables or columns. Both hosts call it at startup.

```sql
CREATE TABLE heroes(
  id INTEGER PRIMARY KEY, name TEXT NOT NULL, name_norm TEXT NOT NULL, full_name TEXT, person_key TEXT,
  publisher TEXT, alignment TEXT, gender TEXT, race TEXT, height_cm INTEGER, weight_kg INTEGER,
  eye_colour TEXT, hair_colour TEXT, intelligence INTEGER, strength INTEGER, speed INTEGER,
  durability INTEGER, power INTEGER, combat INTEGER,
  raw_json TEXT NOT NULL, mapper_version INTEGER NOT NULL,
  added_at INTEGER NOT NULL, fetched_at INTEGER NOT NULL);
CREATE TABLE api_calls(
  id INTEGER PRIMARY KEY, at_ms INTEGER NOT NULL, caller TEXT NOT NULL,  -- warmer | web | mcp:<tool>
  kind TEXT NOT NULL, target TEXT NOT NULL, units INTEGER NOT NULL DEFAULT 1,
  outcome TEXT, duration_ms INTEGER, heroes_returned INTEGER);
CREATE INDEX api_calls_at ON api_calls(at_ms);
CREATE INDEX heroes_person ON heroes(person_key);
CREATE TABLE absent_ids(id INTEGER PRIMARY KEY, checked_at INTEGER NOT NULL);
CREATE TABLE kv(key TEXT PRIMARY KEY, value TEXT NOT NULL);
-- kv keys: auth_state (ok|missing|denied), cycle_started_at, letters_done,
-- catalogue_complete, max_known_id, sweep_completed_at, last_success_at,
-- last_failure_kind, paused_until
```

*   **Upsert:** `INSERT … ON CONFLICT(id) DO UPDATE SET` every column except `added_at`. Never `INSERT OR REPLACE`, which resets `added_at`.
*   **Re-mapping:** at startup, rows with an older `mapper_version` are re-mapped from `raw_json`, and `fetched_at` stays unchanged.
*   **Reset:** `--reset-cache` deletes `heroes`, `absent_ids` and the sweep keys. It never touches `api_calls`.

### Request budget

The budget is a rolling window over `api_calls`. Each request is reserved in one statement inside `BEGIN IMMEDIATE`, which `Microsoft.Data.Sqlite` issues by default, and committed before the HTTP call:

```sql
INSERT INTO api_calls(at_ms, caller, kind, target, units)
SELECT @now, @caller, @kind, @target, @units
WHERE (SELECT IFNULL(SUM(units),0) FROM api_calls WHERE at_ms > @now - 60000) + @units <= 10
  AND (SELECT IFNULL(SUM(units),0) FROM api_calls WHERE at_ms > @now - 86400000) + @units <= 500
  AND (SELECT IFNULL(SUM(units),0) FROM api_calls WHERE caller LIKE @callerGroup AND at_ms > @now - 60000) + @units <= @callerMinuteCap
  AND (SELECT IFNULL(SUM(units),0) FROM api_calls WHERE caller LIKE @callerGroup AND at_ms > @now - 86400000) + @units <= @callerDayCap;
```

*   **Rows affected:** 0 means refused. The refusal carries `retry_after`, the moment the oldest blocking row leaves its window.
*   **Recording the outcome:** after the call, an `UPDATE` fills `outcome`, `duration_ms` and `heroes_returned`.
*   **What counts:** every attempt, including timeouts and errors that come back as HTTP 200. There are no automatic retries.
*   **Units:** `units` is 1 per request (see Non-Goals).
*   **Before reserving:** a caller reads `auth_state` and `paused_until` from `kv`. It makes no reservation unless `auth_state = ok` and `paused_until` has passed.

| Caller | Per minute | Per 24 h |
| --- | --- | --- |
| warmer | 6 | 400 |
| mcp:* | 2 | 75 |
| web | whatever is left: at least 2 a minute and 25 a day are always free | |

### Catalogue sweep

`CatalogueSweep.RunOnceAsync(now)` runs inside `SweepWorker`, which starts with `await Task.Yield()` and wraps each iteration in try/catch. It runs when the heroes table is empty, or when the oldest `fetched_at` is past the time-to-live (`Sweep:Ttl`, 7 days). It skips everything unless `auth_state = ok`.

1.  Run `/search/{x}` for each of the 8 strings `a`, `o`, `e`, `i`, `-`, `u`, `s`, `q` not already in `letters_done` for this cycle, then upsert the results. "Character not found" means the letter is done. These 8 cover all 563 names in akabab's dataset. They aren't checked against the live catalogue: step 3 fetches any hero they miss, so a first cycle can cost more than the expected 10–20 requests, but nothing goes missing.
2.  Set `max_known_id` to the larger of the highest id seen and `Catalogue:MaxKnownId` (732).
3.  For each id from 1 to `max_known_id` that is in neither `heroes` nor `absent_ids`, call `/id`. "Invalid id" adds the id to `absent_ids`.
4.  Set `catalogue_complete = 1` and `sweep_completed_at`.

A refusal waits until `retry_after`, and a restart resumes from `letters_done` and the stored rows. A hero missing from a refresh keeps its old `fetched_at`.

### Mapping

DTOs are all strings, using `[JsonPropertyName]` for hyphenated keys. An envelope DTO branches on `response`. The mapper never throws: an unparseable value becomes null, a bad hero is skipped and logged, and the rest of the response is cached.

| Source | Rule |
| --- | --- |
| Unknown text | `null`, `""`, `"-"`, `"null"` (any case) → null |
| Height `[imperial, metric]` | `"N cm"` → N. `"N meters"` → round(N×100). Anything else, including `"0 cm"`, `"0 kg"` (Dagger) or an array that isn't 2 long (`["Shaker Heights, Ohio"]`) → null. Never fall back to the imperial value |
| Weight | `"N kg"` → N. `"N tons"` → N×1000, as metric tonnes, with thousands commas stripped. `"0 kg"` → null |
| Powerstats | Integer text → int, with no cap at 100 (Stardust has 110). `"0"` is a real value (Franklin Storm's power); `"null"` → null |
| Gender, alignment | Known values only, otherwise null |
| Publisher | Kept as given. It can hold another hero's name ("Archangel"), so it's never used to tell heroes apart |
| Same person | `person_key` = the full name trimmed, lower-cased and with whitespace collapsed; null when the full name is unknown. Records sharing a key are one person: Iron Man #346 and Ironman #732 (identical copies); Hank Pym as Ant-Man, Giant-Man, Goliath and Yellowjacket. A shared hero name alone never groups records (Batman #69 and #70 are different people). The publisher-names-the-alias link is evidence shown in tests, not a condition |
| Errors in a 200 body | "character with given name not found" → empty result. "invalid id" → absent. "access denied" → denied. Other text, HTML or bad JSON → upstream error |

### Lookup rules (HeroService)

*   **Search:** a case-insensitive substring match on `name_norm`, ordered by name and then id, 20 a page. The same rule serves web and MCP.
*   **Cache miss when the catalogue is complete:** the answer is "not found", with the catalogue's size and age, at zero cost.
*   **Cache miss before the catalogue is complete:**
    *   One `/search/{Uri.EscapeDataString(q)}` call, within the caller's share.
    *   A negative result is remembered for that normalised query until the sweep ends.
*   **An id above `max_known_id`, or in `absent_ids`:** "not found", with no call.

### Failures

Each failure's web message ends with "Reference: {TraceIdentifier}", and the failure is logged once with that reference. Every MCP error has the shape `{code, retryable, retry_after?, message}`, with `isError` set.

| Cause | Detected by | Web text (cached data still shown) | MCP code |
| --- | --- | --- | --- |
| Minute budget refused | 0 rows reserved | "New lookups are paused to stay within the data provider's limit of 10 a minute. Saved heroes are still shown. Try again after HH:MM UTC." | `budget_minute`, retryable |
| Day budget refused | 0 rows reserved | Same, with "500 a day" | `budget_day`, retryable |
| Timeout (10 s) | Timeout handler | "The data provider didn't answer in time. Saved heroes are still shown." | `upstream_timeout`, retryable |
| Bad body, HTML or 5xx | Parse or status | "The data provider sent a response we couldn't read. Saved heroes are still shown." | `upstream_error`, retryable |
| Real 429 or 503 | Status | As the minute budget. Writes `paused_until` = now + 60 s | `upstream_error`, retry_after |
| Access denied, or no token | Body or config | "Live lookups are unavailable; showing saved data." Sets `auth_state` | `config_error`, not retryable: "the server's API token is missing or was rejected; tell the operator" |
| Database busy past the timeout | `SqliteException` | "Something went wrong on our side." | `internal_error`, retryable |

A cached hero returned while a call fails is a success, carrying `stale` and a `notice` field.

### MCP contract (Heroes.Mcp)

The server uses `AddMcpServer().WithStdioServerTransport().WithToolsFromAssembly()`. All console logging goes to stderr (`LogToStandardErrorThreshold = Trace`). The tools are read-only and annotated as such. Their descriptions say:
*   null means unknown, never 0;
*   names repeat, so use the id;
*   data comes from a cache with an age.

Every result includes `catalogue: {heroes_cached, max_known_id, complete, sweep_completed_at}`.

| Tool | Input | Output |
| --- | --- | --- |
| `search_heroes` | `query?` (≤ 50 chars), `page?` (≥ 1). X-STAT adds `stat?`, `min?`, `sort_by?` (name or stat) and `order?` | `heroes: [{id, name, full_name, publisher, alignment, fetched_at, stat_value?}]`, `page`, `total`, `next_page`, `excluded_unknown` |
| `get_hero` | `ids`: 1–10 integers | `heroes: [HeroDto]`, `not_found: [id]`, `server_time` |
| `build_squad` | `size` 1–10, `stats`: 1–6 of the six names, `alignment?` | `squad: [{id, name, full_name, publisher, stats, reason, fetched_at}]`, `per_stat: {best, average}`, `pool: {eligible, left_out_unknown, left_out_alignment}` |

*   **`HeroDto`** has `id`, `name`, `full_name`, `publisher`, `alignment`, `gender`, `race`, `height_cm`, `weight_kg`, `eye_colour` and `hair_colour`, plus:
    *   `powerstats`: six nullable ints;
    *   `image_url`, or null;
    *   `fetched_at`, as ISO 8601 with Z;
    *   `age_hours`;
    *   `stale`, true past the time-to-live;
    *   `unknown_fields`;
    *   `also_appears_as: [{id, name}]`, the other records of the same person.
*   **Text summary:** the same words as the structured result.

### Web (Heroes.Web)

The project is created with `dotnet new blazor --interactivity None`. `blazor.web.js` stays, for enhanced navigation. No `@rendermode` anywhere. The product has no page scripts of its own.

*   **`/?q=&page=`:**
    *   A GET search form and the catalogue status line.
    *   "Oldest data on this page: …".
    *   20 rows. Each is a closed `<details>`: the summary reads "Name, Full name, Publisher, #id · alignment", and the body is a `HeroCard`.
*   **`HeroCard`:** a pure component taking `HeroView`.
    *   A name bar and a type line (publisher · alignment).
    *   The image with `loading="lazy"`, falling back to `placeholder-md.jpg` captioned "No image available", plus an `onerror` fallback.
    *   The 7 appearance fields, showing "Unknown" for null. Heights of 1,000 cm or more show in metres, weights of 10,000 kg or more in tonnes.
    *   "Data from 20 Dec 2026 14:02 UTC (3 days old)", with "over 7 days old" past the time-to-live.
    *   "Also appears as: Giant-Man #282, Goliath #292, Yellowjacket #726" when other records share the `person_key`. These become links once the `open=` permalink exists.
*   **Images:**
    *   URL: `https://raw.githubusercontent.com/akabab/superhero-api/master/.backup/images/lg/{escaped file}`, looked up in an embedded `images-lg.json` (id → file). No slug rule.
    *   Verify in the network tab that closed panels defer image loads. If they don't, one delegated `toggle` listener on `document`, in the capture phase, from `App.razor`, sets `src`. It survives enhanced navigation.
*   **`/health`:** JSON read from SQLite only: database path, `auth_state`, catalogue progress, budget used this minute and this day with the reset times, `last_success_at` and `last_failure_kind`.
*   **Extras, in build order after the floor:**
    *   `open=` and a `/heroes/{id}` permalink, rendered as `<details open>`;
    *   an image cache served at `/img/{id}`;
    *   snapshot paging (`snapshot=` plus `added_at`; the banner only while the catalogue is incomplete).

### Token, configuration and logging

| Setting | Notes |
| --- | --- |
| `Heroes:DatabasePath` | Required and absolute, or startup fails. Logged at startup (MCP to stderr) and shown on /health |
| `SuperheroApi:Token` | From user secrets, loaded explicitly with `AddUserSecrets<Program>(optional: true)` and the same `UserSecretsId` in both projects, or from the `SuperheroApi__Token` environment variable |
| `SuperheroApi:Mode` | `Live` or `Fixtures`. `Fixtures` serves the saved spike responses and is the development default |
| `SuperheroApi:Fault` | `none`, `timeout`, `error_body`, `bad_json`, `access_denied` or `budget_exhausted` |
| `Sweep:Ttl`, `Catalogue:MaxKnownId` | 7 days, and 732 |

*   **Loggers:** `ConfigureHttpClientDefaults(b => b.RemoveAllLoggers())`.
*   **Handler order:** Timeout → Fault/Fixture → Token. The token handler is innermost and is the only code that sees the token. The code above it uses relative paths.
*   **Exceptions:** wrapped without the URI. `UseExceptionHandler` runs in every environment.
*   **One log line per API call:** caller, kind, target (the letter or id, never a URL), outcome, duration, heroes returned, and the budget left.

### Squad (OPT-SQUAD)

`SquadBuilder.Build(pool, request)` is a pure function in Core. The MCP tool is a thin wrapper around it.

*   **Pool:** cached heroes with every chosen stat known, filtered by alignment if given. Heroes left out are counted.
*   **Squad score:** for each chosen stat, the best member's value; then the average of those across the chosen stats.
*   **Picking:**
    *   Start with the hero who has the highest average.
    *   Then repeatedly add the hero who raises the squad score most. Ties go to the higher average, then the lower id.
    *   Once every chosen stat is at its pool best, fill by average.
*   **Reasons:** one line per hero, built from the same numbers.
*   **Duplicate names:** nothing is removed for sharing a hero name, and every line is labelled.
*   **Same person:** once a record is picked, the other records with its `person_key` become ineligible. The result lists them under `pool.left_out_same_person`, for example "Ironman #732: same person as Iron Man #346 (Tony Stark)". Records with a null `person_key` are never grouped.

### Seams

| Seam | Today | Production swap |
| --- | --- | --- |
| `IHeroRepository` | SQLite | Postgres |
| `IRequestBudget` | SQLite `api_calls` | A shared limiter, such as Redis |
| `IHeroApiClient` | Live or Fixtures | Unchanged |
| `IImageIndex` | Embedded listing | Image cache or CDN |
| `TimeProvider` | System | `FakeTimeProvider` in tests |
| MCP transport | stdio | `WithHttpTransport()` + `MapMcp()` with OAuth. The SDK is the boundary, so no interface of our own |

## Alternatives Considered

| Alternative | Pros | Why it was not chosen |
| --- | --- | --- |
| **Build the plan's original mechanisms:** separate bootstrap and per-id refresh, an API call on every miss, a card fragment fetched by JavaScript, mapped columns only | Closest to the first plan | Rejected by author: they were designed for per-hero loading, which search returning full records removed. Per-id refresh also costs about 731 requests on the day every hero expires |
| **Cut what the preload makes less necessary** (snapshot paging, the MCP share, and the rest) | Saves build time | Rejected by author: every capability stays. The cut order and time triggers protect the stop instead |
| **MCP inside Heroes.Web over streamable HTTP** | One process: no two-writer SQLite, no cross-process budget, no empty-database start | Rejected: it opens a network port and makes authentication a live question. It's the named production swap |
| **MCP only reads the cache and queues fetches for the warmer** | One process holds the token and writes the budget | Deferred to NEXT.md: MCP would depend on Web running, and the atomic reservation already makes two callers safe |
| **Calendar UTC day for the 500 limit** | Simple counter | Rejected: it allows about 1,000 requests around midnight. The rolling window uses the same table and query as the minute check |
| **The standard resilience handler (3 retries, circuit breaker)** | Off the shelf | Rejected: hidden retries are unreserved budget spend, and every API error comes back as HTTP 200, so they only ever fire on transport faults |
| **A redacting logger wrapper** | Catches leaks anywhere | Rejected: it misses exception pages and encoded forms. Removing the HttpClient loggers, putting the token in the innermost handler and a sentinel test are cheaper and can be checked |
| **Seeding from akabab `all.json`** | No API calls | Rejected: the brief gives akabab the same budget, and the live sweep costs about 10–20 requests |
| **A full sweep of 27 searches (`a`–`z` and `-`)** | Doesn't depend on letters derived from akabab | Rejected by author: about 19 more requests a cycle. The id gap-fill already catches any hero the 8 letters miss |
| **Redis or Postgres now** | Ready for several instances | Rejected for one laptop. Named as swaps behind `IRequestBudget` and `IHeroRepository` |
| **Image URLs from the brief's slug rule** | No listing file | Rejected: it misses Ra's al Ghul and can't name heroes that akabab's dataset lacks. Uses the folder listing instead |
| **Remove `blazor.web.js`** | No enhanced-navigation traps | Rejected by author: keeps smooth paging. The product has no page scripts, so the main trap doesn't apply |
| **Same person: label only, or dedupe only in the squad** | No or little code | Rejected by author in favour of linking aliases everywhere. Label only lets a squad hold Iron Man and Ironman; a squad-only dedupe hides the link from both users |
| **One hero per name in a squad (keep the strongest)** | Avoids two "Batman" lines | Rejected by author: heroes who share a name are different people (Peter Parker, Miles Morales) |
| **A configurable budget unit (requests or heroes)** | Ready if the limit means heroes | Not built: the brief says requests. The `units` column keeps the change to about 15 minutes |
| **EF Core with migrations** | Familiar | Rejected: hand-written SQL with `user_version` keeps the reservation SQL visible, and avoids two processes racing on migrations |

## Detailed Implementation Plan

The clock starts at step 1. SPEC.md (this doc) and CLAUDE.md are written before it. Each step ends green and is committed; extras are one commit each. Step times follow the schedule in [concepts_brief.md](concepts_brief.md#1-the-schedule-and-the-stop), and the cut triggers there apply.

Test tiers (defined in dev-flow's test-rigor skill): basic = examples, error cases and boundaries; standard = + property tests; high = + model-based and mutation tests; critical = + bounded model checking; proven = + formal proof.

**Two rules for every step (set by the author):**

1.  **Property-first TDD.** Each step starts red:
    *   First, its properties: CsCheck generators over the fixture heroes and random inputs.
    *   Then the examples for the named cases.
    *   Then the code.

    So every step with a rule to state is at least `standard`. A step with no rule to state (documentation) says "no property", with the reason, rather than inventing a weak one.
2.  **An end-to-end test for every user journey.** Each CUJ has one test that walks it through the real entry points: HTTP into Heroes.Web, and stdio into the built Heroes.Mcp, both on one temporary database file. The test is written red at the start of the step that delivers the journey (outside-in), as listed in [End-to-end tests](#end-to-end-tests-one-per-user-journey). A journey whose step is cut moves to NEXT.md with its test.

1.  **Skeleton (0:00–0:15).** Solution, three projects, three test projects, central package pins, `Heroes:DatabasePath` validation, `SchemaInitializer` (WAL, `busy_timeout`, `user_version`, the DDL), README skeleton, NEXT.md seeded, and the `Heroes.E2E` harness (no journeys yet). — **standard**: property: for any number of concurrent initializers (1–8) on any mix of empty and existing files, the schema ends at the same `user_version` with no error; examples: a missing or relative path fails fast.
2.  **Mapper (R1.1, R1.3, X-DUP).** String DTOs, envelope, `HeroMapper`, `person_key`, `mapper_version`, re-map on startup. — **standard**: a parser; properties: never throws on any string, an unknown is never a number, metres and tons scale to cm and kg; plus a census test over the 481-hero fixture and the named cases (Dagger, Shaker Heights, Franklin Storm, Stardust, Iron Man and Ironman).
3.  **Request budget (R1.2).** `IRequestBudget` over `api_calls`: the reservation statement, caller caps, rolling windows, `retry_after`, the outcome update, the `auth_state` and `paused_until` check. — **critical**: a safety limit under concurrency; adds a bounded counterexample search with CsCheck's parallel linearizability check (2–3 callers, up to 12 operations each, against a single-threaded model), a two-connection race for the last slot, `FakeTimeProvider` window edges, and Stryker.NET at 90% on the budget class. Cost: CsCheck and Stryker.NET (a dotnet tool), about 15 extra minutes.
4.  **API client and failure mapping (R1.5, R1.6).** `IHeroApiClient`, the handler chain (Timeout → Fault/Fixture → Token), loggers removed, envelope errors to the failure kinds, `auth_state` shared in `kv`, fixtures mode. — **high**: the token is a security boundary and the failure kinds are a contract; adds a model test of `auth_state` (ok, missing, denied) across two clients, the sentinel-token test over every fault mode, and Stryker.NET at 80% on the error mapping.
5.  **Repository and lookup rules (R1.4, R2.1).** `IHeroRepository` (upsert keeping `added_at`, search, alias lookup), `HeroService` (a miss is an answer once the catalogue is complete, absent ids, the negative cache, escaped names). — **standard**: business rules; properties: a complete catalogue never reserves a request, an upsert never changes `added_at`, search ordering is total.
6.  **Catalogue sweep (R1.1, R1.4).** `CatalogueSweep.RunOnceAsync`, `letters_done` resume, gap-fill, `absent_ids`, `SweepWorker` with `Task.Yield` and per-iteration catch. — **high**: stateful, with resume; adds a model test (random sequences of run, refuse, crash and restart against a fake API, compared with "every valid id eventually stored, no letter repeated in a cycle"), and Stryker.NET at 80%.
    *Review round 1 (1:30–1:45) on steps 1–6.*
7.  **Web floor (R2.1, R2.2, X-DUP, /health).** `Home.razor` (GET search, paging, status line, oldest-data line, failure messages with a reference), `HeroCard`, image index and placeholder, `/health`, `UseExceptionHandler`, `--reset-cache`. — **standard**: E2E for CUJ 1–4 first, then properties over every fixture hero:
    *   no card shows a number where the model has null, and none shows "0 cm" or "0 kg";
    *   every row carries its `#id`;
    *   heroes sharing a name never render the same summary text;
    *   every card's image is either an indexed file or the placeholder.

    Examples: each failure wording; /health has no token.
8.  **MCP floor (R3.1).** `Heroes.Mcp` (stdio, logging to stderr, explicit user secrets), `search_heroes` and `get_hero`, `catalogue` status, error results, `.mcp.json` launching the built DLL. — **high**: a public contract; E2E for CUJ 5 and 8 (and CUJ 4's MCP half) first; adds property tests on the output shapes (null stays null, every hero has `fetched_at` and `#id`), Stryker.NET at 80% on the DTO mapping, and a stdio smoke test that calls `tools/list` on the built server. No model test: the tools hold no state.
    *Review round 2 (2:45–3:00) on steps 7–8 against this doc.*
9.  **Extras, in this order until the 3:25 stop:**
    *   **X-STAT:** stat filter and sort. — **standard**: E2E for CUJ 6; properties: results meet `min`, unknowns are excluded and counted.
    *   **OPT-SQUAD:** `SquadBuilder` and `build_squad`. — **standard**: a pure function; E2E for CUJ 7; properties: size ≤ requested, never two records of one person, deterministic for the same pool, a single stat gives the plain top N.
    *   **`open=` permalink.** — **standard**: property: for any cached id, the permalink renders that hero's card open, and only that one.
    *   **Image cache.** — **standard**: property: any id returns the indexed image or the placeholder, and never a file not in the index.
    *   **Snapshot paging.** — **standard**: a property that inserts between page requests and finds no gaps or repeats.
    *Review round 3 (3:25–3:40): the whole diff, as a pre-PR review.*
10. **Write-up (3:40–4:00).** README (setup, token, run, runbook, how the time was spent), NEXT.md (cuts and next steps), PR description, docs/decisions.md. — **basic**: docs; no property, because there is no rule to state; check: a cold start from a fresh clone, following only the README, ending with the E2E suite green.

**The tiers cost more than the schedule holds.** Steps 3, 4, 6 and 8 at high or critical add CsCheck and Stryker.NET runs to a 75-minute Core block and a 60-minute host block. The approver decides whether to keep these tiers and accept earlier cuts, or to approve lower ones knowingly. The tiers are not lowered here. The two rules above add an E2E project, and properties to steps 1, 7 and the extras, at roughly 20 more minutes across the build.

### End-to-end tests (one per user journey)

`tests/Heroes.E2E` boots Heroes.Web through `WebApplicationFactory` and launches the built Heroes.Mcp through the SDK's `StdioClientTransport`. Both run in fixtures mode, against one temporary database file, with `FakeTimeProvider` so sweep and budget windows move without real waiting. Fixture mode's gap-fill tombstones about 250 ids, which is roughly 40 minutes of real time at 6 a minute. The tests advance the clock instead.

| CUJ | Test | Written in step | Drives |
| --- | --- | --- | --- |
| 1 | `E2E_CUJ1_SearchBatman_ShowsBothLabelled_NoApiCall` | 7 | Web: `/?q=batman`; asserts both summaries, the open card's 7 fields and data age, and no new `api_calls` row |
| 2 | `E2E_CUJ2_ColdStart_SweepLoadsCatalogue_WithinWarmerCap` | 7 | Web on an empty database; advances the clock; asserts the status line, then `catalogue_complete`, and at most 6 warmer rows in any minute |
| 3 | `E2E_CUJ3_BudgetSpent_ShowsCachedResultsAndRetryTime` | 7 | Web with the minute window full and the catalogue incomplete; asserts the cached rows, the fixed wording and the time |
| 4 | `E2E_CUJ4_AccessDenied_BothProcessesStopCalling` | 7 and 8 | `Fault=access_denied`; asserts the web message, MCP `config_error`, /health `denied`, and no later `api_calls` rows from either process |
| 5 | `E2E_CUJ5_Agent_ComparesHeights_InOneCall` | 8 | MCP `get_hero([346, 149])`; asserts `height_cm` or null, `fetched_at`, and Ironman #732 in `also_appears_as` |
| 6 | `E2E_CUJ6_Agent_StatQuery_ExcludesUnknowns` | 9 (X-STAT) | MCP `search_heroes(stat=intelligence, min=91)`; asserts every result is ≥ 91 and `excluded_unknown` > 0 |
| 7 | `E2E_CUJ7_Agent_Squad_OnePerPerson_WithReasons` | 9 (OPT-SQUAD) | MCP `build_squad(4, [speed, intelligence])`; asserts 4 distinct `person_key`s, a reason each and the pool line |
| 8 | `E2E_CUJ8_McpAlone_EmptyDb_SaysCatalogueLoading` | 8 | MCP on a fresh database with no web host; asserts `catalogue_loading` and its message |

### Files

| Path | Change | Why |
| --- | --- | --- |
| `Heroes.sln`, `Directory.Packages.props`, `Directory.Build.props` | Create | One solution; pinned versions (Microsoft.Data.Sqlite, ModelContextProtocol at an exact version, Microsoft.Extensions.TimeProvider.Testing, Microsoft.Extensions.Diagnostics.Testing, xunit, Microsoft.AspNetCore.Mvc.Testing, CsCheck); nullable and warnings as errors |
| `.config/dotnet-tools.json` | Create | Pins Stryker.NET |
| `src/Heroes.Core/Model/` (`Hero`, `HeroView`, `HeroDto`, enums) | Create | Our model, separate from the API's shape |
| `src/Heroes.Core/Api/` (`SuperheroDtos`, `HeroApiClient`, `TimeoutHandler`, `FaultFixtureHandler`, `TokenHandler`) | Create | The client, failure kinds, token kept in the innermost handler |
| `src/Heroes.Core/Api/Fixtures/*.json` | Create (copied from `spike/spike-output/fixtures/superheroapi/`) | Fixtures mode and tests, with no API budget spent |
| `src/Heroes.Core/Mapping/HeroMapper.cs` | Create | The mapping rules |
| `src/Heroes.Core/Storage/` (`SchemaInitializer`, `SqliteHeroRepository`, `SqliteRequestBudget`, `KvStore`) | Create | Schema, upsert, reservation, shared state |
| `src/Heroes.Core/Services/` (`HeroService`, `CatalogueSweep`, `SquadBuilder`, `FailureMessages`) | Create | Lookup rules, sweep, squad, fixed wording |
| `src/Heroes.Core/Images/ImageIndex.cs`, `images-lg.json` | Create (listing from the spike) | Image URL from the folder listing |
| `src/Heroes.Core/ServiceCollectionExtensions.cs` | Create | `AddHeroesCore()`: one composition for both hosts, loggers removed |
| `src/Heroes.Web/` (`Program.cs`, `SweepWorker.cs`, `Components/App.razor`, `Components/Pages/Home.razor`, `Components/HeroCard.razor`, `wwwroot/placeholder/*.jpg`, `appsettings.json`) | Create | The web floor; placeholders copied from `assets/placeholder/` |
| `src/Heroes.Mcp/` (`Program.cs`, `Tools/HeroTools.cs`, `Tools/SquadTool.cs`, `appsettings.json`) | Create | The MCP floor and the squad tool |
| `tests/Heroes.Core.Tests/`, `tests/Heroes.Web.Tests/`, `tests/Heroes.Mcp.Tests/` | Create | The property and example tests named in each step, with requirement IDs in the test names |
| `tests/Heroes.E2E/` | Create | One end-to-end test per user journey, driving both hosts on one database |
| `.mcp.json` | Create | Launches the built MCP DLL; no token |
| `CLAUDE.md` | Create (before the clock) | Working rules: SPEC.md wins; tests are the contract; property tests first, then examples, then code; every user journey has its E2E test before its step is done; no extras until the floor is green; no `@rendermode`; never `INSERT OR REPLACE` |
| `SPEC.md` | Create (before the clock) | This design doc |
| `README.md`, `NEXT.md`, `docs/decisions.md` | Create | Setup and runbook; cuts and next steps; overrule log |
| `concepts_brief.md`, `docs/brainstorm/*` | Keep | Design history |

### Verification Plan

*   **Build:** `dotnet build -warnaserror`
*   **Tests:** `dotnet test` (fixtures mode; no test touches the live API). Every step starts with failing property tests. The E2E project has one test per user journey: 8 for the floor and extras, minus any journey cut to NEXT.md
*   **Mutation:** `dotnet stryker` on the budget, the error mapping, the sweep and the MCP DTO mapping, at the floors in steps 3, 4, 6 and 8
*   **Secrets:** a test that scans the tracked files and test logs for the configured token; `git grep` for the token before every push
*   **MCP:** MCP Inspector (`npx @modelcontextprotocol/inspector`), then one live session in Claude Code
*   **End to end:** a cold start from a fresh clone with only the README; `/health` shows `catalogue.complete = true` and the budget used

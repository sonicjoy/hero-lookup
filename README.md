# Hero lookup

Hero search and details over [superheroapi.com](https://superheroapi.com/), for two kinds of user: a person, through a web page, and an AI agent, through an MCP server. Both answer from a local SQLite cache. The cache says when a value is unknown and shows how old the data is.

The design is [docs/designs/hero-lookup.md](docs/designs/hero-lookup.md). Decisions the author made during the build are in [docs/decisions.md](docs/decisions.md). What is left for later is in [NEXT.md](NEXT.md).

## How it fits together

| Project | What it does |
| --- | --- |
| `src/Heroes.Core` | The shared code: the API client, mapping to our own `Hero` model, the SQLite cache, the request budget, the catalogue sweep, lookups, the squad builder. |
| `src/Heroes.Web` | A Blazor static-SSR page (an A–Z index and search, 100 rows a page, with the chosen hero's trading card beside the list; a status line), `/health`, and the `SweepWorker`. It is the only process that holds the token and calls the API. It listens on localhost only. |
| `src/Heroes.Mcp` | A stdio MCP server with the tools `search_heroes`, `get_hero` and `build_squad`. It opens the same SQLite file read-only. It has no token and makes no API calls. |

**The sweep and the budget.** The sweep fills the cache in the background, one request at a time:

*   8 letter searches (`a o e i - u s q`), which in practice return all 732 heroes;
*   `/id` calls for any id still missing;
*   5 probes past the highest known id, to find new heroes.

Every request is first reserved in the `api_calls` table, within 10 a minute and 500 a day. A complete cycle costs 13 requests. The sweep is a background loop inside Heroes.Web: after a cycle it sleeps until the data is 7 days old, then runs the next one. A Web start with overdue data runs a cycle straight away; MCP alone never refreshes. A failure pauses the sweep, starting at 1 minute and doubling up to 30. There are no automatic retries.

**How the budget is read.** The brief says "no more than 10 requests a minute and 500 a day", then "There are about 730 heroes, so you can't fetch everything on demand". We read the limits as **requests**, as the bold text says. One letter search returns hundreds of heroes, so a full load fits in 13 requests. The second sentence could also mean the limit counts **heroes returned**. That reading is not built, and it is a small change, because the budget already sums a `units` column per request:

*   the sweep uses `/id` only (one hero per request, 1 unit) and skips the letter searches;
*   a first load of about 732 heroes then takes 2 days at 500 a day, and a weekly refresh costs another 732 over about 1.5 days;
*   lookups, the status line and MCP are unchanged; "Catalogue loading" and "Updates paused" already cover the longer load.

**Lookups never call the API.** Search and details read SQLite only, so they still answer when the API is down or the budget is spent. The status line and the MCP `catalogue` block then say so.

## Setup

**Needs:** the .NET SDK 10.0.405 (pinned in `global.json`) and a superheroapi.com access token.

1.  **Restore, build and test.** Every test runs in Fixtures mode against recorded responses, so the tests never call the API:

    ```powershell
    dotnet tool restore
    dotnet build
    dotnet test
    ```

2.  **Choose a database file** outside OneDrive or any other synced folder. The path must be absolute:

    ```powershell
    dotnet user-secrets set "Heroes:DatabasePath" "C:\heroes\heroes.db" --project src/Heroes.Web
    ```

3.  **Store the token** in user secrets, never in a file in the repo. The `Development` environment loads it:

    ```powershell
    dotnet user-secrets set "SuperheroApi:Token" "<your token>" --project src/Heroes.Web
    ```

## Run

**Fixtures mode, the default.** Answers come from the recorded responses, which hold the 732 heroes recorded on 2026-12-20. No request reaches the API:

```powershell
dotnet run --project src/Heroes.Web
```

It opens `http://localhost:5125` (the launch profile, which also sets `Development` so user secrets load). The first sweep fills an empty database in about 2 minutes: 13 requests, one every 10 seconds. The status line shows its progress.

The page opens at the letter A. Pick a letter, or search by name; click a row to show that hero's card on the right (`/?letter=i&open=346` is a shareable link to Iron Man's card). Every link is a plain link, so the page needs no script. MCP pages by 20 full records; the web list pages by 100 names.

**Live mode.** Set Live explicitly. It spends real budget: 13 requests for a full cycle on an already-recorded catalogue, and up to about 740 on a first load if the letter searches fail:

```powershell
dotnet run --project src/Heroes.Web -- --SuperheroApi:Mode=Live
```

**The MCP server.** Publish it first, so a running copy doesn't lock the build output. Then point `HEROES_DB_PATH` at the same database file. The repo's `.mcp.json` passes that variable on:

```powershell
dotnet publish src/Heroes.Mcp -o publish/mcp
$env:HEROES_DB_PATH = "C:\heroes\heroes.db"
```

Then start Claude Code (or MCP Inspector) in this folder, and ask something like "Compare Iron Man's and Captain America's heights", "Which heroes have intelligence over 90?" or "Build a squad of 4 for speed and intelligence".

**Clear the cache.** This deletes the heroes and the sweep state, keeps the request log so the budget still counts, and exits. Start Web again to reload:

```powershell
dotnet run --project src/Heroes.Web -- --reset-cache
```

## Runbook

| You see | It means | Do |
| --- | --- | --- |
| "Catalogue loading: n of m ids checked" | The first sweep is still running | Wait. Search already answers from what is loaded |
| The log shows `http_other (302 → https://…/REDACTED/…)` | The API redirected, so it has moved (the token in the target is replaced). Redirects are never followed | Point `HeroApiHttp.BaseAddress` at the new address; it moved to `www.superheroapi.com/api.php/` on or before 2026-12-20 |
| "Updates paused until HH:MM UTC" | The budget is spent, or the API failed and the sweep is backing off | Nothing. It resumes on its own. `/health` shows `budget` and `last_failure_kind` |
| "Live updates are unavailable; showing saved data." | The API answered "access denied" (a bad or missing token), so the sweep stopped | Fix the token in user secrets and restart Web. The restart clears the denied state |
| "k ids could not be loaded" | Some `/id` calls failed this cycle | Nothing. They are retried in the next cycle |
| MCP returns `catalogue_loading` | Web has never filled this database file, or `HEROES_DB_PATH` points somewhere else | Start Web once against the same file |
| Web refuses to start with a localhost error | `urls`, a Kestrel endpoint or `HTTP_PORTS` asks for a non-loopback address | Bind to `localhost`, `127.0.0.1` or `[::1]` only |

**`/health`** returns the catalogue block, the database path, the budget use (with when each window frees up), and the last success and failure.

**Before a push, run the secrets scan.** It reads the token from user secrets without printing it, passes it to `git grep` on stdin (not on the command line), and searches every commit not yet on a remote plus the working tree. It prints only a count of matches per file, and says how many commits it scanned. "exit 1" means no match. Commit messages are not scanned:

```powershell
$m = dotnet user-secrets list --project src/Heroes.Web | Select-String '^SuperheroApi:Token = (.+)$'; $token = if ($m) { $m.Matches[0].Groups[1].Value } else { $null }; Remove-Variable m; if (-not $token) { "SKIPPED: no token in user secrets, nothing was scanned" } else { $revs = @(git rev-list HEAD --not --remotes); "commits to scan: $($revs.Count)"; if ($revs.Count) { $token | git grep -c -F -f - $revs; "commits: exit $LASTEXITCODE" } else { "commits: SKIPPED, none unpushed" }; $token | git grep -c -F -f - --untracked; "working tree: exit $LASTEXITCODE" }; Remove-Variable token
```

## How the time was spent

The clock started at step 1 on 2026-12-20 at 16:22 UTC. Times are from the start.

| From | To | Work |
| --- | --- | --- |
| 0:00 | 0:03 | Step 1: skeleton, the database path check, the schema |
| 0:03 | 0:26 | Steps 2–6: mapper and fixtures, request budget, API client and fault handlers, repository and lookups, catalogue sweep; one call per letter (an author decision) |
| 0:26 | 1:02 | Review round 1 (correctness, security, simplicity) and two fix sets, each with a fix review |
| 1:02 | 1:19 | Steps 7–8: the web floor and the MCP floor |
| 1:19 | 1:45 | Review round 2 and two fix sets |
| 1:45 | 1:57 | Bounding `max_known_id` (an author decision on a round 1 finding) |
| 1:57 | 2:10 | Step 9: stat search and squad builder |
| 2:10 | — | Review round 3 and this write-up |
| Not timed | | After breaks: the live smoke run (it found the API had moved, see the runbook), status, header and redirect logging, the new base address, a Claude Code session with the MCP tools, then MCP error text with its code and squad "joint best" |

Before the clock, the design was brainstormed, drafted and reviewed, and the 8 letter searches were recorded from the live API. Every step's tests were written first and shown failing. Property tests (CsCheck, pinned seeds) were written first, and from step 8 on by an independent agent that saw only the spec. Each user journey has an end-to-end test against the real hosts. The red runs and test reports are kept outside the repo, under `.review/`.

Status: resolved (2026-12-20; author chose auto accept: 33 fixes applied, S5 M5 declined by author, nits 34-35 declined; body ended at 3,090 words: the 15 cuts were applied but the sweep and refusal fixes added about 250)

# Goldfish Annotated Review Report (re-audit resolution)

**Target:** [`docs/designs/hero-lookup.md`](../hero-lookup.md) (full file, as rewritten on 2026-12-20)

**Findings from:** [zoom_out_reaudit_report.md](zoom_out_reaudit_report.md) (S5) and [implementation_readiness_reaudit_report.md](implementation_readiness_reaudit_report.md) (S9). This is the last audit round: egm-review allows one re-audit per stage.

**Counts:**
- 33 PROPOSE FIX (5 of them merge two findings each);
- 1 DECLINED BY AUTHOR (S5 M5, declined at the gate);
- 1 ESCALATE (the word budget);
- 2 DECLINE (nits).

No CONTEST. Every finding I checked against the doc is accurate.

## Escalated: needs the author

### [E1] S5 M6: the body is about 900 words over budget
- **Proposed edit:** apply all 15 cuts listed in S5 M6. That takes the body to about 2,850 words without losing a decision or a contract.
- **Your call:** stop at about 2,850, or also move the age wording and the MCP description bullets into the plan to reach about 2,500. Reaching 2,500 moves contract text out of the body.

## Blockers

### [1] S5 B1 + S9 M-7: a cycle can still stall for good - Blocker
*   **Scope:** body, Catalogue sweep; step 6; DDL `absent_ids`, `kv`
*   **Problem:** four routes lead to a cycle that never finishes:
    *   failed ids are retried within the same cycle;
    *   a hero the mapper skips is never recorded, so its id is called every 10 s;
    *   a letter that always fails never ends step 1;
    *   nothing says when `letters_done` is cleared.
*   ***AI Suggestion:*** PROPOSE FIX. Use S5's version: it needs no new state, unlike S9's letter→timestamp map.
*   ***Proposed Edit:***
    *   **Finish:** clears `letters_done` in the same transaction that sets `catalogue_complete = 1` and `sweep_completed_at`. An empty `letters_done` with a stale `sweep_completed_at` therefore starts a refresh, and a partly filled `letters_done` resumes the current cycle.
    *   **Gap-fill candidates:** ids in neither table, plus `failed` ids whose `checked_at` is before `coalesce(sweep_completed_at, 0)`.
    *   **Absent rows:** every `/id` result that stores no hero writes an `absent_ids` row: `invalid` for "invalid id", `failed` for everything else, including a record the mapper skips.
    *   **Failing letters:** a letter is marked done once it fails while `pause_ms` is at its 30-minute cap. Gap-fill then fetches its heroes.
    *   **New step 6 property:** against a fake API where some ids and letters always fail, every cycle reaches Finish, and no id or letter is called twice in a cycle.

### [2] S9 NB-1 + S5 M1 + S5 M4: CUJ 3, 4a and 4b can't pass - Blocker
*   **Scope:** body (Catalogue sweep, Failures); step 6; the E2E harness and rows 3, 4a and 4b; Reference `kv`
*   **Problems:**
    *   a seeded, fresh catalogue makes no calls;
    *   a budget refusal writes no state;
    *   line 417 and line 425 contradict each other;
    *   4b can't use 4a's database.
*   ***AI Suggestion:*** PROPOSE FIX
*   ***Proposed Edit:***
    *   **Budget refusal:** sets `updates=paused` and `paused_until=retryAfter`, and leaves `pause_ms` unchanged.
    *   **Status reader:** shows `paused` only while `paused_until` is in the future. Otherwise it shows `ok`, which stops MCP showing an expired pause.
    *   **The seed is defined:**
        *   recorded heroes;
        *   `invalid` rows for every other id from 1 to 732;
        *   `catalogue_complete=1`, `max_known_id=732`, `sweep_completed_at=now`, `updates=ok`, and `letters_done` empty.
    *   **"Stale seed":** the same, with `sweep_completed_at = now − 8 days`.
    *   **Harness rule:** seeded tests disable the sweep unless the row says "stale seed, sweep on". The worker runs its first `RunOnceAsync` immediately.
    *   **CUJ 3:** stale seed, sweep on, plus 10 `api_calls` rows at the fake clock's start T. Poll `kv` until `updates=paused`, then GET.
    *   **CUJ 4a:** stale seed with `Fault=access_denied`. Poll until `updates=denied`, advance the clock 120 s, and assert the `api_calls` row count hasn't changed.
    *   **CUJ 4b:** the seed plus `updates=denied`, with no Web host. No test runs both hosts any more, so the two-clocks sentence goes. "Only CUJ 2 and 4a advance the clock."

## Majors

| # | Finding | AI Suggestion | Proposed edit |
| --- | --- | --- | --- |
| 3 | S9 M-1: S2 proves nothing in Fixtures mode, because Fault/Fixture runs before Token | PROPOSE FIX | The chain becomes Timeout → Token → Fault/Fixture (Fixtures mode) or the real handler (Live mode). The fixture handler checks that the token segment equals the sentinel and strips it; a wrong token gets the `bad_token` body. The diagram is updated too |
| 4 | S9 M-2: handlers never see a relative URI | PROPOSE FIX | `BaseAddress = https://superheroapi.com/api/`. The Token handler inserts `{token}/` after `/api/` and restores the original, token-free absolute URI in `finally`. Fixture routes match the path after `/api/{token}/` |
| 5 | S9 M-3: the harness keys don't bind; Fixtures is the default only in Development | PROPOSE FIX | `UseSetting` uses colon keys (`SuperheroApi:Mode`, `SuperheroApi:Fault`, `SuperheroApi:Token` = sentinel, `Heroes:DatabasePath`, `Sweep:Enabled`). `__` is kept only for the MCP environment variables. **Fixtures is the default in every environment; Live must be set explicitly** |
| 6 | S9 M-4: `retryAfter` precedence contradicts step 3's own property | PROPOSE FIX | "`retryAfter` is the later of the refusing windows' free times. `window` is `day` whenever the day window refuses, and is used only for wording" |
| 7 | S9 M-5: the client has no result for a budget refusal | PROPOSE FIX | Add `Refused(window, retryAfter)` |
| 8 | S9 M-6: the fault → result → `last_failure_kind` mapping is missing | PROPOSE FIX | Add a Reference table as S9 gives it. `none` is excluded from the property. `error_body` is `{"response":"error","error":"unexpected"}`. Kind names are `timeout`, `bad_body`, `http_429`, `http_503` and `http_other` |
| 9 | S9 M-8: the worker's delays are elided; the CUJ 2 loop is racy | PROPOSE FIX | The worker runs immediately, then delays: `Called` → 10 s; `Waiting(until)` → `until − now`; `Done` → until `sweep_completed_at + Ttl`; `Stopped` → exit. CUJ 2 waits until the newest `api_calls` row has an `outcome`, then advances 10 s; a 2 s timeout means advance again; it fails after 300 advances |
| 10 | S9 M-9: the squad property is false; the squad rules are undefined | PROPOSE FIX | A single stat gives the top N by that stat (ties to the lower id), skipping keys already in the squad. The average is the mean of the chosen stats, rounded in the reason. A member's reason uses the first stat, in request order, where it holds the squad's best |
| 11 | S9 M-10: the X-STAT sort has no tie-break | PROPOSE FIX | With a stat: stat descending, then name, then id. `order?` is dropped (S5 N3); `sort_by=stat` without `stat` is `invalid_argument`; `excluded_unknown` is 0 with no stat |
| 12 | S9 M-11: `notice`, the text content and where errors go are undefined | PROPOSE FIX | Add `notice` (the status-line text) to the `catalogue` block. Each result's text content is the `notice` plus one line per hero: "Name, Full name, Publisher, #id". Errors go in `StructuredContent` `{code, message}`, with the message also as text |
| 13 | S9 M-12: the image URL template was lost | PROPOSE FIX | Restore the template. The filename is escaped with `Uri.EscapeDataString` (`114-bling!.jpg`). `image_url` is null when there's no file, and Web shows the placeholder |
| 14 | S5 M2 (+ S9 nit 13): nothing clears `denied` at restart | PROPOSE FIX | Web startup resets `updates` from `denied` to `ok`. `CatalogueSweep` keeps no state in memory and reads every decision from the file |
| 15 | S5 M3 (+ S9 nit 3): step 1 is overloaded | PROPOSE FIX | Step 1 builds only the `WebApplicationFactory` half and the smoke test. The seeding helper is built in step 7 and the MCP launcher in step 8 |
| 16 | S5 M5: `catalogue_complete` and `max_known_id` duplicate stored state | **DECLINED BY AUTHOR** | The author approved declining this at the Stage 9 gate. Both values are written in one transaction, so they can't diverge. Recorded as an accepted trade-off |
| 17 | S9 partial M2: the MCP launch | PROPOSE FIX | Step 8 runs `dotnet publish src/Heroes.Mcp -o publish/mcp`. `.mcp.json` uses the relative path `publish/mcp/Heroes.Mcp.dll` and `${HEROES_DB_PATH}`. `publish/` and `TestResults/` are git-ignored. The MCP host sets `ContentRootPath = AppContext.BaseDirectory`. `HEROES_DB_PATH` is added to the Configuration table |
| 18 | S9 partial M19: the Files table | PROPOSE FIX | Name the sources (`spike/.../superheroapi/`, `assets/placeholder/`) and add `assets/` as Keep. The template's Layout, NavMenu, Routes, `_Imports` and Error are kept; `wwwroot/lib`, Counter and Weather are deleted. The repo is already git-initialised |
| 19 | S9 partial M20: no package versions | PROPOSE FIX | A before-the-clock task: pin each package's latest stable version in `Directory.Packages.props`, and check the ModelContextProtocol client and `StructuredContent` API names against that version |

## Nits

| # | Finding | AI Suggestion | Proposed edit |
| --- | --- | --- | --- |
| 20 | S5 N1 + S9 nit 24: `api_calls.caller` is unused | PROPOSE FIX | Drop the column |
| 21 | S5 N2 + S9 nit 17: the tier key defines unused tiers | PROPOSE FIX | Keep only basic and standard |
| 22 | S5 N4: a miss on a failed id reads "No hero matches" | PROPOSE FIX | Append the failed-ids clause when `failed_ids` > 0 |
| 23 | S5 N5: steps 4–6 are timed badly | PROPOSE FIX | Step 4 0:45–1:00, step 5 1:00–1:10, step 6 1:10–1:30 |
| 24 | S5 N6 + S9 nits 5, 6: fixture routing | PROPOSE FIX | Three rules: the 8 letter files (`-` → `search_dash.json`); `/{id}` returns a record from the union of the letter files (flat `/id` body shape) or the invalid-id body; anything else throws |
| 25 | S5 N7: a step 5 property is already guaranteed by the design | PROPOSE FIX | State "`HeroService` depends only on `IHeroRepository`" and drop the property |
| 26 | S9 nit 1: cut paths | PROPOSE FIX | When the extras are cut, the CUJ 6 and 7 tests are written with `Skip`. An extra unfinished at 3:25 is reverted and moved to NEXT.md. The 3:10 squad trigger is explained. "The write-up can't shrink" |
| 27 | S9 nits 2, 20: "absent" vs "missing"; line 35 overclaims | PROPOSE FIX | A missing or relative *setting* fails fast, but a missing *file* is valid. The fixtures match the live letter searches, not the live gap-fill |
| 28 | S9 nits 4, 9, 10, 12: wording and formats | PROPOSE FIX | Call the recording wrapper "the spike recording wrapper". "The image and 6 appearance fields". One timestamp format, `yyyy-MM-ddTHH:mm:ssZ`. Define `{checked}`, `{date}` (`20 Dec 2026 14:02`), `failed_ids` (a count), the gender values (`Male`, `Female`) and the alignment values (`good`, `bad`, `neutral`); null summary parts are omitted |
| 29 | S9 nits 11, 14, 15: missing tests and types | PROPOSE FIX | Add a `--reset-cache` example test. An empty normalised query lists everything; queries are capped at 50 characters on Web too. `SearchAsync` returns full `Hero` records, and `GetAsync` returns `HeroLookup(heroes, notFound)` |
| 30 | S9 nit 16: E2E-first vs property-first | PROPOSE FIX | One order everywhere: the CUJ's E2E test (if the step has one), then property tests, then examples, then code. Step 9 gets its tier line |
| 31 | S9 nits 18, 19, 21: deferred-item names; `--filter`; the live smoke | PROPOSE FIX | Name each deferred item once. Each step ends with a full `dotnet test`. The live smoke run uses `--reset-cache` on the normal database, so `api_calls` is kept |
| 32 | S9 nit 23: .NET checks | PROPOSE FIX | `HtmlRenderer` renders `HeroCard`, not `Home`. Use `ClearAllPools()` instead of `Pooling=False`. Step 8 checks read-only WAL access |
| 33 | S9 nits 7, 8, 24 (the rest): small wording | PROPOSE FIX | Count the smoke tests separately; "is corrected"; unindent the review lines; the secrets-scan command goes in step 10 and never prints the token; "3 tools (2 if the squad is cut)"; spell out EGM; weight "any other form → null"; reword Dagger |
| 34 | S9 nit 22: E2E names should start with the requirement ID | DECLINE | E2E tests are keyed by CUJ, and the CUJ table maps to goals. The Goals Step column is corrected, and X-DUP is added to step 8 |
| 35 | S5 M6 tail: shrink the package list and the E2E table | DECLINE | Outside the body, which is the only part with a budget. The plan stays explicit |

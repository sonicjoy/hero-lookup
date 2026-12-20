# Goldfish Brainstorm Synthesis: hero lookup product over superheroapi.com

**Mode:** BRAINSTORM
**Concept:** A production-shaped hero lookup product for a person and an agent. It tells the user when a value is unknown and how old the data is, and it treats that as more important than keeping the data fresh. It stays within 10 requests a minute and 500 a day. A letter-search preload fills a shared SQLite cache. Two hosts read that cache: a Blazor static SSR web UI (.NET 10) and a stdio MCP server. Both sit on one Core library. The 4 hours cover design review, the full plan, and three review rounds.

**Inputs reviewed by every lens** (all in `docs/brainstorm/ (inputs; plan.md and brief.md kept outside the repo)/`):
- `brief.md`
- `brainstorm-decisions.md` (wins on conflict)
- `plan.md`
- `spike-findings.md`

## Reviewer status

| Reviewer | Role title | Status |
| --- | --- | --- |
| `egm-design` | Skeptical Architect Brainstormer | completed |
| `egm-codebase-details` | Technical Accuracy Brainstormer | completed |
| `egm-zoom-out` | Simplicity and Scope Brainstormer | completed |
| `egm-comprehension` | Naive Reader Brainstormer | completed |
| `egm-implementation-readiness` | Implementation Readiness Brainstormer | completed |
| `egm-structural` | Document Structure Brainstormer | completed |
| `egm-inventive-catalyst` | Inventive Catalyst Brainstormer | completed |

**Severity breakdown after deduplication:** 4 Blockers, 24 Majors, 11 Nits.

**What the reviewers agree on.** The architecture fits one person and one agent on one machine: SQLite in WAL mode, one Core library, a stdio MCP server, and static SSR. No lens proposed replacing it.

**Where the risk lies:**
- **The schedule.** It does not add up to 240 minutes and has no write-up slot.
- **The hard budget.** It can be overspent through retries, races between the two processes, a reset database, or a looping agent.
- **Out-of-date plan text.** plan.md still contains text written before the live spike, and the implementing agent would follow it.
- **Unneeded mechanisms.** Several parts of the plan were designed for lazy, per-hero loading, which the spike made unnecessary.

**How the full plan can still fit.** The capabilities can be kept while the mechanisms change: refresh by sweep, no API call on a miss once the catalogue is complete, cards rendered inline, and no fragment JavaScript. Reviewers put the time this buys back at 30 to 80 minutes, and nearly every lens independently gave this as how the full plan fits.

**One check I made myself.** `spike/token.txt` sits in the repo folder. It is excluded by `.gitignore`: line 2, `token.txt`, matches at any depth. The zoom-out lens's possible Blocker therefore drops to a Nit (see N1).

---

## Theme 1. Schedule and protecting the stop

### B1. The time split does not add up to 240 minutes and has no slot for the README or next steps. Severity: Blocker
- **Lenses:** design, zoom-out, structural, implementation-readiness, inventive-catalyst (C8), codebase-details (7).
- **Problem:**
  - The decisions file allows 45–60 min for design, 120–150 min for the build and 45–60 min for review. That is 210–270 min.
  - The old 20-minute write-up block from plan.md (README, NEXT.md, PR description) has no place in the new split.
  - plan.md still holds a second, contradictory timetable: one 30-minute review, and "drop the squad tool at 2:45".
- **Why it matters:**
  - The brief requires a README with setup steps.
  - The brief says the "what you'd do next" list "counts as much as building it".
  - At the upper estimates, the stop is missed before any write-up starts.
- **Resolution:** Adopt one schedule with fixed minutes that add up to 240. Delete plan.md's timetable. This consolidates the zoom-out, implementation-readiness and structural proposals:

  | Time | Block |
  | --- | --- |
  | 0:00–0:45 | Design and its review. SPEC.md must contain the contracts in B4. Also create the README skeleton and seed NEXT.md from the out-of-scope table. |
  | 0:45–1:45 | Core floor: mapper, budget reservation, API client with error mapping (including a missing or denied token), schema and store, sweep, HeroService, token-leak test. |
  | 1:45–2:00 | Review round 1 (Core). |
  | 2:00–2:45 | Web floor and MCP floor. |
  | 2:45–3:00 | Review round 2 (Web and MCP against SPEC.md). |
  | 3:00–3:25 | Extras, built in reverse cut order (see B2). |
  | 3:25–3:40 | Review round 3 (whole diff, as a pre-PR review). |
  | 3:40–4:00 | README, NEXT.md and PR description. This slot cannot be cut. |

  Move each cut item's line into NEXT.md when it is cut, not at the end.

### B2. The cut order is not a build order, so cut items get built before floor items. Severity: Blocker
- **Lenses:** design, zoom-out, structural, implementation-readiness.
- **Problem:**
  - In plan.md, snapshot paging, `open=` state and the image cache all sit inside the 1:15–1:50 UI block. That block comes before MCP and before failure paths, and both of those are on the floor.
  - No cut has a time trigger.
- **Why it matters:**
  - If the UI overruns, features that are meant to be cut first are already half-built.
  - The agent's tools and the failure paths get squeezed.
  - Cutting then means removing code rather than not starting it.
- **Resolution:**
  - Build the floor first as a thin vertical slice. Then build extras in reverse cut order: stat filter (E1), squad tool, `open=`, image cache, snapshot paging.
  - Make each extra its own commit and its own SPEC section, so a cut means "not started".
  - Add to CLAUDE.md: "Do not implement cut-list items until the floor checklist is green."
  - Use these triggers, from the structural and implementation-readiness proposals:

    | Time | If this is not true | Cut |
    | --- | --- | --- |
    | 1:45 | Core is green | Snapshot paging |
    | 2:15 | List and card are green | Image cache |
    | 2:45 | `search_heroes` and `get_hero` work in MCP Inspector | `open=` |
    | 3:00 | The squad tool has started | Squad tool, which goes to NEXT.md |

  - Write the floor as a checklist in which every item maps to a test or demo step (see H2). The README and NEXT.md are floor items.

### M1. All three review rounds sit at the end and have no protocol. Severity: Major
- **Lenses:** zoom-out, implementation-readiness, inventive-catalyst, design.
- **Problem:**
  - Review findings arrive when there is no time left to fix them.
  - Nothing says what each round covers, how long its fixes may take, or how findings are triaged.
- **Why it matters:** A single serious Core finding (a token leak, a budget race, the mapper reading an unknown as 0) found in the last hour sinks the stop.
- **Resolution:**
  - Spread the rounds as in B1, at about 15 minutes each. Each round uses a fresh reviewer working from a tagged commit.
  - Triage rule:
    - Blockers are fixed in the round.
    - Majors are fixed only if the fix takes 5 minutes or less; otherwise they go to NEXT.md.
    - Nits go to NEXT.md.
  - Log the triage in REVIEW.md or decisions.md. Reviewers will ask where the agent was overruled, and the three rounds give three dated examples.

### M2. "URL-held list state" is scoped wrongly as a cut item. Severity: Major
- **Lenses:** zoom-out, implementation-readiness, inventive-catalyst (C4), codebase-details (claim 3).
- **Problem:**
  - In static SSR, `q` and `page` have to be GET query parameters. Without them, search and paging do not work at all.
  - An agent told to "cut URL state" might strip them.
- **Why it matters:** The person would get a list that cannot search or page. That is a failure of the floor.
- **Resolution:**
  - Move `q` and `page` into the floor. With `[SupplyParameterFromQuery]` they cost almost nothing.
  - Narrow cut 3 to "`open=` read from the URL".
  - Do not sync the URL when a row is toggled. Instead give each hero a permalink, `/heroes/{id}` or `?q=&open=69`, which the server renders as `<details open>`. MCP results can also point to that permalink.

### M3. Decide how the work done before the timer is presented. Severity: Major
- **Lenses:** comprehension, design, zoom-out, implementation-readiness, inventive-catalyst. All five raised it; the severity ranged from Nit to Major.
- **Problem:** The spike, plan.md and the squad algorithm design were done before the clock started. This is recorded as "Open" in the decisions file, and the brief sets the work at 4 hours.
- **Why it matters:** If it is not stated, a reader may think the earlier work is being hidden, and the time account in the README would be wrong.
- **Resolution:**
  - Add a README section, "How the time was spent". List the work before the clock (spike, 10 live calls, plan) with real dates, then each timed block taken from commits and session logs.
  - Define "production-shaped" in one sentence: the parts that change on deployment sit behind seams, and each swap is listed under Next steps.

---

## Theme 2. One source of truth

### B3. plan.md contradicts the decisions and the spike, and the implementing agent will follow it. Severity: Blocker
- **Lenses:** comprehension, structural (B2, M1), zoom-out, design, codebase-details, implementation-readiness. That is six of seven lenses.
- **Problem:** plan.md still says:

  | Topic | plan.md says | Correct position |
  | --- | --- | --- |
  | Image URLs | Build them from a slug rule, with a server-side check | Use the committed id-to-filename listing |
  | Heroes without an image | About 168 | 66 |
  | Image folder coverage | Only akabab's 563 | 666 have a file |
  | Hero ids | 1–731 | The API goes up to 732 |
  | Heroes with null stats | About 168 | 110 of the 481 returned by /search/a |
  | Squad tool | First thing cut | Last in the cut order |
  | Review rounds | One | Three |
  | Image cache | "Not decided" | The author keeps it in the plan |
  | Refresh cost | About 105 requests a day | Rests on per-id refresh |
  | Open questions | "Still open for the live run" | Answered by the spike |

  The header note says only that "lines about the spike" are superseded, without naming which lines.
- **Why it matters:**
  - A gap-fill loop bounded at 731 never loads hero 732, so the "zero API calls for any hero" success criterion fails.
  - The slug rule shows a placeholder where an image exists.
  - Each contradiction costs a correction during the build.
  - Anyone reading the artefacts will see the contradictions.
- **Resolution:**
  - Write SPEC.md, which becomes the design doc, from the decisions file and spike-findings.md only. Mark plan.md as history under "Additional resources" and do not hand it to the implementing agent.
  - Add one "Data facts (live spike, 20 Dec)" section that cites the fixture files.
  - Make the id range data or config (`MaxKnownId = 732`, or the highest id observed), not a constant.
  - Add to CLAUDE.md: "SPEC.md wins over plan.md."
  - Add a Decisions table with one row per decision: preload, refresh, budget split, day boundary, TTL, cut order, image source, image cache, squad position, transport, render mode.

---

## Theme 3. The hard budget (10 a minute, 500 a day, two processes)

### B4. Budget reservation is not atomic across two processes, and the schema and contracts are not written. Severity: Blocker
- **Lenses:** codebase-details (1), implementation-readiness (2, 3), inventive-catalyst (C5), design (16), structural (M9).
- **Problem:**
  - **Race on the budget check.** "Checked in one transaction" read-then-write in a deferred WAL transaction can fail with SQLITE_BUSY_SNAPSHOT when the other process commits in between. The busy timeout does not retry that case. Alternatively, both processes pass the check and both spend.
  - **Long write lock.** Holding a write transaction across the 0.8–1.6 s API call blocks the other process.
  - **No schema.** There are no tables, column types, timestamp format, upsert rule or version, yet both hosts "create the schema if missing" and can race on it.
- **Why it matters:**
  - The 500/day limit is hard, and exceeding it gets the token blocked.
  - The failure only shows with both processes running, which is exactly how the product runs.
  - If the implementer has to invent the schema, the two hosts can disagree, and the person and the agent then see different data.
- **Resolution:**
  - **Reserve before the call.** Make the reservation one atomic statement, committed before the HTTP call:
    `INSERT INTO api_calls(at_ms, caller, kind) SELECT ... WHERE (count in last 60 s) < 10 AND (count in day window) < 500 AND <caller share clause>`, then check the rows affected. The alternative is an explicit `BEGIN IMMEDIATE`.
  - **What counts.** Every attempt is counted as spent, including timeouts and HTTP-200 error bodies.
  - **Timestamps.** Store Unix-millisecond integers, not DateTimeOffset text.
  - **Test.** Two connections race for the last slot.
  - **Schema in SPEC.md.** Put the DDL there. The implementation-readiness proposal is a good base:
    - `heroes`, with `raw_json`, `mapper_version`, `added_at` and `fetched_at`
    - `api_calls`
    - `absent_ids`
    - `kv`, holding auth state, sweep state and `paused_until`
    - `image_misses`, only if the image cache is kept
  - **Schema setup.** One `SchemaInitializer` in Core runs under `BEGIN IMMEDIATE`, uses `PRAGMA user_version`, and only adds tables and columns. Both hosts call it.
  - **Upsert rule.** Use `INSERT ... ON CONFLICT(id) DO UPDATE SET` and never touch `added_at`. Never use `INSERT OR REPLACE` (see M14).
  - **Other contracts.** SPEC.md also needs the MCP input, output and error shapes (E2) and the failure taxonomy (F3).

### M4. Resilience retries can spend budget that is never reserved. Severity: Major
- **Lenses:** design (3), codebase-details (3), implementation-readiness (3).
- **Problem:**
  - `AddStandardResilienceHandler()` retries up to 3 times by default. If the budget is checked once, outside that loop, one click can cost 4 requests.
  - The API returns every error as HTTP 200, so the retry and circuit breaker only ever fire on transport failures.
- **Why it matters:** The hard limit is broken silently.
- **Resolution:**
  - Use a plain timeout and no automatic retry. The codebase-details lens recommends about 10 s; the implementation-readiness lens suggests 5 s for each attempt.
  - The warmer's next loop is the retry.
  - If a retry is kept, allow one at most, only on timeout or 5xx, and only through a fresh reservation.
  - Test: a fake API times out twice, and the `api_calls` table shows every attempt.

### M5. The caller shares leave the person nothing, and MCP has no daily cap. Severity: Major
- **Lenses:** design (6), codebase-details (5), structural (M5), comprehension (7), implementation-readiness (3), inventive-catalyst (C5).
- **Problem:**
  - The warmer gets 8 a minute and MCP 2 a minute, which together is all 10. During bootstrap the web search fallback gets 0.
  - MCP's 2 a minute has no daily cap. A looping agent spends 120 an hour and empties the day in about 4 hours.
  - The rules are spread over three paragraphs, and no priority is stated.
- **Why it matters:**
  - The person is refused because the agent made a mistake.
  - The split has no reason a reviewer would accept.
- **Resolution:** Put one budget allocation table in SPEC.md and the README, enforced in the single reservation statement through a `caller` column. Reviewers proposed two shapes:
  - **Fixed caps with a guaranteed web share:** warmer at most 6 a minute and 400 a day; MCP at most 2 a minute and 50–100 a day; web gets whatever is left, with 2 a minute always kept for it.
  - **Priority (inventive-catalyst):** person and agent requests first; the warmer takes a slot only when at least 2 are free in the window.

  Both fit in one WHERE clause. Fixed caps are easier to test with a fake clock. Call our own refusal "budget refused", never "429".

### M6. Resetting the cache resets the budget, and two database paths split it. Severity: Major
- **Lenses:** design (4), structural (M9), implementation-readiness (8, 9), comprehension (12).
- **Problem:**
  - **Reset wipes the counter.** The request log lives in the cache file. Deleting the file to start fresh during the build also deletes the day's spend record.
  - **Two paths, two databases.** Web resolves the database path from its content root and MCP from `.mcp.json`. If they differ, two databases are created silently, each with its own budget.
- **Why it matters:**
  - The effective budget doubles with no error.
  - The brief's "same cache" requirement breaks.
  - Each development run against the live API on a fresh database costs 15–40 requests.
- **Resolution:**
  - **Database path.** One required setting, `HEROES_DB_PATH` or `Heroes:DatabasePath`. It must be absolute and the process fails fast if it isn't. The default can be under `LocalApplicationData`.
  - **Visibility.** Both processes log the resolved path at startup (MCP to stderr) and show it on /health.
  - **Reset.** Add a `--reset-cache` command that clears `heroes` and the sweep state but never `api_calls`. The other option is a separate `budget.db`.
  - **README.** "Never delete the database file."
  - **Development.** Make fixtures mode the development default (see M13).

### M7. Day boundary: calendar UTC day or rolling 24 hours. Severity: Major. Decision needed.
- **Lenses:** design (5). Implementation-readiness and structural assumed UTC midnight; this is a disagreement.
- **Problem:** A calendar-day counter allows 500 requests just before midnight UTC and 500 just after, which is 1,000 within a few hours. The API publishes no limits.
- **Why it matters:** This is a correctness point any reviewer can spot.
- **Resolution:** Prefer a rolling 24-hour window. It uses the same table and the same query as the minute window, so it is less code than a separate daily counter. Prune rows older than 24 hours. If UTC midnight is kept, state why in the Decisions table.

---

## Theme 4. Post-spike mechanism changes (capability kept, cost removed)

### M8. Merge bootstrap and refresh into one letter-sweep loop. Severity: Major
- **Lenses:** all seven (zoom-out 4, design 7, codebase-details 12, inventive-catalyst C1, structural M6, comprehension 14, implementation-readiness alternatives).
- **Problem:**
  - Per-hero refresh "oldest first" was costed at about 105 requests a day, assuming fetch times are spread out.
  - Bootstrap stamps every hero within minutes, so all of them expire together on day 7. Per-id refresh then needs about 731 requests in one go, nearly two days at the 400-a-day cap.
  - Bootstrap and refresh are two code paths, plus a separate progress table.
- **Why it matters:**
  - It wastes budget the person and agent could use.
  - It means two loaders to build and test with a fake clock.
  - With a 7-day TTL, the refresh never runs during the demo.
- **Resolution:**
  - Write one routine, `CatalogueSweep`. It runs at startup and whenever the oldest `fetched_at` passes the TTL:
    1. Run the letter searches.
    2. Fetch with /id only the ids not returned by any letter and not tombstoned.
    3. Upsert by id.
  - **Resume.** Resuming comes for free, because the gap list is computed from the data.
  - **Tombstones.** Record "invalid id" in `absent_ids` and never fetch it again. A letter that returns "not found" is marked done.
  - **Cost.** About 10–20 requests per cycle. The inventive-catalyst lens notes that a daily TTL would cost only about 3% of the budget and keep every hero under a day old.
  - **Trade-off.** All heroes share similar `fetched_at` values.
  - **Letter set.** The design lens suggests a full sweep of 27 searches (26 letters plus "-") rather than the 8 letters derived from akabab names, which were never checked against the live catalogue. Either works once tombstones and gap-fill exist.

### M9. Once the catalogue is complete, a cache miss is an answer, not a fetch. Severity: Major
- **Lenses:** zoom-out (5), design (6), codebase-details (11), inventive-catalyst (C2), implementation-readiness (6), comprehension (10).
- **Problem:**
  - After the sweep, every web search miss and every MCP miss still calls `/search/{name}`, and almost always finds nothing.
  - Ids outside the range, or ids already known to be invalid, are fetched again.
  - The name goes into the URL path unescaped.
- **Why it matters:**
  - **Agent:** a looping agent drains the budget on misspellings. "Not in the catalogue of 732 ids as of <time>" is more honest and more useful to it than "try again at HH:MM".
  - **Person:** avoids a 1–2 s wait that ends in nothing.
  - **Success criterion:** meets "zero API calls".
- **Resolution:**
  - Store a `catalogue_complete` flag.
  - **When complete:** a miss returns not-found with the catalogue's size and age, at zero cost.
  - **Before complete:** keep the fallback, inside the caller's share, and cache negative results per normalised query until the next sweep.
  - Reject ids outside the known range without calling the API.
  - Always `Uri.EscapeDataString` the name, and test with `a/b?c`.
  - Test: a complete catalogue plus a miss reserves zero requests.
  - **Effect on the MCP share.** The share now only matters before the catalogue is complete, so it stays in the plan and costs almost nothing.

### M10. The lazy card fragment, its JavaScript and the enhanced-navigation hook serve a state that cannot occur. Severity: Major (time)
- **Lenses:** all seven (zoom-out 6, design 12, codebase-details 8, 9, inventive-catalyst C3, structural M7, comprehension 6).
- **Problem:**
  - Search returns full records, so every hero in the list already has its details.
  - The "details loaded yet" column, the `/heroes/{id}/card` fetch-on-expand, its loading and error states, and the `enhancedload` hook all exist for a case that never happens.
  - plan.md itself names the hook as a source of agent errors.
- **Why it matters:**
  - About 15–30 minutes of build time.
  - It is the only JavaScript in the product.
  - Agents often react to a click not working by adding `@rendermode`.
- **Resolution:**
  - Render all 20 cards of the page on the server, inside closed native `<details>` elements, with `<img loading="lazy">`. The codebase-details lens is only moderately confident that closed panels defer image loads, so verify in the network tab. If they don't, a 5-line `toggle` listener can set `src`.
  - Drop the status column.
  - Create the project with `dotnet new blazor --interactivity None`, so an agent-added `@rendermode` fails at runtime.
  - Consider removing `blazor.web.js` entirely. That means full page loads, no streaming and no enhanced-navigation traps. Search becomes a `<form method="get">` and paging plain links.
  - **If the fragment endpoint is kept,** give it a stated job: a deep link for one hero (`/heroes/{id}`) or "refresh this hero now". Make `HeroCard` a pure component that takes a `HeroView` parameter.
  - **During the sweep,** a hero that is not loaded yet shows "Catalogue loading: N of 732 ids checked".

### M11. Store each hero's raw JSON with a mapper version, so mapper fixes cost no budget. Severity: Major
- **Lenses:** implementation-readiness (8), inventive-catalyst (C7), codebase-details (10), design (17).
- **Problem:**
  - Review rounds are where mapper bugs turn up: metres, tons, Dagger's "0 kg" in the height field, "null" stats.
  - With only mapped columns stored, each fix means a re-sweep or a database wipe.
- **Why it matters:**
  - Development, the three reviews and the demo all draw on the same 500 a day.
  - A wipe also resets the budget (M6).
- **Resolution:**
  - Add `raw_json` and `mapper_version` columns.
  - On startup, the process that wins the schema lock re-maps every row with an older `mapper_version` and leaves `fetched_at` unchanged, so the age stays honest.
  - Review rule: only the mapper reads `raw_json`.

### M12. Make the mapper total and test it against the live data, not only akabab. Severity: Major
- **Lenses:** design (17), implementation-readiness (16), codebase-details (17), comprehension (18).
- **Problem:**
  - The table of odd values comes from akabab's 563 heroes. The live API has more (113 extra in `/search/a` alone).
  - Property names contain hyphens (`full-name`, `eye-color`).
  - Height and weight are string arrays.
  - `"null"` stats make `AllowReadingFromString` throw.
- **Resolution:**
  - Make the DTOs all strings with `[JsonPropertyName]`, plus one envelope DTO that branches on `response`.
  - The mapper never throws; an unparseable value becomes null.
  - Add a census test over the saved 481-hero `/search/a` fixture: every height, weight and stat must parse or be classified as unknown with a reason.
  - If one hero in a response is bad, skip it and cache the rest.
  - Decide whether a powerstat of `"0"` means unknown, and test it.

### M13. Reuse the existing fixtures and add a fixtures mode. Severity: Major (budget and time)
- **Lenses:** zoom-out (15), codebase-details (10, 18), design (4).
- **Problem:**
  - The saved fixtures already exist in `spike/spike-output/fixtures/superheroapi/`: search_a, search_batman, search_spid, search_no_match, id_1_full, id_69_batman, id_0_invalid, id_99999_invalid and bad_token.
  - The intake step plans to save three more.
- **Resolution:**
  - Point the mapper and error-table tests at the existing fixtures. This saves 5–10 minutes.
  - Add a `SuperheroApi:Mode=Fixtures` setting that serves them through the same client.
  - Make fault injection a small innermost handler that returns the real HTTP-200 error bodies, a timeout and a 429, with modes `none | timeout | error_body | bad_json | access_denied | budget_exhausted`. This matches the API better than Polly chaos strategies.
  - Fixtures mode gives an offline demo fallback, and development spends no budget.

### M14. Snapshot paging: an upsert that resets `added_at` breaks it. Severity: Major if built. Snapshot paging stays first in the cut order.
- **Lenses:** inventive-catalyst (C6), design (14), codebase-details (16), zoom-out (13), comprehension (13).
- **Problem:**
  - Agents often write `INSERT OR REPLACE`. In SQLite that deletes and re-inserts the row and resets `added_at`. Every sweep would then push heroes out of open snapshots and trigger a "731 new heroes" banner.
  - Snapshot paging only protects the few minutes of the first bootstrap.
  - Using `asof` for the URL parameter clashes with the "data as of" label on the card.
- **Resolution:**
  - Use the `ON CONFLICT DO UPDATE` rule from B4 and leave `added_at` out of the update set.
  - Add a test: a refresh between two page requests causes no gaps, no repeats and no banner.
  - Rename the parameter to `snapshot`.
  - Put `added_at` in the schema from the start, so that if snapshot paging is cut it can be added later without a migration.
  - Gate the banner on `!catalogue_complete`.
  - Two cheaper options were weighed: keyset paging (loses page numbers) and offset paging with the loading banner.

---

## Theme 5. The agent user (MCP)

### E1. The agent's stated job "heroes with intelligence over 90" has no tool. Severity: Major
- **Lenses:** zoom-out (10), structural (M2), implementation-readiness (12), comprehension (3), design (8). Five lenses.
- **Problem:**
  - `search_heroes(query, page)` matches names only.
  - Answering a stat question means paging about 37 times, or misusing `build_squad`.
  - The tool output does not say powerstats are included.
  - "Who is taller" has no rule for a null height.
- **Why it matters:**
  - One of the two users cannot do one of its two stated jobs.
  - It is a likely first question from an agent user.
  - An agent left to improvise guesses values.
- **Resolution:**
  - Make `query` optional on `search_heroes` and add optional `stat` plus `min`, or `min_<stat>`, and `sort_by`/`order`. Alignment and publisher filters are optional.
  - It runs on SQLite, costs no budget, and takes about 10 minutes.
  - Heroes whose value for the stat is unknown are excluded and counted in `excluded_unknown`, the same rule as the squad pool.
  - Tool descriptions say: "null is unknown; never compare it or treat it as 0; tell the user."
  - Build order: before the squad tool.
  - Fallback: remove the example from the user statement and list it in NEXT.md.

### E2. The MCP input, output and error shapes are not defined. Severity: Major
- **Lenses:** implementation-readiness (5), comprehension (8), design (9), structural (Nit 5), codebase-details (B2).
- **Problem:**
  - No JSON shapes, input limits, error codes or format for data age are given.
  - Search rows carry the full hero, which comes to thousands of tokens per page.
  - A partial cache looks complete to the agent.
  - It is not stated whether a cached hero returned while the API is failing counts as success or as an error.
- **Why it matters:** Agents repeat what they get. Missing fields turn null into zero, and a partial list presented as complete breaks the honesty promise.
- **Resolution:** Put the contracts in SPEC.md, using one `HeroDto` in Core for both hosts.

  | Contract | Shape |
  | --- | --- |
  | `search_heroes` | Returns summary rows only: `{id, name, full_name, publisher, alignment, fetched_at}`, plus `total`, `next_page` and `catalogue: {cached, expected, complete, as_of}` |
  | `get_hero` | Returns the full record: nullable powerstats, `height_cm`, `weight_kg`, `image_url` or null, `fetched_at` (ISO 8601 UTC), `age_hours`, `stale`, `server_time`. It may accept a list of ids, so "who is taller" is one call. |
  | Unknown values | Always present as `null`; only the UI prints "Unknown" |
  | Errors | `isError` plus `{code, retryable, retry_after, message}` |
  | Cached hero while the API fails | Success, with `stale` and a `notice` field |

  Error codes:
  - `budget_minute`
  - `budget_day`
  - `upstream_timeout`
  - `upstream_error`
  - `config_error`
  - `not_found`
  - `invalid_input`
  - `catalogue_loading`

  The text summary uses the same words as the structured data, because some clients show only the text.

### E3. Started alone on an empty database, the MCP server serves nothing and doesn't say why. Severity: Major
- **Lenses:** zoom-out (8), structural (M4), design (10), implementation-readiness (9), comprehension (12).
- **Problem:** The warmer runs only in Heroes.Web. If the agent client starts the MCP server first, for example on a fresh clone or in the live demo, the agent sees empty searches with no explanation.
- **Why it matters:** This is the agent user's first-run experience.
- **Resolution, cheapest first:**
  1. Put the sweep logic in Core and host it in Web only.
  2. Every MCP result carries the `catalogue` status. An empty cache returns `catalogue_loading` with "start the web app once to load the catalogue".
  3. The README says to start the web app first.
- **Deferred to NEXT.md:** a lease row in SQLite so either process can run the sweep (about 20 lines, with expiry and takeover edge cases), or a separate worker.

### E4. Launching the MCP server can corrupt stdout, lock files, or miss the token. Severity: Major
- **Lens:** codebase-details (5, 6, 10, 14).
- **Problem:**
  - `Host.CreateApplicationBuilder` adds a console logger that writes to stdout.
  - `dotnet run` writes build output to stdout, which breaks the JSON-RPC stream. The first build can exceed the client's startup timeout.
  - On Windows a running server locks `Heroes.Mcp/bin/*.dll`, so a rebuild while the server runs fails.
  - User secrets load only in Development, and the client launches the server as Production.
- **Why it matters:** The agent demo breaks at the moment it is shown.
- **Resolution:**
  - `builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace)`.
  - In `.mcp.json`, run `dotnet <abs>/Heroes.Mcp.dll` or `dotnet run --no-build` after an explicit build.
  - README: rebuild, then reconnect the server.
  - Load the token one of two ways:
    - Call `AddUserSecrets<Program>(optional: true)` explicitly, with the same `UserSecretsId` in both projects.
    - Use the `${SUPERHERO_API_TOKEN}` expansion in `.mcp.json`. The codebase-details lens is only moderately confident Claude Code expands it, so verify.
  - Add an automated stdio smoke test: launch the built exe with `StdioClientTransport`, call `tools/list`, and fail if stdout breaks.
  - Unit-test the tool classes as plain classes. Pin the `ModelContextProtocol` version, because API names changed across previews.

---

## Theme 6. Token handling and failure paths (floor items)

### F1. The token leaks through more paths than the default request log. Severity: Major (floor)
- **Lenses:** codebase-details (2), design (15), implementation-readiness (14), inventive-catalyst (C9).
- **Problem:**
  - IHttpClientFactory adds two loggers. The inner `ClientHandler` logger writes the full URI after your handlers have run.
  - .NET 9+ redacts query strings, not paths, so the token in the path is logged at Information level.
  - Other sinks: the Windows EventLog provider, MCP stderr (captured by the agent client), exception messages passed into tool results, the web error page, /health, and any future OpenTelemetry `url.full` tag.
- **Why it matters:** "Never commit or log the token" is a hard rule in the brief.
- **Resolution:**
  - Call `services.ConfigureHttpClientDefaults(b => b.RemoveAllLoggers())`.
  - Add the token in the innermost handler, so the retry, budget and fault handlers never see it. Never store a URI that contains the token.
  - Replace the planned redacting wrapper with one sentinel test:
    - Use `FakeLogCollector` and `TOKEN-SENTINEL-123`.
    - Boot the real DI composition at Trace.
    - Run every fault mode: success, timeout, error-200, bad JSON, access denied.
    - Assert that the sentinel appears in no log record, exception message, rendered HTML, /health output or MCP result.
  - Use `UseExceptionHandler` in every environment.
  - NEXT.md: "If OpenTelemetry is added, scrub `url.full`."

### F2. A missing or rejected token has no defined behaviour, and the state is not shared between processes. Severity: Major (floor)
- **Lenses:** implementation-readiness (4), structural (M8), design (15), inventive-catalyst (C9), codebase-details (3, B2).
- **Problem:**
  - A missing token would build `/api//search/a`.
  - "access denied" stops calls only in the process that saw it, so the other process keeps spending with a bad token.
- **Resolution:**
  - Persist `auth_state` (`missing | denied | ok`) in the `kv` table. Both processes check it before reserving a request.
  - **Missing token:** both processes start and serve the cache, with no reservations.
  - **Denied token:** stop fetching until restart. Never mark a hero absent because of it.
  - **What users see:**
    - UI: "Live lookups are unavailable; showing saved data."
    - MCP: `config_error`, not retryable, with "the server's API token is missing or was rejected; tell the operator".
    - /health: shows the state.
  - Two tests: missing token and denied token.
  - README runbook: restart after fixing the token.

### F3. Failures have no single taxonomy, and the "calm message" has no wording. Severity: Major
- **Lenses:** structural (M8), comprehension (9), implementation-readiness (16), codebase-details (B2, B3).
- **Problem:**
  - Failure handling is spread across five sections, and "a 429 pauses it" refers to a status the spike never saw.
  - "Fresh data paused" is jargon, and its four causes (minute budget, daily budget, timeout, bad token) need different words.
- **Resolution:**
  - Add a failure taxonomy table to SPEC.md with columns: cause, detection, Core result, web text, MCP code, retry policy, test. Rows:
    - timeout
    - "not found" in an HTTP-200 body (an empty result, not a failure)
    - "invalid id" (a gap or tombstone)
    - "access denied"
    - malformed or HTML body
    - 5xx
    - budget refused (minute and day)
    - SQLite busy
  - Write fixed wording so tests can assert it. For example: "New lookups are paused for a minute to stay within the data provider's limits. Saved heroes are still shown. Try again after 14:03 UTC."
  - Treat a real 429 or 503 as a defensive case that writes `paused_until`.
  - Show a short reference on the web message (`TraceIdentifier`), logged with the failure.

### F4. An unhandled warmer exception stops the web host. Severity: Major
- **Lens:** codebase-details (4).
- **Problem:**
  - `BackgroundServiceExceptionBehavior` defaults to `StopHost`, so one exception takes the UI down.
  - Synchronous work before the first `await` blocks startup.
- **Why it matters:** The person loses the UI because of a background refresh. That is the opposite of "cached lookups still work".
- **Resolution:**
  - Start `ExecuteAsync` with `await Task.Yield()`.
  - Wrap each iteration in try/catch, letting `OperationCanceledException` through.
  - Put the logic in `SweepStep.RunOnceAsync(now)` and test that directly with `FakeTimeProvider`, not through `BackgroundService` timing.

### F5. Observability: the budget table is the audit trail. Severity: Major
- **Lens:** codebase-details (B1, B2, B4, B5, B6).
- **Problem:**
  - "Who spent the budget today" cannot be answered from in-memory counters spread over two processes.
  - MCP stderr often goes nowhere.
- **Resolution:**
  - Give `api_calls` these columns: `at_ms`, `caller` (`warmer | web | mcp:<tool>`), `kind`, `outcome`, `duration_ms`, `heroes_returned`.
  - Store `last_success_at` and `last_failure_kind` in `kv`.
  - Build /health with `AddHealthChecks` plus a JSON writer that reads only SQLite. It shows the database path, auth state, catalogue progress, budget used and when it resets, and never the token or any URL.
  - MCP writes a rolling file log under `data/logs/`.
  - Log an image miss once per id.
  - Optional: a `Meter("Heroes")` readable with `dotnet-counters`.

---

## Theme 7. The person's experience and being honest about data

### G1. Publisher and alignment do not tell duplicate names apart. Severity: Major
- **Lens:** comprehension (2).
- **Problem:** Batman 69 and 70 are both DC and both good. Nova 496 and 497 are both Marvel. The plan's chosen fields therefore fail on exactly the harm the plan names. "Name bar: the hero's real name" can mean either the hero name or the secret identity.
- **Why it matters:** The person picks the wrong Batman, and the agent merges two records.
- **Resolution:**
  - Add `FullName` (biography `full-name`) to the model.
  - List row: "Batman, Bruce Wayne, DC Comics, #69".
  - MCP always returns `id`, `name`, `full_name` and `publisher`. The tool description says "names repeat; use id".
  - Test that 69 and 70 render different text.
  - Squad deduplication should report what it dropped, for example "1 duplicate name left out: Batman #70".

### G2. "Unknown" covers four different states. Severity: Major
- **Lenses:** comprehension (4), inventive-catalyst (C7).
- **Problem:** One word or one null stands for four things:
  - the source has no value;
  - the source value was rejected as nonsense (Dagger);
  - the hero is not loaded yet;
  - there is no image.
- **Why it matters:** The person reads "Unknown" as "the app broke". The agent cannot tell "unknown" from "retry later".
- **Resolution:** Define each state once in SPEC.md:

  | State | UI | MCP |
  | --- | --- | --- |
  | Not recorded by the source, including rejected values | "Unknown" | `null` |
  | Not loaded yet | A row state, not a field value | `catalogue_loading` |
  | No image | Placeholder with the caption "No image available" | `image_url: null` |

  Optional (inventive-catalyst):
  - In MCP, a per-hero `unknown_fields` array.
  - On the card, a tooltip with the source string, for example "source gave '0 kg' as height". The comprehension lens weighed this against the brief's warning about passing the API's shape through, so keep it to a tooltip at most.

### G3. "As of", `asof`, `fetched_at`, "stale" and "freshness" are overloaded or undefined. Severity: Major
- **Lenses:** comprehension (5), structural (M6), implementation-readiness (15).
- **Problem:**
  - Two unrelated meanings share the words "as of".
  - Nothing says what time the page-level age refers to.
  - Nothing says what changes on screen past the TTL.
  - No time zone is given.
  - The agent may not know the current time.
  - The hypothesis phrase "age before freshness" can be read as a time order.
- **Resolution:**
  - **`fetched_at`:** the UTC time our server received the response that produced this record.
  - **`added_at`:** set on first insert and never changed.
  - **Card:** "Data from 20 Dec 2026 14:02 UTC (3 days old)". Past the TTL, add "over 7 days old". Never hide old data.
  - **List:** "Oldest data on this page: ...".
  - **MCP:** `fetched_at` with Z, `age_hours`, `stale`, `server_time`.
  - **Retry times:** ISO UTC in MCP and "HH:MM UTC" on screen.
  - **Hypothesis wording:** "says how old the data is rather than spending budget to keep it fresh".
  - Add a short glossary to SPEC.md and the README covering: warmer, sweep, bootstrap, share, snapshot, `fetched_at`, `added_at`, stale, TTL, fault setting.

### G4. Brief requirements cannot be traced to sections and tests. Severity: Major
- **Lens:** structural (M3).
- **Problem:** The brief's items have no IDs, and tests are described in prose across six sections.
- **Why it matters:** The three review rounds and the pre-PR review need a checklist, and without one the floor cannot be shown to be met.
- **Resolution:**
  - Add a traceability table to SPEC.md with columns: ID, brief text, section, test or demo step, floor or cut status.
  - IDs cover R1.1–R3.2, OPT-SQUAD, DOC-README and DOC-NEXT.
  - Put the ID in test names (`R1_3_Mapper_TreatsZeroCmAsUnknown`) so coverage can be checked with grep.
  - This table is the floor checklist referred to in B2.

### G5. The design doc lacks sections the inputs do not yet supply. Severity: Major
- **Lenses:** structural (M10, M11, M12), implementation-readiness (13).
- **Problem:** Missing from the inputs:
  - CUJs (user journeys)
  - data model
  - architecture diagram
  - file list
  - pinned dependencies
  - verification commands (including which secret scanner)
  - a consolidated "Alternatives considered"
  - a seams table
  - document roles: SPEC, decisions, CLAUDE, NEXT and README overlap, and the out-of-scope table is copied three times
- **Resolution:** Fill these from the existing material during the design block.
  - **CUJs:**
    - Batman 69 versus 70
    - cold start
    - budget spent
    - token denied
    - agent compares heights
    - agent stat query
    - agent squad
    - MCP-only start
  - **Pinned packages:**
    - Microsoft.Data.Sqlite, with or without Dapper; no EF Core
    - ModelContextProtocol at an exact version
    - Microsoft.Extensions.TimeProvider.Testing
    - Microsoft.Extensions.Diagnostics.Testing
    - xUnit
    - Mvc.Testing
  - **Seams:** `IHeroRepository`, `IRequestBudget`, `IHeroApiClient`, `IImageIndex` and `TimeProvider`. The codebase-details lens notes that the MCP SDK is already the transport boundary (`WithHttpTransport()` plus `MapMcp()`), so no transport interface is needed. Keep the tool classes free of transport code, with only Program.cs wiring stdio.
  - **Document roles:**
    - SPEC.md is the design doc.
    - decisions.md is the decision and overrule log.
    - CLAUDE.md holds working rules only.
    - NEXT.md holds future work and cut items.
    - The README links to the other documents rather than copying them.

---

## Nits

- **N1. Token file in the repo** (zoom-out 12). `spike/token.txt` is excluded by `.gitignore` line 2, which I checked. Also run the secret scan as a pre-commit hook rather than once.
- **N2. Image existence check** (design 13, inventive-catalyst C10, implementation-readiness 11, codebase-details 7). Decide between image and placeholder by looking the id up in the committed listing, not with a HEAD request per card. Use `onerror` for GitHub outages. Embed `backup_images_listing.json` in Core so both hosts build the same URL. Note: `.gitignore` excludes `data/`, so the listing must not live under `data/`.
- **N3. Image cache details, if built** (codebase-details 13, claim 11; design 13).
  - `MapStaticAssets()` serves only files known at build time, so serve `/img/{id}` through `Results.File`.
  - Use a separate `github-images` client with no token or budget handler.
  - Key files by id from the index only, never by a user-supplied name.
  - Set Cache-Control to `max-age=604800` and remember misses for 1 hour.
- **N4. Height and weight display** (comprehension 16).
  - Treat "tons" as metric tonnes.
  - Show heights of 1,000 cm or more in metres and weights of 10,000 kg or more in tonnes.
  - Show metric, with imperial derived from it, and never fall back to the imperial field.
- **N5. Search semantics** (structural, comprehension). Web and MCP use one rule, a case-insensitive substring match, and it must agree with the API, so the cache and live results match. Add a test.
- **N6. Squad tool details** (implementation-readiness 19, comprehension 18). Among duplicate names, keep the one with the highest average of the chosen stats and report the one dropped. With an alignment filter, exclude heroes whose alignment is unknown and count them.
- **N7. akabab fallback** (structural). List it under Non-goals: a token was obtained.
- **N8. Broken tables in plan.md** (structural). The pipe-per-line tables don't render. Rebuild them in SPEC.md.
- **N9. Cut-order dependency** (structural). Snapshot paging carries its parameter in the URL. The order is already consistent, but say so.
- **N10. Powerstats on the card** (comprehension). They are not shown. State that this is deliberate.
- **N11. Metrics and tracing** (codebase-details B5). Add a `Meter` readable with `dotnet-counters` only. Leave OpenTelemetry tracing to NEXT.md.

---

## Inventive contradictions and their resolutions

These come from the inventive-catalyst lens, and the other lenses corroborated them. Two of the contradictions named in the task, "complete catalogue versus 10 a minute" and "fresh data versus 500 a day", are already resolved by the spike: search returns full records. The plan has not yet applied that resolution everywhere, and most of the Major findings above come from that gap.

| # | Contradiction | Principle | Resolution | Finding |
| --- | --- | --- | --- | --- |
| C1 | Freshness versus daily budget | Self-service, preliminary action | One sweep loop does both bootstrap and refresh, for about 10–20 requests a cycle; resume follows from the stored rows | M8 |
| C2 | Search recall versus budget safety | Dynamics, cushioning in advance | Gate the API fallback on `catalogue_complete`, cache negative results, and answer a miss from the cache | M9 |
| C3 | UI completeness versus build time | Preliminary action | Render cards inline inside `<details>`, with no fragment and no JavaScript | M10 |
| C4 | Shareable hero link versus no client script | Separation by condition | A permalink rendered as `<details open>`, with no URL sync on toggle | M2 |
| C5 | Two processes calling the API versus correctness | Intermediary, inversion | An atomic reservation before the call; or, as an alternative, MCP never calls the API and queues fetches for the warmer | B4, M5 |
| C6 | Refreshing writes versus a fixed snapshot | Hidden interaction | `ON CONFLICT DO UPDATE` with `added_at` left out of the update, plus a test; keyset paging as the cheaper option | M14 |
| C7 | Honesty about unknowns versus a clean UI and compact JSON | Separation in space, use of existing resources | Keep `raw_json` for re-mapping and audit; clean values on screen; `unknown_fields` in MCP | M11, G2 |
| C8 | Full plan versus the 4-hour stop | Separation in time | Spread the review rounds; write NEXT.md during design, so a cut means moving a line | B1, B2, M1 |
| C9 | Token in the URL path versus framework logging | Extraction | Remove the loggers, put the token in the innermost handler, run a sentinel test over all fault paths, and keep the circuit open on "access denied" | F1, F2 |
| C10 | Reliable images versus scope | Use of existing resources | The listing index plus `onerror` plus the browser cache; the image cache can be cut cheaply | N2, N3 |

### Ideal Final Result
- A complete copy of the catalogue, under a day old, sits in one local store before any person or agent asks for it.
- One self-scheduling sweep loop keeps it current on about 3% of the daily budget.
- The web UI and the MCP server only read that store. No request from a person or an agent waits on the API or spends budget in normal running.
- Every value carries whether it is known and when it was fetched.
- The token, the budget and API access live in one place.
- At any minute of the 4 hours, the repository plus NEXT.md is a coherent submission, so the stop is just a commit.

---

## Decisions the author needs to make

The lenses disagreed or left these open. Each should become a row in the Decisions table.

1. **Day boundary:** rolling 24 hours (design) or calendar UTC day (implementation-readiness, structural). Recommendation: rolling.
2. **Budget split:** fixed caps with a guaranteed web share, or priority with the warmer using leftover slots. Either fits one SQL clause. The MCP daily cap ranges from 50 to 100.
3. **Retries:** none, so the sweep loop is the retry (codebase-details), or at most one through a fresh reservation (implementation-readiness, design).
4. **Fragment endpoint:** delete it, or keep it as the `/heroes/{id}` deep link. Also whether to keep `blazor.web.js` at all. The codebase-details lens recommends removing it.
5. **Where the sweep runs:** Web only, with the catalogue status shown in MCP (recommended for the 4 hours), or a lease so either process can run it (NEXT.md).
6. **Snapshot paging, if not cut:** snapshot with the `ON CONFLICT` fix, keyset paging, or offset paging with a banner.
7. **Letter set:** the 8 letters derived from akabab names, or a full 27-search sweep. The difference is about 19 requests a cycle.
8. **Reset safety:** a separate `budget.db`, or a `--reset-cache` command that keeps `api_calls`.
9. **Review round length:** 10, 12 or 15 minutes. B1 uses 15.
10. **How the work before the timer is presented:** recommendation is open disclosure with dates in the README.

## Alternatives worth recording as weighed

- **MCP inside Heroes.Web over streamable HTTP (`ModelContextProtocol.AspNetCore`).** It would remove the two-writer SQLite problem, the cross-process budget and the empty-database start. Rejected: it opens a network port, makes authentication a live question, and goes against the decided stdio transport. Every lens that raised it said to record it under "Alternatives considered".
- **MCP reads the cache only and queues fetches for the warmer.** The token lives in one process and the budget has one writer. The cost is that MCP depends on Web running. Recorded as the production next step.
- **A lease row so either process runs the sweep,** or a separate worker or seed CLI. Deferred to NEXT.md.
- **Seeding from akabab `all.json`.** Rejected: the brief applies the same budget to akabab, and the live sweep costs only 10–20 requests.
- **Per-id TTL refresh versus refresh by sweep.** Sweep chosen.
- **Fixed per-consumer shares versus priority versus one pool with a reserve.** See decision 2.
- **`System.Threading.RateLimiting` as the shared budget.** Rejected: it works within one process only. Acceptable as an extra in-process limit on MCP's 2 a minute.
- **Redis or Postgres now.** Rejected for one laptop; named as the swap behind the seams.
- **EF Core migrations versus hand-written SQL with `user_version`.** The hand-written migrator was chosen: it is lighter, avoids two processes racing on migrations, and keeps the budget SQL visible.
- **Interactive Server, htmx, or plain JavaScript for expanding rows, versus native `<details>`.** `<details>` was chosen once the preload exists.
- **Snapshot (`asof`) versus keyset versus offset paging with a banner.** See decision 6.
- **The standard resilience handler versus a plain timeout.** The plain timeout was chosen, because hidden retries are hidden budget spend.
- **A redacting logging wrapper or `Microsoft.Extensions.Http.Diagnostics` path redaction, versus `RemoveAllLoggers` plus a sentinel test.** The second option was chosen: it is cheaper and can be checked.
- **Polly chaos strategies versus a custom handler returning the real error-200 bodies.** The custom handler was chosen.
- **jsDelivr for images.** Rejected: it covers only 563 heroes, against 666 in `.backup/images/lg`, and it departs from the brief.
- **A local image cache versus hotlinking GitHub.** Hotlinking is acceptable for the demo. The cache answers GitHub's throttling of anonymous traffic.
- **Showing the raw source string next to parsed values.** Rejected beyond a tooltip, because it passes the API's data shape through to users.
- **Relative age only versus absolute UTC plus relative age.** Both, because the agent and support staff need the absolute time.
- **Cutting the squad tool earlier.** Rejected: it is the only extra the brief names, it is a pure function over the cache, and it shows a second, non-trivial consumer of the same cache.
- **Letting `search_heroes` page the whole catalogue versus adding a stat filter.** The filter was chosen; paging invites the agent to loop.

---

## Technical claims checked by the codebase-details lens

| Plan claim | Verdict | Confidence |
| --- | --- | --- |
| RazorComponentResult returns a server-rendered fragment from a minimal API endpoint | Correct since .NET 8. Needs `AddRazorComponents()`. Don't rely on a cascaded `HttpContext` inside it. | High |
| Enhanced navigation does not re-run scripts; hook `enhancedload` or opt out | Correct. The `toggle` event does not bubble, so a delegated listener needs the capture phase. | High |
| `[SupplyParameterFromQuery]` holds query state | Correct, including binding `open=69&open=70` to an array. | Medium-high; verify the array binding |
| SQLite WAL shared by two processes | Works on a local Windows disk. The deferred read-then-write in "checked in one transaction" fails (see B4). | High on WAL behaviour; medium on retry details |
| MCP logs must go to stderr | Correct. The default console logger writes to stdout, and `dotnet run` adds build output (see E4). | High |
| The C# MCP SDK covers stdio tools | Correct (`AddMcpServer().WithStdioServerTransport().WithToolsFromAssembly()`). Pin the version. | Medium-high |
| HttpClient logging leaks the token | Correct, through the inner handler's logger; .NET redacts the query, not the path. | High |
| TimeProvider and FakeTimeProvider | Correct. `HttpClient.Timeout` ignores TimeProvider. | High |
| Rate budget shared by two processes | Must live in SQLite; `System.Threading.RateLimiting` works in one process only. | High |
| User secrets in the MCP process | They don't load, because the process runs as Production; load them explicitly (see E4). | High |
| Runtime images served from `data/images` | `MapStaticAssets()` does not serve files written at runtime (see N3). | Medium-high |
| A transport interface for the MCP swap | Not needed; the SDK is the boundary. | High |

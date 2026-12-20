# Hero lookup over superheroapi.com: agent-ready, honest about unknowns and data age

* **Author:** Joe Luo
* **Date:** 2026-12-20

## Overview

A small product over superheroapi.com with a shared cache, a web UI and an MCP server for agents. It serves two users:

1. **A person checking a hero's details**, such as a writer or a game master. They find a hero by name, confirm it is the right one (Batman 69 and Batman 70 both exist), read the appearance facts, and use them elsewhere. They are harmed by an unknown height shown as 0 cm, a weight in the wrong unit, or the wrong Batman.
2. **An agent acting for that person.** It answers questions such as "who is taller?" or "which heroes have intelligence over 90?", and builds a squad for a purpose. It is harmed by a null read as zero, data with no age, or an error it cannot act on. Agents repeat what they are given, so a wrong value travels further.

The product decision is to **say how old the data is and when a value is unknown, rather than spend budget keeping data fresh.** This has the same shape as serving trusted ratings data to people and agents.

**Success means:**
- Any of the roughly 732 heroes can be found by name from the cache, with no API call.
- No unknown value is shown as a value, and no value appears in the wrong unit.
- Every card and tool result says how old its data is.
- When the API fails or the budget is spent, cached lookups still work and the user gets a calm message in plain words.

**Quality bar: production-shaped, not production-ready.** The parts that change on deployment sit behind seams, and each swap is listed under next steps:

| Seam | Swap |
| --- | --- |
| Cache repository | Postgres |
| Budget store | A shared limiter such as Redis |
| MCP transport | Streamable HTTP with OAuth |

Authentication and hosting are not decided yet.

**Stack:** C#/.NET 10, one solution with three projects:
- **Heroes.Core:** the model, mapper, API client, budget, store and sweep.
- **Heroes.Web:** Blazor static server-side rendering.
- **Heroes.Mcp:** an MCP server over stdio.

Both hosts share one SQLite file in WAL mode.

## Analysis

Seven Goldfish lenses reviewed the concept. The full report is in [docs/brainstorm/goldfish-synthesis.md](docs/brainstorm/goldfish-synthesis.md). They found 4 blockers, 24 major findings and 11 nits. No lens proposed replacing the architecture. The risk lies in five areas: the schedule, the hard budget, plan text written before the spike, mechanisms the spike made unnecessary, and the agent user's contracts.

### 1. The schedule and the stop

- The agreed split adds up to 210–270 minutes. It has no slot for the README, the next-steps list or the PR description, and the brief requires both the README and the next steps.
- The cut order is not a build order. Snapshot paging, `open=` and the image cache were planned inside the UI block, ahead of the MCP server and the failure paths, which are floor items. When the UI overruns, the items meant to be cut first are already half built.
- All three review rounds sit at the end, so their findings arrive when no time is left to fix them.

**Decided schedule (240 minutes).** The clock starts at the build on Monday 21 Dec. The design work happens before the clock and is disclosed with dates in the README's "How the time was spent" section: the spike on 18–20 Dec, and the brainstorm, design draft and design review on 20 Dec. SPEC.md and CLAUDE.md are finished before the clock starts.

| Time | Block |
| --- | --- |
| 0:00–0:15 | Solution skeleton (`dotnet new blazor --interactivity None`, Core, Mcp, tests); README skeleton; NEXT.md seeded from the out-of-scope table |
| 0:15–1:30 | Core floor |
| 1:30–1:45 | Review round 1 |
| 1:45–2:45 | Web floor and MCP floor |
| 2:45–3:00 | Review round 2 |
| 3:00–3:25 | Extras |
| 3:25–3:40 | Review round 3, as a pre-PR review |
| 3:40–4:00 | README, NEXT.md and PR description (cannot be cut) |

**Rules for the build:**
- Extras are built in reverse cut order: stat filter, squad tool, `open=`, image cache, snapshot paging.
- Each extra gets its own commit, so a cut means "not started".
- Time triggers decide the cuts:

  | At | If this isn't true | Cut |
  | --- | --- | --- |
  | 1:30 | Core is green | Snapshot paging |
  | 2:15 | List and card are green | Image cache |
  | 2:45 | `search_heroes` and `get_hero` work in MCP Inspector | `open=` |
  | 3:00 | The squad tool has started | Squad tool |

- **Expect most extras to go to NEXT.md.** The extras block is 25 minutes. The five extras together need roughly 75: about 10 for the stat filter, 25 for squad, 5 for `open=`, 15 for the image cache and 20 for snapshot paging. On schedule, the stat filter and the squad tool fit; the rest go to NEXT.md as designed next steps, not as misses.
- **Review triage:** blockers are fixed within the round. Majors are fixed only if the fix takes 5 minutes or less. Everything else goes to NEXT.md and is logged as an overrule.

### 2. One source of truth

The working plan (Plan tab) still contradicts the live spike in about ten places:
- the image slug rule, against the saved listing;
- 168 heroes without an image, against 66;
- ids 1–731, against 732;
- the squad tool cut first, against cut last;
- one review round, against three.

An implementing agent would follow the plan. A gap-fill loop bounded at 731 never loads hero 732, which breaks the "found from the cache" goal.

**Resolution:**
- SPEC.md becomes the design doc, written only from the brainstorm decisions and the spike findings.
- The plan becomes history.
- CLAUDE.md says "SPEC.md wins".
- The highest hero id is data, not a constant.

### 3. The hard budget across two processes

- **The budget check races.** "Checked in one transaction" means read, then write, in a deferred WAL transaction. With two processes, that either fails with SQLITE_BUSY_SNAPSHOT or lets both processes spend. Holding a write lock across a 0.8–1.6 s API call blocks the other process.
  - **Resolution:** reserve the request in one atomic `INSERT … SELECT … WHERE` before the HTTP call, and check the rows affected. Count every attempt, including timeouts and errors that come back as HTTP 200.
- **The resilience handler retries hidden.** It retries up to 3 times by default, so one click can spend 4 requests. Every API error comes back as HTTP 200, so the retries only ever fire on transport faults.
  - **Resolution:** a plain timeout and no automatic retry. The next sweep cycle is the retry.
- **The caller shares leave the person nothing.** The warmer's 8 a minute plus MCP's 2 a minute use all 10. MCP has no daily cap, so a looping agent empties the day in about 4 hours.
  - **Resolution:** one allocation table, enforced through a `caller` column in the reservation.
- **A cache reset is also a budget reset.** Deleting the database deletes the day's spend record. Two different database paths would silently split the budget in two.
  - **Resolution:** one required absolute database path, logged at startup and shown on /health. A reset command clears the heroes but never the request log.
- **A calendar day allows 1,000 requests around midnight.** A rolling 24-hour window uses the same table and query as the minute window.

### 4. Mechanisms the spike made unnecessary (capabilities kept)

Search returns complete records, so several mechanisms in the plan exist for per-hero loading that no longer happens. Every lens proposed keeping each capability with a cheaper mechanism. The reviewers estimate this saves 30–80 minutes, and they give it as the way the full plan fits.

**Adopted by the author on 2026-12-20:** every capability stays, and the mechanisms below replace the plan's.

| Capability | Mechanism in the plan (replaced) | Adopted mechanism |
| --- | --- | --- |
| Load the catalogue and keep it fresh | Bootstrap with saved progress, plus per-id refresh, oldest first | One `CatalogueSweep` routine for both: letter searches, then `/id` for gaps not yet tombstoned, upsert by id. About 10–20 requests a cycle; resume follows from the stored rows |
| Answer a search the cache cannot | Call `/search/{name}` on every miss | Once the catalogue is complete, a miss is an answer ("not in the 732-id catalogue as of …"), costing nothing. Before that, fall back within the caller's share and cache negative results |
| Expand a row to the hero card | Fetch a fragment with JavaScript, plus an enhanced-navigation hook | Render all cards on the server inside closed `<details>`, with lazy images. No fragment and no JavaScript |
| Fix mapper bugs found in review | Re-sweep or wipe the database | Store `raw_json` and `mapper_version`, and re-map rows on startup at no budget cost |
| Develop and demo offline | Live calls | A fixtures mode serving the saved spike responses, plus a fault handler returning the real HTTP-200 error bodies |

### 5. The agent user's contracts

- **One stated job has no tool.** "Heroes with intelligence over 90" can't be answered: `search_heroes` matches names only. Add optional stat filters and sorting over SQLite. Unknown values are excluded and counted.
- **No shapes are defined** for MCP input, output or errors.
  - Search returns summary rows plus a catalogue status.
  - `get_hero` returns nullable fields with `fetched_at`, `age_hours` and `stale`.
  - Errors carry a code, a retryable flag and a retry time.
  - A cached hero returned while the API is failing counts as a success, with a notice.
- **An MCP server started alone on an empty database returns nothing and doesn't say why.** Every result carries the catalogue status, and the README says to start the web app first.
- **MCP over stdio breaks in practice:**
  - The default console logger writes to stdout.
  - `dotnet run` adds its build output.
  - A running server locks its DLLs on Windows.
  - User secrets don't load when the client launches the server, because it runs as Production.
  - **Resolution:** log to stderr, launch the built DLL, load user secrets explicitly, and add a stdio smoke test.

### Other major findings

- **Token handling.** The inner handler logger in IHttpClientFactory writes the full URI, and .NET redacts query strings, not paths. Remove all HttpClient loggers. Add the token in the innermost handler. Prove it with a sentinel test across every failure mode, checking logs, exceptions, HTML, /health and MCP results.
- **A missing or rejected token has no defined behaviour.** Store the auth state in SQLite, so neither process keeps spending with a bad token.
- **Failures have no single taxonomy and no fixed wording.** Add one table: cause, detection, web text, MCP code, retry policy, test.
- **A warmer exception stops the web host,** because `BackgroundServiceExceptionBehavior` defaults to stopping it.
- **Publisher and alignment don't tell duplicates apart.** Batman 69 and 70 are both DC and both good. The live `/search/a` alone holds 13 repeated names, including Spider-Man ×3 (Peter Parker, Miguel O'Hara, Miles Morales) and Goliath ×3. The full name is sometimes empty (Atom 51, Atlas 49, Blizzard 117, Namor 482), so only the id always tells heroes apart. The publisher field sometimes holds another hero's name: Angel 24 gives "Archangel", Batgirl 63 "Oracle", Captain Marvel 157 "Binary". Resolution: see the duplicate names decision.
- **"Unknown" covers four states:** no value at the source, a value rejected as nonsense, not loaded yet, and no image. Each needs its own wording.
- **"As of", `asof`, `fetched_at` and "stale" overlap.** Define them once, all in UTC.
- **The mapper must never throw.** Test it against the 481 live records, not only akabab's data.

### Inventive contradictions and the Ideal Final Result

The spike already resolved the two main contradictions: a complete catalogue against 10 requests a minute, and freshness against 500 a day. Search returns complete records. Most of the major findings come from the plan not yet applying that everywhere.

**The Ideal Final Result:**
- A complete copy of the catalogue, under a day old, sits in one local store before anyone asks for it.
- One self-scheduling sweep keeps it current on about 3% of the daily budget.
- Both hosts only read that store.
- Every value carries whether it is known and when it was fetched.
- At any minute of the 4 hours, the repository plus NEXT.md is a coherent submission.

## Goals vs. Non-Goals

* **In-Scope Goals:**
  - **The floor, required at the 4-hour stop:**
    - every requirement in the brief for the two users: fetch and own model; the 10-a-minute and 500-a-day budget; a cache with fetch times; failure handling; token privacy; a hero list with search and paging (`q` and `page` in the query string); a hero card with image, gender, race, height, weight, eye and hair colour; MCP `search_heroes` and `get_hero` over the same cache;
    - the failure paths, with fault injection;
    - /health;
    - the README, with a runbook and a section on how the time was spent;
    - NEXT.md.
  - **Extras, in build order:** a stat filter on `search_heroes`; the `build_squad` tool; an `open=` permalink; a local image cache; snapshot paging. The author keeps all of them in the plan. The cut order (and time triggers) protects the stop.
  - **Production-shaped seams:** the hero repository, the request budget, the API client, the image index and `TimeProvider`.
* **Out-of-Scope Non-Goals:**
  - Login and user accounts. Kestrel listens on localhost only.
  - MCP authentication and network transport. It runs over stdio only.
  - Hosting, containers, CI and deployment.
  - Several instances. That needs Postgres and Redis behind the seams.
  - Editing hero data.
  - Seeding from akabab: a token was obtained, and the brief gives akabab the same budget.
  - OpenTelemetry tracing.

## Alternatives Weighed

- **Cutting the parts the preload makes less necessary:** snapshot paging, bootstrap resume, lazy card fetch, the MCP fetch share and per-id refresh. Rejected by the author, who keeps the full plan's capabilities.
- **Building the plan's original mechanisms as written:** separate bootstrap and per-id refresh, an API call on every cache miss, a card fragment fetched with JavaScript, and mapped columns only. Rejected by the author in favour of the cheaper mechanisms in Analysis 4. The originals were designed for per-hero loading, which the spike showed isn't needed, and they would cost an estimated 30–80 minutes more.
- **"The user is me, running locally."** Rejected by the author in favour of two named users and a production-shaped bar.
- **"Production-ready once auth and hosting are decided."** Rejected by the author: SQLite, the budget store and the stdio transport all change with hosting, so the claim is "production-shaped".
- **MCP inside Heroes.Web over streamable HTTP.** It would remove the two-writer and cross-process budget problems. Not chosen: it opens a network port and makes authentication a live question.
- **MCP reads the cache only and queues fetches for the warmer.** One process would hold the token and write the budget. Deferred as the production next step.
- **A lease, so either process can run the sweep.** Deferred to NEXT.md.
- **Seeding from akabab `all.json`.** Rejected: the brief gives akabab the same budget, and the live sweep costs only 10–20 requests.
- **Per-id refresh, oldest first.** Rejected by the reviewers in favour of refresh by sweep. After bootstrap, every hero expires on the same day, which would cost about 731 requests at once.
- **`System.Threading.RateLimiting` for the budget.** Rejected: it works within one process only.
- **Redis or Postgres now.** Rejected for one laptop. They are named as swaps behind the seams.
- **EF Core migrations.** Rejected in favour of hand-written SQL versioned with `PRAGMA user_version`, which avoids two processes racing on migrations.
- **Interactive Server, htmx or JavaScript to expand rows.** Rejected in favour of native `<details>`.
- **The standard resilience handler.** Rejected in favour of a plain timeout, because hidden retries are hidden budget spend.
- **A redacting logger wrapper.** Rejected in favour of removing the HttpClient loggers and a sentinel test.
- **Polly chaos strategies.** Rejected in favour of a fault handler returning the real HTTP-200 error bodies.
- **jsDelivr for images.** Rejected: it covers only 563 heroes, against 666 in `.backup/images/lg`.
- **Building image URLs from the brief's slug rule.** Rejected: it misses Ra's al Ghul and can't name heroes akabab never had. Use the saved folder listing instead.
- **Showing raw source strings next to parsed values.** Rejected beyond a tooltip, because it passes the API's shape through.
- **Keeping one hero per name in the squad, the strongest.** Rejected by the author: heroes that share a name are different characters (Peter Parker and Miles Morales), so they are labelled, not removed.
- **A configurable budget unit (requests or heroes).** Not built: the brief says requests. The `units` seam keeps the change to about 15 minutes.
- **Cutting the squad tool first.** Rejected: it is the only extra the brief names, it is a pure function over the cache, and it shows a second, non-trivial consumer of the same cache.
- **Letting agents page the whole catalogue for stat questions.** Rejected in favour of a stat filter, because paging invites the agent to loop.

## Key Decisions & Staging for Next Steps

**Decided:**
- **Users and success measures:** as in the Overview.
- **Quality bar:** production-shaped, with seams named.
- **Scope:** keep the full plan, with the floor and the cut order as above.
- **Mechanisms:** the cheaper mechanisms in Analysis 4: refresh by sweep, a miss answered from a complete catalogue, cards rendered inline in `<details>`, `raw_json` with re-mapping, and a fixtures mode.
- **Time:** the clock starts at the build. Design is done before it and disclosed with dates in the README. The 240 minutes cover the build, three spread review rounds and the write-up, on the schedule in Analysis 1.
- **Day boundary:** a rolling 24-hour window, using the same `api_calls` table and query as the minute window.
- **Superseded by the design review (2026-12-20):** the author changed four decisions below. (D1) Only the Web sweep calls the API; MCP reads the cache and holds no token, so the budget split and caller caps are gone. (D2) Every plan step is tested at `standard`, plus three named safety tests. (D3) Re-mapping and `mapper_version` move to NEXT.md; `raw_json` stays. (D4) Browser image loads from akabab do not count against the API budget; the requirements brief's "same rate budget" applies only to akabab's REST API as a fallback. See docs/designs/review/consolidated_review_report.md.
- **Budget split:** fixed caps, enforced in the single reservation statement through a `caller` column. The warmer gets at most 6 a minute and 400 a day. MCP gets at most 2 a minute and 75 a day. 2 a minute are always kept free for the web.
- **Retries:** none. The client uses a plain timeout, and the next sweep cycle is the retry. Every attempt is counted as spent.
- **Where the sweep runs:** in Heroes.Web only, with the logic in Core. Every MCP result carries the catalogue status, and an empty cache returns `catalogue_loading`. A lease, so either process can sweep, goes to NEXT.md.
- **Letter set (changed while reconciling the draft, 2026-12-20):** the 8 strings `a`, `o`, `e`, `i`, `-`, `u`, `s`, `q`, then `/id` for gaps not yet tombstoned, at about 10–20 requests a cycle. The author chose this over the full 27-search sweep. The 8 letters were derived from akabab's names and aren't checked against the live catalogue, so the gap-fill catches any hero they miss.
- **Reset safety:** a `--reset-cache` command clears the heroes and the sweep state, but never `api_calls`.
- **Duplicate names:**
  - The id is the key everywhere; names are for display only.
  - Every list row, card, squad line and MCP result shows the name, the full name when the source has one, the publisher and `#id`. For example: "Batman, Terry McGinnis, DC Comics, #69" and "Atom, DC Comics, #51".
  - The MCP tool descriptions say "names repeat; use id".
  - The squad tool removes nothing because of a shared name: Peter Parker and Miles Morales can both be picked, each labelled. A hero can't be picked twice, because the cache holds each id once.
  - Tests cover:
    - Batman 69 and 70 render different text;
    - a hero with an empty full name still renders with its id;
    - a squad can contain two heroes with the same name.
- **Same person under several ids (decided during drafting, 2026-12-20):**
  - The live data has 12 full names on more than one id. Iron Man #346 and Ironman #732 are identical copies (Tony Stark). Hank Pym appears four times, as Ant-Man, Giant-Man, Goliath and Yellowjacket.
  - The author chose to link aliases everywhere. Records with the same non-empty, normalised full name form one person.
  - Cards and `get_hero` show "Also appears as …".
  - A squad never holds two records of one person, and reports the ones it left out.
  - The publisher-names-the-alias link is supporting evidence, not a condition. Requiring it would miss Iron Man and Ironman.
- **Publisher is not trusted as a disambiguator.** The mapper keeps the source value but tests that it can hold another hero's name ("Archangel", "Oracle", "Binary"). The id does the disambiguating.
- **Budget unit seam (the switch itself is not built):**
  - The reservation sums a `units` column rather than counting rows. Today every request is 1 unit.
  - `api_calls` records `heroes_returned`.
  - The sweep's `/id` gap-fill also serves as a by-id sweep where every id is a gap.
  - If the budget turned out to count heroes, the change would be: units = heroes, searches off, sweep by id. That takes about 15 minutes, and it's a likely live-change request.
  - The brief says "requests", so this stays a seam, not a setting.
- **Data facts from the live spike (20 Dec):**
  - Search returns full records, as a substring match.
  - Errors come back as HTTP 200.
  - All values are strings.
  - 110 of 481 heroes have `"null"` stats.
  - Ids go up to 732.
  - There are no rate-limit headers.
  - Images: 666 of 732 ids have a file, listed in the saved folder listing.

**What egm-draft must carry into SPEC.md:**
- the schema DDL;
- the atomic reservation SQL;
- the budget allocation table;
- the failure taxonomy with fixed wording;
- the MCP contracts;
- the definitions of unknown states and data age;
- a traceability table (brief requirement ID → section → test → floor or cut);
- user journeys;
- the pinned packages;
- a seams table;
- document roles: SPEC is the design doc, decisions.md logs overrules, CLAUDE.md holds working rules, NEXT.md holds cut items and future work, and the README links to the rest rather than copying them.

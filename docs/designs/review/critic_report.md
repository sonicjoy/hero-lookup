# Goldfish Review Report: Stage 7 (Critic Review)

**Target:** `docs/designs/hero-lookup.md` (lines 1–311, the feature spec; the Detailed Implementation Plan from line 312 on is out of scope)
**Standard:** `feature-spec-standard.md` (egm-design and egm-structural); persona rules only (egm-style)
**Context:** `concepts_brief.md`, `spike/akabab-findings.md`, `spike/spike-output/SPIKE.md`

Items already reported in earlier stages are not repeated here. Where a finding adds new evidence to one of them, it says so.

## Reviewer Status

| Reviewer | Status | Raw findings (B / M / N) |
| --- | --- | --- |
| `egm-design` | completed | 1 / 8 / 8 |
| `egm-structural` | completed | 2 / 9 / 10 |
| `egm-style` | completed | 0 / 9 / 18 |

After deduplication: **1 Blocker, 17 Major, 23 Nit.**

Severity splits I resolved:
- Missing Risks section: structural rated it Blocker, design rated it Major. Reported as Major, because the Failures and Seams tables already cover part of it.
- Sweep naming ("warmer"): style rated it Major, structural rated it Nit. Reported as Nit.
- `BEGIN IMMEDIATE` claim: style rated it Major, design rated it Nit. Reported as Nit, because the reservation is a single `INSERT … SELECT`, which is atomic in autocommit anyway.

---

## Blocker

### B1. The sweep never resumes a partly loaded catalogue
* **Reviewer Lens:** `egm-design`, `egm-structural`
* **Affected Scope:** line 154, compared with lines 161, 96 and 182–184; affects R1.4 and CUJ 2
* **Problem:** Line 154 runs the sweep only "when the heroes table is empty, or when the oldest `fetched_at` is past the time-to-live". It never checks `catalogue_complete`. Suppose Web restarts partway through the first cycle. The table is no longer empty, and every row is fresh. The sweep therefore doesn't run again for 7 days, so `catalogue_complete` is never set. Line 161's promise that "a restart resumes from `letters_done` and the stored rows" can't happen, because the trigger never reaches that code. The same failure occurs when a cache-miss `/search` from Web or MCP (lines 96, 183) stores rows before the first sweep starts: the sweep never runs at all.
* **Why it matters:** Restarting the dev host during a 4-hour build is the most ordinary case there is. The warmer runs at 6 requests a minute, so the first load takes several minutes. An implementer following the doc literally builds this bug, and R1.4, CUJ 2 and the "found from the cache" goal all fail. This is a different defect from the reported "sweep can loop after 7 days".
* **Proposed fix:** Trigger the sweep when `catalogue_complete` is not 1, OR the heroes table is empty, OR the oldest `fetched_at` is past the TTL. State whether a cache-miss search stores the heroes it returns. Add a test that restarts after half the letters and expects `catalogue_complete = 1` without moving the clock forward 7 days.

---

## Major

### M1. `auth_state` has no starting value, no Fixtures rule and no way back from `denied`, and it puts one process's config into shared state
* **Reviewer Lens:** `egm-design`, `egm-structural`
* **Affected Scope:** lines 118, 144, 154, 198, 257; CUJ 4 (line 75)
* **Problem:**
  * Nothing ever sets `ok`. Line 144 blocks every reservation until `auth_state = ok`, so an empty database never makes a call.
  * Fixtures mode is the development default (line 257) and may run without a token. If it writes `missing`, the fixtures E2E tests can never load a catalogue.
  * Once `denied` is stored in SQLite, nothing clears it. Fixing the token doesn't bring live lookups back, and the doc doesn't say whether `--reset-cache` (line 125) clears it.
  * "No token" is a fact about one process's configuration, yet line 198 writes it to the shared `kv` table. The concepts brief (line 132) names the likely failure: the agent client starts MCP without user secrets. That MCP process writes `missing`, and Web, which holds a valid token, stops sweeping and stops lookups. If each process writes `ok` at startup instead, the two overwrite each other's value.
* **Why it matters:** One misconfigured MCP launch can silently disable the whole product, and the operator has no documented way to recover.
* **Proposed fix:** Add an `auth_state` state table covering: startup with a token, startup without one, Fixtures mode (always `ok`), the move to `denied`, and how `denied` clears. Keep `missing` in memory per process and never write it to `kv`. Store `denied` together with a hash of the rejected token. At startup, a process whose token hash differs clears `denied` and makes one probe call, charged to its own share. Add the matching rows to the Failures table, CUJ 4 and the runbook.

### M2. The lookup rules leave out uncached ids and don't say where the negative cache lives
* **Reviewer Lens:** `egm-design`
* **Affected Scope:** lines 178–185, 215, 96, 102–121, 58
* **Problem:**
  * Line 185 covers an id above `max_known_id` and an id in `absent_ids`. It doesn't cover the common `get_hero` case while the catalogue is incomplete: an id at or below `max_known_id` that isn't cached yet. The doc doesn't say whether that id costs an `/id` call, or from whose share. A `get_hero` call with 10 ids could need 10 requests, which is 5 times MCP's limit of 2 a minute.
  * The negative cache (line 184) has no table in the schema, so it is presumably in memory in each process. MCP restarts with every client session, so it loses the cache each time. "Until the sweep ends" has no meaning when the sweep never runs (CUJ 8).
  * Line 58 makes a single instance a non-goal, but stdio starts one MCP process per client session. MCP Inspector plus Claude Code already makes two.
* **Why it matters:** These are the most frequent agent requests, and the spec leaves their cost and failure behaviour undefined.
* **Proposed fix:** Add a rule: an uncached id costs one `/id` call within the caller's share. If the budget is refused partway through a list, the remaining ids go into `not_found` or a new `deferred: [id]` field, and the call still succeeds. Then either add a `negative_queries(query_norm, checked_at)` table, cleared when `catalogue_complete` is set, or state that the cache is per process and accept the extra spend, which MCP's 75-a-day cap bounds. Rewrite line 58 to say that any number of MCP processes is supported, because the per-caller caps live in SQLite.

### M3. The sweep has no backoff for failures other than budget refusals
* **Reviewer Lens:** `egm-design`
* **Affected Scope:** lines 142, 154, 161
* **Problem:** Only a budget refusal waits (until `retry_after`), and only a real 429 or 503 sets `paused_until`. The doc doesn't give the worker's loop interval. It also doesn't say what happens after a timeout, an HTML body or an `upstream_error`. With no retries, and "the next sweep cycle is the retry", a persistent upstream fault makes the worker retry the same letter or id at the warmer's cap of 6 a minute. That uses its 400-a-day share in about 67 minutes, and every failed attempt counts as spent.
* **Why it matters:** One bad upstream hour can use up the day's budget and block Web and MCP lookups too.
* **Proposed fix:** Set a loop interval. Add exponential backoff per failure kind (for example 1, 5, then 30 minutes), stored in `paused_until` or a `sweep_backoff_until` key. Stop the cycle after N consecutive upstream failures and show that on `/health`.

### M4. Nothing protects the floor if it overruns, and line 296 relies on protection that isn't there
* **Reviewer Lens:** `egm-design`
* **Affected Scope:** lines 34–51, 246–249, 296
* **Problem:** Line 296 rejects the reviewers' suggested cuts because "the cut order and time triggers protect the stop". The triggers only cut extras, and the concepts brief's own arithmetic (line 73) already expects most extras not to fit, so the triggers protect almost nothing. Meanwhile the floor carries all of the following, with no fallback if Core isn't green at 1:30:
  * a two-process atomic budget;
  * shared `auth_state` and `paused_until`;
  * re-mapping at startup;
  * `person_key` alias linking on every surface;
  * Fixtures mode and six fault modes;
  * a negative cache;
  * `/health`;
  * `--reset-cache`;
  * the sentinel-token test.
* **Why it matters:** In a timed build, a floor that can't shrink is the most likely reason to miss the deadline. This finding comes from the spec side and differs from the reported tier-vs-schedule Open Questions item.
* **Proposed fix:** Name a reduced floor, in cut order, with a trigger for each item. For example: alias linking becomes labels only (keep `person_key` for the squad); defer `paused_until`, startup re-mapping and the negative cache.

### M5. The `person_key` heuristic is stated as fact, and the squad excludes heroes on it
* **Reviewer Lens:** `egm-design`, `egm-style`
* **Affected Scope:** line 175 (also 49, 225, 241, 278)
* **Problem:** Line 175 says "Records sharing a key are one person" with no conditions. The evidence is the 481-record fixture and two named groups. The concepts brief (line 227) says 12 full names repeat, and the doc doesn't say whether the other 10 were checked. About a third of the catalogue is unchecked. In this data, alternate-universe versions and different people can share a full name. Cards and `get_hero` then assert the link ("Also appears as"), and `build_squad` drops records because of it. Line 175 also contains a hard-to-parse sentence: "The publisher-names-the-alias link is evidence shown in tests, not a condition".
* **Why it matters:** A false merge produces a wrong fact that an agent repeats, and it silently hides a hero from squads. That is exactly the harm the Problem section (line 30) sets out to prevent.
* **Proposed fix:** Call it a heuristic. State how many repeated names were checked by hand. After the first full sweep, add a fixture test that lists every shared-full-name group, checked against a reviewed allowlist and denylist. Alternatively, word the card label as "Same full name as …" and apply squad exclusion only to groups on the allowlist. Record this as a risk (see M10). Rewrite the publisher sentence as: "The publisher field often names the alias (tests show this), but grouping does not require it."

### M6. `stale` has two meanings, and `notice` isn't in the contract
* **Reviewer Lens:** `egm-structural`, `egm-style`
* **Affected Scope:** line 201, compared with lines 214–226 (line 223)
* **Problem:** Line 223 defines `stale` as "true past the time-to-live". Line 201 also sets `stale` when a cached hero is returned because a live call failed, which is a different condition. The `notice` field on line 201 appears in no tool output and not in `HeroDto`.
* **Why it matters:** This is the agent's contract. An agent can't act on a field that isn't specified, and it can't tell "old data" from "the live call failed".
* **Proposed fix:** Keep `stale` for the TTL meaning only. Add `notice?: string` to the outputs of `search_heroes`, `get_hero` and `build_squad`, carrying the failure (or add a `live_lookup_failed` flag). Define the wording of `notice`.

### M7. The doc never defines "unknown" or the data-age terms
* **Reviewer Lens:** `egm-structural`, `egm-style`
* **Affected Scope:** lines 40, 45, 169–176, 181, 201, 206, 210, 215, 218–225, 234, 239–240
* **Problem:** The concepts brief (lines 142–143 and 248–259) requires the design to define four unknown states, each with its own wording: no value at the source, a value rejected as nonsense, not loaded yet, and no image. The spec merges the first two into one null and one "Unknown" without recording that as a decision. `unknown_fields` (line 224) has no stated content. The age terms are never defined in one place: `fetched_at`, `age_hours`, `stale`, "n days old", "over 7 days old", "Oldest data on this page", `sweep_completed_at`, `server_time` and "the catalogue's size and age".
* **Why it matters:** The product's central claim, "honest about unknowns and age", rests on terms the doc never pins down, so the web and MCP surfaces will drift apart.
* **Proposed fix:** Add an H3 under Technical Plan, "Definitions: unknown values and data age". Make it a table with these columns: term, meaning or detection, UTC rule, web wording, MCP field. Either record the merge of "no value" and "rejected value" as a decision, or add an `unknown_reason`. Define `unknown_fields`.

### M8. The failure table has overlapping rows, packs several fields into one column, can't all be tested, and overstates the HTTP 200 finding
* **Reviewer Lens:** `egm-structural`, `egm-style`
* **Affected Scope:** lines 191–199, compared with 258, 42–43, 26 and 300
* **Problem:**
  * A 503 matches both the "Bad body, HTML or 5xx" row and the "Real 429 or 503" row, and only one of them sets `paused_until`.
  * The MCP code column mixes code, retryable and retry_after in three different formats. `retryable` isn't stated for the 429/503 row.
  * The 429/503 row reuses text that blames "the data provider's limit of 10 a minute". That is the wrong cause when the provider throttles us before our own budget runs out.
  * There is no row, and no MCP code, for invalid tool input: a query over 50 characters, more than 10 ids, or a squad size or stats out of range.
  * The `SuperheroApi:Fault` values (line 258) can't produce a 429/503, an HTML or 5xx response, or a busy database. Yet R1.5 and R1.6 promise coverage of "every fault mode".
  * Lines 26 and 300 say every error comes back as HTTP 200. The spike saw only four error kinds. The doc then plans for 5xx, 429 and 503 anyway, and line 300 uses the overclaim to reject the resilience handler.
* **Why it matters:** This table is a contract for both surfaces, and R1.5 and R1.6 claim coverage of it that the fault injection can't deliver.
* **Proposed fix:**
  * Use these columns: Cause | Detected by | Web text | MCP code | retryable | retry_after | How injected or tested.
  * Assign 503 to exactly one row.
  * Give the 429/503 row its own text ("The data provider asked us to slow down…"), marked retryable with `retry_after`.
  * Add an `invalid_argument` row.
  * For each row, either add a Fault value or name the unit test that covers it.
  * Narrow lines 26 and 300 to "every error seen in the spike came back as HTTP 200".

### M9. The sentinel-token test can't see the live token path, and the Token handler leaks the token-bearing URI
* **Reviewer Lens:** `egm-design`
* **Affected Scope:** lines 43, 91, 257–258, 262
* **Problem:** The handler order is Timeout → Fault/Fixture → Token. Fixtures and faults answer above the Token handler, and no test calls the live API. R1.6's sentinel test "across every fault mode" therefore never puts the sentinel token into a URL. Also, a handler that rewrites `request.RequestUri` changes the same `HttpRequestMessage` that comes back up the chain as `response.RequestMessage`. Outer handlers, callers and exception logging can all reach the URI that contains the token. The claim that the Token handler is "the only code that sees the token" (line 262) is false.
* **Why it matters:** The token is the security boundary, and the test meant to protect it can't fail.
* **Proposed fix:**
  * Have the Token handler restore the original relative URI in a `finally` block after `base.SendAsync`.
  * Add a stub primary handler below Token. With the sentinel configured, it throws `HttpRequestException`, times out, returns HTML and returns 503.
  * Assert that the sentinel appears in none of the outputs or logs.

### M10. There is no Risks & Mitigations section
* **Reviewer Lens:** `egm-structural` (Blocker), `egm-design` (Major)
* **Affected Scope:** the whole of lines 1–311
* **Problem:** The standard's "Risks & Limits" rule requires the spec to call out failure modes, security implications, scalability limits and their mitigations. Some of this is spread across Non-Goals, Failures, Token and Seams. These risks appear nowhere:
  * hero text from a third-party API flows straight into an LLM agent's context (prompt-injection exposure);
  * every card loads its image from raw.githubusercontent.com at runtime, which depends on GitHub and sends each user's IP address to it;
  * two processes write one SQLite file, and Windows locks the built MCP DLL;
  * WAL breaks if the database sits on a synced or network folder;
  * the `person_key` heuristic (M5);
  * the 8 sweep letters are unverified against the live catalogue;
  * fixtures can drift from the live API;
  * `api_calls` grows without limit;
  * line 244 rests on an unchecked assumption (M13).
* **Why it matters:** A fresh reader can't list the risks without reading the whole document, and the security risks are missing altogether.
* **Proposed fix:** Add "## Risks & Mitigations" after Alternatives Considered. Make it a table: Risk | Type (security / scalability / failure / schedule) | Impact | Mitigation or accepted | Where specified or tested. Point to the Failures and Seams tables rather than copying them. For the prompt-injection risk, consider tool descriptions that mark hero text as untrusted data.

### M11. The Alternatives section breaks the standard's Alternatives Rule
* **Reviewer Lens:** `egm-structural`, `egm-design`, `egm-style`
* **Affected Scope:** lines 295–310
* **Problem:**
  * Six rows (295, 296, 303, 306, 307, 308) say "Rejected by author" with no link. The standard explicitly forbids attributing a rejection to a maintainer without linking the issue, discussion or decision.
  * Row 296 gives a preference ("every capability stays") rather than a trade-off. It doesn't weigh the 30–80 minutes the cut would save (concepts brief line 107).
  * "The first plan" (line 295) is undefined. "Smooth paging" and "the main trap" (line 306) are subjective or unexplained.
  * Alternatives the concepts brief weighed are missing: a sweep lease (line 185, relevant to CUJ 8), System.Threading.RateLimiting (188), letting agents page the catalogue (201), jsDelivr (195) and cutting the squad tool first (200).
  * The greedy squad algorithm has no alternatives listed.
* **Why it matters:** The standard treats this rule as pass/fail.
* **Proposed fix:**
  * Link each "by author" row to the matching concepts-brief Key Decision, or drop "by author" and give a technical reason.
  * Give row 296 a measured trade-off.
  * Define or remove "the first plan".
  * Add the missing rows.

### M12. Images come from akabab even though akabab seeding is rejected on budget grounds
* **Reviewer Lens:** `egm-design`
* **Affected Scope:** lines 60, 243, 302 (and 305)
* **Problem:** Lines 60 and 302 reject seeding from akabab because "the brief gives akabab the same budget". Line 243 still loads up to 20 images a page from akabab's GitHub repository, with no reservation and no mention of the budget. Either those image loads count against the brief's budget, which breaks R1.2 on the web floor, or they don't, which leaves the seeding rejection without a reason. The API's own `image.url` (superherodb.com) isn't considered either.
* **Why it matters:** The design contradicts its own budget reasoning on a visible, always-on path.
* **Proposed fix:** State the reading explicitly and cite the requirements brief, for example: "The requirements brief's image instructions point to this folder, and images the browser loads are not API requests." Restate the seeding rejection to match. Add an Alternatives row for `image.url` explaining why it wasn't chosen.

### M13. The stat filter (X-STAT) has no behaviour rules
* **Reviewer Lens:** `egm-structural`, `egm-style`
* **Affected Scope:** lines 48, 77–78, 214
* **Problem:** OPT-SQUAD and X-DUP have defined rules, but X-STAT has only parameter names. The spec doesn't say:
  * whether `min` is inclusive (CUJ 6 uses `min=91` for "over 90", which implies it is);
  * which values `order` takes, or the default sort;
  * how the filter combines with `query` and paging;
  * what `excluded_unknown` counts;
  * what happens before the catalogue is complete, when stat answers would be silently incomplete.
* **Why it matters:** The filter can't be implemented or tested from the spec, and the incomplete-catalogue case goes against the doc's own honesty principle.
* **Proposed fix:** Add "### Stat filter (X-STAT)" in the same shape as the Squad section. Include "`min` (inclusive)", "`order` = asc | desc, default desc for a stat and asc for name", and the incomplete-catalogue rule.

### M14. Two goal measures can't fail or contradict the design
* **Reviewer Lens:** `egm-style`
* **Affected Scope:** lines 38, 40, compared with 165
* **Problem:** R1.1's "every hero the sweep finds is stored and mapped" contradicts line 165 ("a bad hero is skipped and logged"). R1.3's "every height, weight and stat parses or is classed as unknown" is always true: a mapper that returns null for every field passes it.
* **Why it matters:** These measures are meant to prove "unknown is never shown as a value", but as written they prove nothing.
* **Proposed fix:**
  * R1.1: "Every hero the sweep receives is stored, or skipped with a log line naming its id. Census: 0 skipped."
  * R1.3: add named expected values from the spike: Dagger height → null; Franklin Storm power → 0; "90,000 tons" → 90,000,000 kg; "61.0 meters" → 6100 cm; `"null"` stats → null; Stardust durability → 110.

### M15. "No page scripts" is contradicted, and line 244 is an unresolved decision written as a build instruction
* **Reviewer Lens:** `egm-structural`, `egm-style`
* **Affected Scope:** lines 230, 306, compared with 238 and 244
* **Problem:** Line 230 says "The product has no page scripts of its own", and line 306 uses that as its reason for keeping enhanced navigation. Yet line 238 adds an inline `onerror` fallback, and line 244 may add a delegated `toggle` listener in `App.razor` if a browser check fails. Line 244's "It survives enhanced navigation" is stated as fact before anyone has tested it.
* **Why it matters:** This is new evidence for the reported Open Questions "None" item. It is a second open decision, and it undermines the rationale in an Alternatives row.
* **Proposed fix:** Change lines 230 and 306 to "no page scripts except the image `onerror` fallback and, if needed, one `toggle` listener". Move the closed-`<details>` image-loading check to Open Questions, or to the implementation step that resolves it. Mark "survives enhanced navigation" as something to verify.

### M16. "The brief" names two different documents, and the spec doesn't say which document wins
* **Reviewer Lens:** `egm-style`, `egm-structural`
* **Affected Scope:** lines 17, 34, 46, 60, 66, 302, 305, 309
* **Problem:**
  * Lines 17 and 66 ("the brief's 'Key Decisions'") mean concepts_brief.md.
  * Lines 46, 60, 302, 305 and 309 mean the requirements brief.
  * Line 34 ("The first nine come from the brief") could mean either. It is also incomplete: OPT-SQUAD, DOC-README and DOC-NEXT come from the requirements brief too (concepts brief lines 44 and 200).
  * Line 66 has no link, and the real heading is "Key Decisions & Staging for Next Steps".
  * The concepts brief asks the spec to define document roles (line 259). It still calls the design "SPEC.md" and says "SPEC.md wins" (lines 88–90). This doc states its precedence only at line 389, which is out of scope.
* **Why it matters:** A reader can't tell which document is the authority for a requirement.
* **Proposed fix:** Use "the requirements brief" and "the concepts brief" consistently, and link each at first use. Add a short "Related documents" block under Overview that gives each document's role and says this doc wins over concepts_brief.md, NEXT.md and decisions.md. Fix line 34's attribution, which the reported traceability-table fix may absorb.

### M17. The API client has no section, and the Technical Plan sections are out of order
* **Reviewer Lens:** `egm-structural`
* **Affected Scope:** lines 98–289
* **Problem:** The diagram (lines 88–90) shows four Core parts, and each gets an H3 except `IHeroApiClient`. The client's behaviour is spread across six places: endpoints (156, 158, 183), the 10 s timeout (only in the Failures table, 195), envelope handling (165), the handler chain (262), the token in the URL path (28) and the no-retries rule (142). Squad, a Core part, sits after the host sections.
* **Why it matters:** The security boundary and the failure mapping have no single place to read or review.
* **Proposed fix:** Add "### API client" after Request budget. Then order the H3s as: Core (Storage, Budget, API client, Mapping, Sweep, Lookup, Squad, Failures), then the hosts (MCP, Web, Configuration), then Seams.

---

## Nit

### N1. SQLite transaction and pragma claims are imprecise
* **Reviewer Lens:** `egm-style` (Major), `egm-design` (Nit)
* **Affected Scope:** lines 100, 124, 129
* **Problem:**
  * Microsoft.Data.Sqlite issues `BEGIN IMMEDIATE` only when the code calls `BeginTransaction()` without `deferred: true`. A plain `ExecuteNonQuery` runs in autocommit mode.
  * `PRAGMA journal_mode=WAL` fails inside a transaction.
  * `busy_timeout` applies to one connection, so it must be set on every connection.
  * Nothing says what an older MCP process (its DLL locked on Windows) does when it sees a newer `user_version` or `mapper_version`.
* **Proposed fix:** Say which transaction approach is used. Set WAL before `BEGIN IMMEDIATE` in `SchemaInitializer`. Put `busy_timeout` in the connection string. State the version-skew behaviour.

### N2. The sweep goes by several names, including in the budget contract
* **Reviewer Lens:** `egm-style` (Major), `egm-structural` (Nit)
* **Affected Scope:** lines 111, 148, 295, 296, 298
* **Problem:** The caller value and the budget table say "warmer". The rest of the doc says `CatalogueSweep` or `SweepWorker`, line 296 says "the preload", and line 298 says "queues fetches for the warmer".
* **Proposed fix:** Rename the caller value to `sweep`, or add "(caller `warmer`)" where SweepWorker is introduced on line 154. Replace "preload" with "sweep".

### N3. A budget refusal doesn't say which limit was hit, and web's caps are unspecified
* **Reviewer Lens:** `egm-design`, `egm-structural`
* **Affected Scope:** lines 134–140, 146–150, 193–194
* **Problem:** Zero rows affected can mean any of four limits. Choosing between `budget_minute` and `budget_day`, and computing `retry_after`, both need a follow-up query that the doc doesn't describe. When MCP hits its own share of 2 a minute, the text blames "the limit of 10 a minute". The web row puts both limits in one cell, leaves the 24 h cell empty, and leaves `@callerMinuteCap` and `@callerDayCap` undefined for web.
* **Proposed fix:** Compute the reason and `retry_after` in the same transaction. Add wording for "this client's share" (or a `budget_share` code). Give web's caps explicitly: 10 a minute and 500 a day, with at least 2 and 25 kept free.

### N4. `name_norm` is undefined, and queries aren't validated
* **Reviewer Lens:** `egm-design`, `egm-style`
* **Affected Scope:** lines 104, 180, 183–184
* **Problem:**
  * The doc doesn't say how `name_norm` handles punctuation, hyphens or diacritics, so "spiderman" won't match "Spider-Man".
  * `%` and `_` typed into a search need escaping for `LIKE`.
  * Web queries have no length limit, while MCP has 50 characters.
  * A query of `..` survives `Uri.EscapeDataString` and collapses the path, which spends a request on a guaranteed error.
* **Proposed fix:** Define the normalisation once. Share one query validator between web and MCP that escapes `LIKE` wildcards, caps the length and rejects input made only of dots.

### N5. Partial results during the first load look complete on the web
* **Reviewer Lens:** `egm-design`
* **Affected Scope:** lines 180–184, 232–235
* **Problem:** Mid-sweep, a search for "batman" can hit the cache, return only #69 and make no call. Only the separate status line hints that the list may be incomplete. MCP returns `complete=false`, but the web rows show nothing.
* **Proposed fix:** Show "Results may be incomplete while the catalogue loads" next to the results until `catalogue_complete` is set.

### N6. CUJ 5 hides the calls needed to find the ids
* **Reviewer Lens:** `egm-design`, `egm-style`
* **Affected Scope:** line 76 (and 214–215)
* **Problem:** The agent has to find the ids first, and `search_heroes` returns no height.
* **Proposed fix:** State the call sequence ("after `search_heroes` resolves the ids, one `get_hero` call…"), or add `height_cm` and `weight_kg` to search rows.

### N7. The tonnes interpretation is stated as fact
* **Reviewer Lens:** `egm-design`, `egm-style`
* **Affected Scope:** line 171
* **Proposed fix:** Write "treated as metric tonnes (the source doesn't specify)". Add a fixture test that checks each "N tons" value against its paired imperial weight.

### N8. The squad "highest average" and its edge cases are undefined
* **Reviewer Lens:** `egm-design`, `egm-style`
* **Affected Scope:** lines 271–275
* **Problem:** The doc doesn't say whether the average is over the chosen stats or all six. It also doesn't cover a pool smaller than `size`, or a stat named twice in `stats`.
* **Proposed fix:** Define all three, and say how a short squad is reported in `pool`.

### N9. Subjective or promotional wording
* **Reviewer Lens:** `egm-style`
* **Affected Scope:** lines 1, 11, 21, 30
* **Problem:** "agent-ready, honest" (title), "A small product", "its data is messy", "at scale" and "travels further" are opinions or metaphors, not facts.
* **Proposed fix:** Use factual wording. For example, make the title "Hero lookup: cached superheroapi.com data with labelled unknowns and record age".

### N10. "Strings in two units" is inaccurate
* **Reviewer Lens:** `egm-style`
* **Affected Scope:** line 23
* **Proposed fix:** "Heights and weights come as [imperial, metric] string pairs; metric values use cm, meters, kg or tons."

### N11. Some goal measures have no pass condition
* **Reviewer Lens:** `egm-style`
* **Affected Scope:** lines 39, 44, 46, 50
* **Problem:** R1.2 says "in a minute" (should be "in any rolling 60 s") and has no 24 h check. R2.1 restates the goal. R3.1's "work" is undefined. DOC-README has no end state.
* **Proposed fix:**
  * R2.1: "`/?q=bat&page=2` returns rows 21–40."
  * R3.1: "Each tool returns a schema-valid result for `batman` / id 69 in MCP Inspector and Claude Code."
  * DOC-README: "…reaches a populated list and a `search_heroes` result."

### N12. X-DUP's "every result" claim is too broad
* **Reviewer Lens:** `egm-style`
* **Affected Scope:** lines 49, 225, 241, 278
* **Problem:** The `also_appears_as: [{id, name}]` entries and the alias lines have no publisher.
* **Proposed fix:** Limit the claim to primary records, or add `publisher` to `also_appears_as`.

### N13. Non-Goals and Alternatives repeat the same reasoning
* **Reviewer Lens:** `egm-style`
* **Affected Scope:** lines 58/304, 60/302, 62/309
* **Proposed fix:** Keep each non-goal to one line and point to its Alternatives row.

### N14. The Mapping table is uneven, and "Known values only" is undefined
* **Reviewer Lens:** `egm-style`, `egm-structural`
* **Affected Scope:** lines 171, 173
* **Problem:** The weight row lacks the height row's "anything else → null", the array-length rule and "never use the imperial value". The row for gender and alignment doesn't list the known values.
* **Proposed fix:** Make the weight row match the height row. List the values: gender Male / Female; alignment good / bad / neutral; anything else → null.

### N15. The example date doesn't add up
* **Reviewer Lens:** `egm-style`
* **Affected Scope:** line 240
* **Problem:** "Data from 20 Dec 2026 14:02 UTC (3 days old)" uses today's date for a 3-day-old fetch.
* **Proposed fix:** Use 17 Dec, or write "(0 days old)".

### N16. The image listing file name doesn't match the spike
* **Reviewer Lens:** `egm-style`
* **Affected Scope:** line 243
* **Problem:** The doc names the file `images-lg.json`. The spike findings call the committed listing `backup_images_listing.json`.
* **Proposed fix:** Use one name, or say the file is renamed when it is embedded.

### N17. "Nothing goes missing" is absolute
* **Reviewer Lens:** `egm-style`
* **Affected Scope:** line 156
* **Problem:** The gap-fill covers only ids up to `max_known_id`. A hero above 732 whose name contains none of the 8 strings would be missed. This is a different angle from the reported count inconsistency.
* **Proposed fix:** "…so no id up to `max_known_id` is missed."

### N18. Section names don't match the standard, and the header has no approver
* **Reviewer Lens:** `egm-structural`
* **Affected Scope:** lines 3–5, 19, 81
* **Problem:** The standard's terms are "Problem Statement" and "Proposed Architecture". The header has no Reviewers or Approver field, although line 353 refers to "the approver".
* **Proposed fix:** Rename the two sections, and add Reviewers and Approver lines to the header.

### N19. CUJ 1's row text leaves out the alignment suffix
* **Reviewer Lens:** `egm-structural`
* **Affected Scope:** line 72, compared with 235
* **Problem:** Line 235 says row summaries end with "· alignment", but CUJ 1's example leaves it out. The E2E test asserts these summaries, so the two must match.
* **Proposed fix:** Add "· alignment" to the CUJ 1 example.

### N20. A list follows a paragraph with no blank line
* **Reviewer Lens:** `egm-structural`
* **Affected Scope:** lines 205–208
* **Proposed fix:** Add a blank line before the list.

### N21. `cycle_started_at` is never used, and "this cycle" is undefined
* **Reviewer Lens:** `egm-structural`
* **Affected Scope:** lines 118, 156
* **Proposed fix:** Say when a cycle starts and when `letters_done` is reset, or remove the key.

### N22. The diagram leaves out the image host and the shared kv state, and CUJ 3 is unclear
* **Reviewer Lens:** `egm-structural`
* **Affected Scope:** lines 74, 84–93
* **Problem:** The diagram doesn't show raw.githubusercontent.com (reached via `IImageIndex`) or the shared `kv` state, though both are part of the data flow. CUJ 3's "the cached results still show" doesn't say which results appear for a name the cache lacks.
* **Proposed fix:** Add both to the diagram. In CUJ 3, say whether the page shows other partial matches or an empty list with the message.

### N23. The failure-mapping row text says "Real"
* **Reviewer Lens:** `egm-style`
* **Affected Scope:** line 197
* **Problem:** "Real 429 or 503" is informal. The rest of this row is covered in M8.
* **Proposed fix:** Rename the cause to "HTTP 429 or 503".

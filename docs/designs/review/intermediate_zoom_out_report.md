# Goldfish Review Report: Stage 8 (Intermediate Zoom Out)

**Target:** `docs/designs/hero-lookup.md` (full file, lines 1-405)

**Standard:** `zoom-out-standard.md`

**Question for this stage:** Stages 5-7 proposed many additions to a doc that has not been edited since. Do those additions push it further over its ~2,500-word budget and the 4-hour build further over schedule? Which ones should be refused or replaced by a cut? What is the smallest set of changes that clears the Blockers and leaves the doc smaller?

## Reviewer Status

| Reviewer | Status |
| --- | --- |
| `egm-zoom-out` | completed |

## The short answer

**Yes: applied as written, the proposed fixes make both overruns worse.**

- **Doc size.** The doc is about 6,000-6,500 words today. The body (lines 1-311) is about 4,300 of those, and the Detailed Implementation Plan (lines 312-405) is about 2,000. Applying every Stage 6 and Stage 7 fix as proposed would take it past 9,000 words.
- **Build time.** The mechanisms those fixes add would put about 150 more minutes into a schedule that line 353 already admits does not fit.

**The cheaper route is to cut first.** Making both hosts read-only (F2), changing what the sweep trigger tests (F3) and recording the tier decision (F4) remove most of the proposed fixes, and shrink the rest to a clause each.

Following the minimum change set below gives:

- **Doc size:** about 2,000 words smaller. That is about 4,100-4,500 words in total, with the body at about 2,400-2,600.
- **Build time:** about 70-100 minutes less.
- **Blockers:** all three genuine Blockers from Stages 5-7 are cleared: S5 B1, S5 B2 and S7 B1. Stage 6 raised none.

Word counts are section-by-section estimates, accurate to about ±15%.

## Prioritized Findings (Blockers -> Major -> Nits)

### F1. The Stage 6 and 7 fixes, applied as written, would take the doc past 9,000 words and add about 2.5 hours of build - Severity: Blocker
* **Reviewer Lens:** `egm-zoom-out`
* **Affected Scope:** All Stage 6 findings (#1-#13) and Stage 7 findings (M1-M17, N1-N23), taken together.
* **Discrepancy Description:**
  * Each proposal is reasonable on its own, but nearly all of them add words. Estimated cost:
    * Stage 6: about +550 words.
    * Stage 7: about +2,700 words. The largest items:

      | Addition | Words |
      | --- | --- |
      | Risks table with 5 columns | +400 |
      | Definitions table | +300 |
      | Failures table rebuilt with 3 more columns | +250 |
      | 5 more Alternatives rows | +250 |
      | `auth_state` lifecycle, including a token-hash probe | +200 |
      | API client H3 | +150 |
      | Stat filter H3 | +120 |
      | deferred ids and `negative_queries` | +120 |
      | reduced-floor list | +100 |
      | `person_key` allowlist | +100 |
      | Nits | about +500 |

  * The new mechanisms would add about 150 build minutes:

    | Mechanism | Minutes |
    | --- | --- |
    | Token-hash probe | 25 |
    | `failed_ids` with backoff | 20 |
    | Circuit breaker | 15 |
    | deferred ids and `negative_queries` | 15 |
    | `person_key` allowlist test | 15 |
    | New fault values | 15 |
    | Refusal reason computed in the transaction | 10 |
    | Shared validator | 10 |
    | Stub handler | 10 |
    | Capped re-fetch | 10 |

* **Rationale & Recommendation:**
  * **Why it matters:**
    * S5 M2 found the doc 2.4 times over budget. These fixes would more than double that overrun.
    * S5 B2 found the schedule tight. These fixes would make it impossible.
    * Most of them patch symptoms of two design choices: two hosts that both write, and a refresh trigger based on `fetched_at`. They patch the symptoms instead of removing the cause.
  * **Fix:**
    * Do not apply the Stage 6 and 7 fixes item by item.
    * Apply the cuts in F2-F4 first. Then apply only what the Ruling Ledger below accepts.

### F3. Fix the sweep trigger by changing what it tests, not by adding a re-fetch - Severity: Blocker (rules on S5 B1 and S7 B1)
* **Reviewer Lens:** `egm-zoom-out`
* **Affected Scope:**
  * The target's kv keys (lines 118-119) and Sweep section (lines 154-161).
  * Related findings: S5 B1, S7 B1, S6 #3 and S7 N21.
* **Discrepancy Description:**
  * S5 B1 proposes a capped `/id` re-fetch of every hero older than `cycle_started_at`.
  * That adds a step, a cap and a property, all to fix a trigger that reads the wrong state.
* **Rationale & Recommendation:**
  * **Why it matters:** The doc has already decided to show how old the data is rather than spend budget keeping it fresh. A hero that the letter searches miss can simply keep showing its age.
  * **Fix:** Rewrite the sweep trigger at line 154:
    * The sweep runs when `catalogue_complete != 1`, or when `sweep_completed_at` is older than `Sweep:Ttl`.
    * A refresh clears `letters_done` and repeats only the letter searches.
    * `catalogue_complete` stays 1 during a refresh, so lookups still cost nothing.
    * Heroes the letters miss keep their `fetched_at`.
  * **Consequences:**
    * A cycle now has a definition: it runs from clearing `letters_done` to setting `sweep_completed_at`.
    * Delete the `cycle_started_at` key. This settles S6 #3 and S7 N21.
    * Refuse the capped re-fetch.
    * Under F2, the second scenario in S7 B1 (a cache-miss search stores rows before the sweep has run) cannot happen.
  * **Add one property to step 6:**
    * A restart after any prefix of the run still reaches `catalogue_complete = 1` without moving the clock forward.
    * Once the sweep is complete and fresh, it makes no calls.
  * **Cost:** about 0 net words and about +5 minutes.

### F4. Record the tier decision and take the cost out of the floor - Severity: Blocker (rules on S5 B2)
* **Reviewer Lens:** `egm-zoom-out`
* **Affected Scope:**
  * Open Questions (line 64-66), the tier definitions (line 316), the tier paragraph (line 353), and steps 1-8.
  * Related findings: S5 B2, S6 #12 and S7 M4.
* **Discrepancy Description:**
  * Line 353 leaves an open decision for the approver: "The approver decides whether to keep these tiers ... The tiers are not lowered here".
  * Open Questions says nothing is open.
  * S7 M4 would add a "reduced floor" section on top of both.
* **Rationale & Recommendation:**
  * **Fix:**
    * Accept S5 B2 Option 1: every step is `standard`.
    * Keep three named safety tests:
      * the reservation's window edges, tested with `FakeTimeProvider`;
      * the sentinel-token test (F7);
      * the restart-resume property (F3).
    * Under F2 there is only one caller in one process, so the CsCheck linearizability test no longer guards anything.
    * Move Stryker, the linearizability test and the model-based tests to NEXT.md.
    * Delete line 316 and the paragraph at line 353, and remove the tier prose from steps 3, 4, 6 and 8.
    * Refuse S5 B2 Option 2.
    * Refuse the reduced-floor section from S7 M4.
  * **Cost:** about -350 words and about -60 to -80 minutes.
  * **Needs the author:** this reverses "The tiers are not lowered here", so the author has to accept it explicitly.

### F2. Make both hosts read-only: one cut that removes the largest group of findings - Severity: Major (rules on S5 M1, extends it to its "Further" option)
* **Reviewer Lens:** `egm-zoom-out`
* **Affected Scope:**
  * Lines 96, 144, 146-150, 178-185, 191-201 and 256.
  * The Alternatives rows at lines 296 and 298.
  * CUJs 3, 4 and 8, the R1.2 measure, and steps 3, 4 and 8.
* **Discrepancy Description:** These findings exist only because Web and MCP can both call the API on a cache miss and share token, auth and budget state across processes:

  | Finding | What it is about |
  | --- | --- |
  | S7 M1 | `auth_state` lifecycle; MCP writing "missing" poisons Web |
  | S7 M2 | uncached ids and the negative cache |
  | S7 M6 | stale data when a live call fails |
  | S7 N3 | which cap refused a call |
  | S7 N4 (path case) | `..` in a path |
  | S7 N5 | partial results on the web |
  | S7 B1 (second scenario) | a cache-miss search stores rows before the sweep runs |
  | S6 #2 | `catalogue_loading` versus the live fallback |
  | S6 #13 | where the negative cache is stored |

  The live path only helps during the first one or two minutes of a cold start.
* **Rationale & Recommendation:**
  * **Why it matters:**
    * This is the YAGNI and minimal-data-flow test from the standard.
    * It matches the brief's Ideal Final Result: "Both hosts only read that store" (concepts_brief.md line 153).
  * **Fix, MCP:**
    * Holds no token, no API client and no budget.
    * Does not run SchemaInitializer. If the file or table is missing, it returns `catalogue_loading`.
  * **Fix, Web:**
    * Calls the API only from the sweep.
    * Keep the reservation SQL, because the budget has to survive restarts. Drop the `LIKE @callerGroup` subqueries and the caller table.
    * `auth_state` lives in Web's memory. Web writes it to kv only so that `/health` and the MCP `catalogue` block can display it; nothing reads it to decide whether to call.
    * A miss before the catalogue is complete returns "Catalogue loading: N of M ids checked".
  * **Delete:**
    * line 201;
    * the budget and upstream rows in the host failure table;
    * the negative cache;
    * the property about 1-8 concurrent initializers;
    * the auth model test for two clients;
    * the MCP half of CUJ 4.
  * **Rewrite:**
    * CUJ 3 becomes: "budget spent or API down: searches still answer from the cache; the status line says updates are paused until HH:MM UTC".
    * Line 58 becomes: "any number of MCP processes is safe; they never write".
    * Line 298 becomes the decision, with two writers kept as the named swap for production.
  * **Cost:** about -500 words and about -30 to -40 minutes.
  * **Needs the author:** this reverses decisions the author recorded at lines 296 and 298, and the "Budget split" bullet in the brief's Key Decisions (line 212). The author has to accept it explicitly. If they refuse, see the Fallback below.

### F5. Merge the three proposals for sweep failures into one small rule - Severity: Major (rules on S5 M6, S5 M7, S7 M3)
* **Reviewer Lens:** `egm-zoom-out`
* **Affected Scope:** Lines 142, 154-161 and 197.
* **Discrepancy Description:** Three proposals protect the same budget in three ways:
  * a `failed_ids` table (S5 M6);
  * a counter of consecutive failures (S5 M7);
  * a backoff schedule per kind of failure (S7 M3).
* **Rationale & Recommendation:**
  * **Fix:**
    * **Pacing:** the sweep makes one call every 10 seconds. This answers S7 M3's missing loop interval.
    * **Backoff:** after any failed call, write `paused_until`. The wait starts at 1 minute and doubles up to 30 minutes; a success resets it. This caps an outage at about 48 calls a day.
    * **Ids that fail:** add a `kind` column to `absent_ids`, with the values `invalid` and `failed`.
      * A cycle is complete once every id has been attempted.
      * Ids marked `failed` are retried on the next cycle.
      * Their count is shown as "K ids could not be loaded" in the status line, on `/health` and in the MCP `catalogue` block.
  * **Refuse:** attempt caps, schedules per failure kind, and a dead-letter table.
  * **Cost:** about +70 words and about +15 minutes.

### F6. Accept the sections the standards require, at minimum size - Severity: Major (rules on S7 M7, M8, M10, M11)
* **Reviewer Lens:** `egm-zoom-out`
* **Affected Scope:**
  * New Definitions and Risks sections.
  * The Failures section (lines 191-201) and the Alternatives section (around lines 290-300).
* **Discrepancy Description:** As proposed, these four sections add about 1,200 words of tables. Several of the rows describe risks that F2-F5 remove.
* **Rationale & Recommendation:**
  * **M7, Definitions: accept a smaller version, about +100 words.** Add a 6-row table called "Unknowns and data age":

    | Term | Meaning |
    | --- | --- |
    | unknown | the value is null and is shown as "Unknown" |
    | no image | a placeholder is shown |
    | not loaded | the answer is `catalogue_loading` |
    | `fetched_at` | when the hero was stored |
    | `stale` | older than the TTL |
    | `sweep_completed_at` | when the sweep last finished |

    Define `unknown_fields` as the list of names of the fields that are null. Point the scattered wording about data age to this table.
  * **M8, Failures: accept a smaller version, about -50 words.**
    * Split the failures into host errors (`catalogue_loading`, `invalid_argument`, `internal_error`) and sweep faults (text in the status line and on `/health`).
    * Add one column, "Injected by", and the Fault values `http_503` and `html`.
    * Give HTTP 503 exactly one row.
    * Narrow lines 26 and 300 to "every error seen in the spike".
    * Refuse the `retryable` and `retry_after` columns.
  * **M10, Risks: accept a smaller version, about +120 words.** Add a 5-bullet list, not a 5-column table:
    * prompt injection;
    * images loaded at runtime from GitHub;
    * the same-full-name heuristic;
    * SQLite in a synced folder;
    * fixtures drifting from the live API.

    Refuse rows for: two writers, the DLL lock, unverified letters, growth of `api_calls`, and line 244.
  * **M11, Alternatives: accept a smaller version, about -450 words.**
    * Keep 5 rows: MCP placement, rolling window, no resilience handler, no EF, no seeding.
    * Link to the brief's Key Decisions and "Alternatives Weighed".
    * Refuse the 5 added rows.

### F7. Accept S7 M9: the token can leak through the request URI, and the fix is small - Severity: Major
* **Reviewer Lens:** `egm-zoom-out`
* **Affected Scope:** Lines 43 and 262; finding S7 M9.
* **Discrepancy Description:**
  * The sentinel test never reaches the code path that adds the token.
  * The Token handler changes `RequestUri` in place, so the token can escape back up the handler chain.
* **Rationale & Recommendation:**
  * **Fix:** add two sentences:
    * The Token handler restores the relative URI in a `finally` block.
    * The sentinel test runs over a stub primary handler that throws, times out, and returns HTML and HTTP 503. It reuses the Fault values from F6.
  * **Cost:** about +35 words and about +10 minutes.
  * F2 halves the exposed surface, because MCP no longer holds a token.

### F8. Shrink S7 M5, the same-person heuristic, to a wording change - Severity: Major
* **Reviewer Lens:** `egm-zoom-out`
* **Affected Scope:** Lines 49, 175, 225, 241 and 278.
* **Rationale & Recommendation:**
  * **Fix:**
    * Show the link as a fact, not a claim: "Same full name as Giant-Man #282 ...".
    * The squad still leaves out records with the same full name and lists them as `left_out_same_person`. This also covers S6 #7.
    * Reword the X-DUP goal to match.
    * Add one Risks bullet (F6).
  * **Refuse:** the allowlist, the denylist and the fixture-group test.
  * **Cost:** about 0 net words.

### F9. The 2,500-word budget can only be met by compacting the doc and splitting it - Severity: Major (rules on S5 M2 and S5 M4)
* **Reviewer Lens:** `egm-zoom-out`
* **Affected Scope:** The whole document.
* **Rationale & Recommendation:**
  * **S5 M2: accept in full.** Add an "Implementation appendix (derived; the body wins)" in the same file.
  * **S5 M4: accept a smaller version:**
    * add a Step/CUJ/floor-or-extra column to the Goals table, instead of a new traceability table;
    * fold the E2E table into a CUJ column;
    * replace the Files table with the project layout plus the pinned-packages line.
  * **Move into the appendix:**
    * the DDL;
    * the reservation SQL;
    * the Mapping, MCP contract and config tables;
    * the step list.
  * **Result:** the cuts alone bring the doc to about 4,100 words. With the appendix split out, the body is about 2,400-2,600 words.

### F10. Use `instr()` for search and keep MCP out of schema setup - Severity: Nit (rules on S7 N1, S7 N4)
* **Reviewer Lens:** `egm-zoom-out`
* **Affected Scope:** Line 180.
* **Rationale & Recommendation:**
  * Search with `instr(name_norm, @q) > 0`, so wildcards no longer need escaping.
  * Define `name_norm` once: lower-cased with non-alphanumeric characters stripped.
  * Put `busy_timeout` in the connection string and drop the `BEGIN IMMEDIATE` claim, because the reservation is a single autocommit statement.
  * Under F2, the version-skew case disappears, because MCP never initializes the schema.

## Ruling Ledger (every fix proposed in Stages 5-7)

**Stage 5**

| Finding | Ruling | Note |
| --- | --- | --- |
| B1 | Accept a smaller version (F3) | Refuse the capped re-fetch |
| B2 | Accept Option 1 (F4) | Refuse Option 2 |
| M1 | Accept, extended to its "Further" option (F2) | |
| M2 | Accept, with the appendix (F9) | |
| M3 | Accept | `open=`, the image cache and snapshot paging become one line each, planned for NEXT.md. Drop `added_at` and the INSERT OR REPLACE rule. About -180 words |
| M4 | Accept a smaller version (F9) | Goals column, not a new table |
| M5 | Accept recording the 8 live letter searches before the clock starts | Refuse the pre-built absent-ids fixture and the per-minute skip. Add a README line about using a separate database path |
| M6, M7 | Accept a smaller version (F5) | |
| M8 | Accept | `.mcp.json` points at a published copy |
| N1 | Accept | Delete line 244, `Task.Yield` and the lambda. About -80 words |
| N2 | Accept a smaller version | Describe `units` once |
| N3 | Accept | |
| N4 | Accept | Re-mapping and `mapper_version` go to NEXT.md; `raw_json` stays. This reverses a mechanism the author adopted, so flag it |
| N5 | Accept | One clause |

**Stage 6**

| Finding | Ruling | Note |
| --- | --- | --- |
| #1 | Accept a smaller version | One line of measured catalogue facts once the M5 recording exists. Covers #9 too |
| #2 | Settled by F2 | |
| #3 | Settled by F3 | |
| #4 | Accept a smaller version | One sentence defining floor, extras, stop and cut order |
| #5 | Accept | One sentence, merged with S7 M12 |
| #6 | Refuse | Snapshot paging goes to NEXT.md |
| #7 | Accept (F8) | |
| #8 | Accept | Rename the `warmer` caller to `sweep` |
| #10 | Accept | One clause |
| #11 | Settled | Links in F6, plus an Approver line in the header |
| #12 | Settled by F4 | |
| #13 | Mostly settled | Clause-sized edits only |

**Stage 7**

| Finding | Ruling | Note |
| --- | --- | --- |
| B1 | Accept (F3) | |
| M1 | Refuse as proposed | Settled by F2 |
| M2 | Refuse | Settled by F2 |
| M3 | Accept a smaller version (F5) | |
| M4 | Refuse (F4) | |
| M5 | Accept a smaller version (F8) | |
| M6 | Settled by F2 | Delete line 201 |
| M7, M8, M10, M11 | Accept smaller versions (F6) | |
| M9 | Accept (F7) | |
| M12 | Accept one sentence | Whether browser image loads count against the API budget. The author has to state how they read the requirements brief. Refuse the `image.url` row |
| M13 | Accept a smaller version | Three bullets: `min` is inclusive; default `order`; `catalogue_loading` and `excluded_unknown` |
| M14 | Accept a smaller version | Rewrite R1.1 and R1.3 |
| M15 | Accept by deletion | "No page scripts except the image `onerror` attribute" |
| M16 | Accept a smaller version | One sentence |
| M17 | Refuse the new H3 | Rename the section to "API client, token and configuration" and add one bullet |
| N1, N4 | Accept smaller versions (F10) | |
| N2, N6, N9-N12, N14-N20, N23 | Accept | |
| N3 | Settled by F2 | |
| N5, N8 | Accept | One clause each |
| N7 | Accept the wording | Refuse the test |
| N13 | Settled by M11 | |
| N21 | Settled by F3 | |
| N22 | Accept | Image host in the diagram |

## Net Recommendation: the minimum change set, in order

| # | Change | Words | Build time |
| --- | --- | --- | --- |
| 1 | Make both hosts read-only (F2). Needs the author to sign off | about -500 | -30 to -40 min |
| 2 | Change the sweep trigger, refresh with letters only, drop `cycle_started_at`, add the restart-resume property (F3). Clears S5 B1 and S7 B1 | about 0 | +5 min |
| 3 | Record the tier decision: `standard`, three named safety tests, the rest to NEXT.md; delete lines 316 and 353 (F4). Clears S5 B2 and makes "Open Questions: None" true | about -350 | -60 to -80 min |
| 4 | Before the clock starts: record the 8 letter searches as fixtures, add the catalogue-facts line, point `.mcp.json` at a published copy | about +75 | 0 on the clock |
| 5 | Sweep pacing, doubling `paused_until`, `absent_ids.kind` (F5) | about +70 | +15 min |
| 6 | Restore the token URI, add the stub-handler sentinel test and the `http_503`/`html` faults (F7, F6/M8) | about +50 | +10 min |
| 7 | Contract minimum: unknowns-and-age table, stat-filter bullets, same-full-name wording, related-docs/akabab/image-budget sentences, API client bullet | about +300 | +5 min |
| 8 | Risks list, 5 bullets | about +120 | 0 |
| 9 | Compaction (Alternatives, Files, E2E, traceability, extras, re-mapping, weeds) | about -1,900 | -15 min |
| 10 | Move the DDL, SQL, tables and step list into the implementation appendix | 0 net; body about 2,500 | 0 |
| 11 | Remaining nits, edited in place | about +60 | 0 |

**Net effect:**
* **Words:** about -2,000. The doc goes from about 6,000-6,500 words to about 4,100-4,500, with the body at about 2,400-2,600. Applying Stages 6 and 7 as written would instead reach about 9,000+.
* **Build time:** about -70 to -100 minutes against the doc as written. That absorbs the overrun line 353 admits and keeps the 25-minute extras block. Applying Stages 6 and 7 as written would add about +150 minutes.

**Fallback if the author refuses step 1 and keeps two writers:**
* Three Stage 7 findings then stay genuine and must be accepted in a smaller form:
  * **S7 M1:** "missing" stays in each process's memory. At startup, a process that has a token clears "denied" with one probe paid from its own share of the budget.
  * **S7 M2:** an id that is not cached costs one `/id` call from the caller's share. Ids refused partway through a list go to `deferred`.
  * **S7 M6:** `stale` keeps its TTL meaning, plus an optional `notice`.
* Steps 3-11 still apply, but the tier cut can no longer drop the reservation race test.
* Compared with step 1, this costs about +700 words net and about +60 to +70 minutes.

## Decisions the author must make

1. **Step 1 (F2), read-only hosts.** It reverses lines 296 and 298 and the "Budget split" bullet in the brief.
2. **Step 3 (F4), tiers.** It reverses "The tiers are not lowered here" (line 353).
3. **S5 N4, re-mapping.** It removes a mechanism the author adopted.
4. **S7 M12, image loads.** The author must say how they read the requirements brief: do browser image loads count against the API budget?

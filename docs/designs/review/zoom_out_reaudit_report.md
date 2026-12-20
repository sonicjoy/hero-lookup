# Goldfish Review Report: Stage 5 re-audit (Initial Zoom Out, second and final pass)

**Target:** `docs/designs/hero-lookup.md` (lines 1–537, full file, as rewritten after the first round). The target was not edited.

**Context given to reviewers:** concepts_brief.md, spike/akabab-findings.md, spike/spike-output/SPIKE.md, review/consolidated_review_report.md. D1–D4 are taken as decided.

## Reviewer Status

| Reviewer | Status |
| --- | --- |
| `egm-zoom-out` | completed |
| `egm-inventive-catalyst` | completed |

## Verdict on the first round's blockers

- **S5 B2 (the open tier decision, and tier cost against the schedule): cleared.**
  - D2 is recorded at lines 287–292.
  - Every step has a time window, and the cut triggers are at lines 277–281.
  - Open Questions really is empty.
  - Floor overruns have about 55 minutes of give: 25 minutes of extras plus 30 minutes from review rounds 2 and 3.
- **S5 B1 (the sweep trigger): the trigger itself is cleared, but the cycle can still stall.** The new trigger at line 123 stops the runaway refresh and lets an interrupted cold start resume. But the rewrite deleted `cycle_started_at` and nothing took over its job as the boundary of a cycle. So a cycle can still never finish, by a different route (B1 below). Both reviewers found this on their own.

**Counts after deduplication:** 1 Blocker, 6 Major, 7 Nit.

## Prioritized Findings (Blockers -> Major -> Nits)

### B1. A cycle can still stall for good: no boundary for retries within a cycle - Severity: Blocker
* **Reviewer Lens:** `egm-zoom-out`, `egm-inventive-catalyst` (both)
* **Affected Scope:** lines 123–137, 141, 449; step 6 at lines 347–357
* **Discrepancy Description:** four routes lead to a cycle that never reaches step 3 (Finish):
  1. **Failed ids are retried within the same cycle.** Gap-fill (line 128) picks ids "in neither `heroes` nor `absent_ids` with kind `invalid`". A `failed` row doesn't match that, so the same id is picked again as soon as the pause ends. "The next cycle retries it" is false. An id that fails every time (always times out, always returns HTML or bad JSON) blocks step 2 for good.
  2. **Records the mapper skips are lost.** Line 141 says "a bad hero is skipped and logged". If an `/id` call succeeds but the mapper skips the hero, the result isn't a failure under line 136. Nothing is written to `absent_ids` and no pause is set, so the id is called again every 10 s. That spends the whole 500-a-day budget, every day.
  3. **A failing letter is never marked done.** A letter search that fails every time is never added to `letters_done` (line 127), so step 1 never ends. `/search/-` hasn't been recorded live yet.
  4. **No state marks where a refresh is.** "A cycle runs from clearing `letters_done`" (lines 124 and 131) doesn't say when the clearing happens. Two states look the same: a refresh that is due, and a refresh in its gap-fill phase. In both, all 8 letters are done and `sweep_completed_at` is stale. A step function (`RunOnceAsync`, line 349) that reads this as "start a refresh" clears the letters again on every call while any failed id remains. That repeats the 8 searches forever and breaks property 355.
* **Rationale & Recommendation:** this is the floor's core loop. Building lines 127–131 exactly as written produces the stall, and none of step 6's properties catch it, because the fake API has no id or letter that always fails. In every route the product stays at "Catalogue loading" for good and keeps spending the budget. That is the failure first-round B1 described. The fix needs no new state (about +60 words):
  - **Finish** clears `letters_done` in the same transaction that sets `catalogue_complete = 1` and `sweep_completed_at`. An empty `letters_done` then means step 1 and a full one means step 2, and a cycle resumes from whatever is stored.
  - **Gap-fill** calls `/id` for ids in neither table, plus `failed` ids whose `checked_at` is before `coalesce(sweep_completed_at, 0)`. A failed id is then tried at most once per cycle.
  - **Any `/id` result that doesn't store a hero** writes an `absent_ids` row: `invalid`, or `failed` (this includes a record the mapper skipped).
  - **A failing letter** is added to `letters_done` once `pause_ms` has reached its 30-minute cap; gap-fill picks up its heroes. If you'd rather keep it simpler, add a failed letter at once, as zoom-out proposes.
    - Trade-off: giving up `a` costs about 480 `/id` calls once, roughly 80 minutes and 95% of one day's budget.
  - **Step 6 gets one more property:** "against a fake API where some ids and some letters always fail, every cycle reaches Finish, and no id or letter is called twice in a cycle."

### M1. CUJ 3's E2E test can't pass as written - Severity: Major
* **Reviewer Lens:** `egm-zoom-out`, `egm-inventive-catalyst`
* **Affected Scope:** lines 90, 134, 173, 356, 417, 425
* **Discrepancy Description:** three problems in the CUJ 3 test:
  - It seeds a complete, fresh catalogue (line 425). Property 356 says a complete, fresh catalogue makes zero calls, so the sweep never reserves, never gets a refusal, and never shows "Updates paused until".
  - Line 417 says tests that seed set `Sweep:Enabled=false`, but line 425 runs CUJ 3 "with the sweep on". The two contradict each other.
  - Line 134 says a budget refusal only waits, while line 173 says refusals are written to `kv`. The two lines disagree on whether a refusal leaves any state.
* **Rationale & Recommendation:** as written, this floor test stays red, or an implementer invents an unstated rule to make it pass. Pick one:
  - **(a) The smallest change:** CUJ 3 seeds `sweep_completed_at` older than `Sweep:Ttl`, and line 417 gets an exception for it. Line 134 becomes "a refusal sets `paused_until = retry_after`, without doubling".
  - **(b) The inventive-catalyst option, which also fixes a status that never expires:** one `CatalogueStatus` reader in Core works out `updates` when it is read:
    - `denied` if the denied flag is set;
    - otherwise `paused` if the later of `paused_until` and the budget's retry-after, read from `api_calls`, is after now;
    - otherwise `ok`.

    Drop the stored `updates` key. CUJ 3 then passes with the sweep off, which keeps line 417 true. MCP reads `api_calls` read-only, so D1 holds. This also stops MCP from showing "paused" with a time already in the past after Web exits.

### M2. Nothing clears `denied` on restart, so a fixed token may never restart the sweep - Severity: Major
* **Reviewer Lens:** `egm-inventive-catalyst`
* **Affected Scope:** lines 137, 349, 451
* **Discrepancy Description:** line 137 stops the sweep "until restart", but `denied` is stored in `kv`, and nothing says Web clears it at startup. A sweep that reads its state from the file (which S3's restart-resume needs) sees `denied` after the restart and stops again.
* **Rationale & Recommendation:** in this case the user fixes the token and restarts, and the catalogue still never updates: the same class of failure as B1. Add one sentence: "Web clears the denied flag at startup; MCP shows the last state Web wrote." Also say that `CatalogueSweep` keeps no state in memory and reads every decision from the file. S3 then follows from step 6's main property and costs almost nothing to write.

### M3. Step 1 is overloaded and depends on code from later steps - Severity: Major
* **Reviewer Lens:** `egm-zoom-out`
* **Affected Scope:** lines 300–310, 406–419
* **Discrepancy Description:** step 1 has 15 minutes for:
  - the solution, 3 projects and 4 test projects;
  - the package pins and path validation;
  - the connection factory and `SchemaInitializer` with its WAL retry;
  - the whole E2E harness;
  - a smoke test, a property test, and the README and NEXT.md skeletons.

  The harness's seeding helper also writes through `SqliteHeroRepository` (step 5), and its MCP launcher needs `Heroes.Mcp` (step 8).
* **Rationale & Recommendation:** an overrun in step 1 pushes every later window back, and no cut trigger fires before 3:00. Build the harness as it is first needed:
  - **Step 1:** the `WebApplicationFactory` half and the smoke test.
  - **Step 7:** the seeding helper, written with CUJ 1.
  - **Step 8:** the MCP launcher, with its `ProjectReference` and `AssemblyMetadata`.

  This matches Rule B (line 296). Optionally, merge `Heroes.Web.Tests` and `Heroes.Mcp.Tests` into one project.

### M4. CUJ 4b is the only test that runs both hosts, and seeding makes that unnecessary - Severity: Major
* **Reviewer Lens:** `egm-inventive-catalyst`
* **Affected Scope:** lines 408, 418, 427
* **Discrepancy Description:** "The 4a database" means 4b must boot Web with a fault injected, wait for `denied`, and only then launch MCP. It is the only E2E test with two processes, and it is the only reason for the two-clocks rule at line 418.
* **Rationale & Recommendation:** 4b seeds the catalogue plus the denied flag through `KvStore`, with the sweep off, and then launches MCP. Delete the first sentence of line 418 and "Both hosts in that test share the file" from line 408. That saves build and debugging time in step 8. Two processes sharing the WAL file is still exercised by the live smoke run (line 533) and the Claude Code session (line 532).

### M5. `catalogue_complete` and `max_known_id` copy values the database already holds - Severity: Major
* **Reviewer Lens:** `egm-inventive-catalyst`
* **Affected Scope:** lines 123, 128–131, 451–452, 484, 503
* **Discrepancy Description:**
  - `catalogue_complete = 1` always equals `sweep_completed_at IS NOT NULL`: Finish sets both, a refresh keeps both, and `--reset-cache` clears both.
  - `max_known_id` lives in three places: a `kv` key, the setting `Catalogue:MaxKnownId`, and the definition at line 128.
* **Rationale & Recommendation:** stored copies can disagree after a crash between two writes or a partial reset. They also cost words: line 131's "stays 1" explanation exists only because of the copy. Work both values out when they are read:
  - complete := `sweep_completed_at IS NOT NULL`;
  - `max_known_id` := `max(732, MAX(id) FROM heroes)`, with 732 as a Core constant.

  Then drop both keys and the setting. The trigger becomes "run while `sweep_completed_at` is null or older than `Sweep:Ttl`". This fits well with the B1 fix. It is optional if the author prefers explicit flags, but then line 131 must stay.

### M6. The body is still about 900 words over its budget; about 550 can go without losing a decision or a contract - Severity: Major
* **Reviewer Lens:** `egm-zoom-out`, `egm-inventive-catalyst` (their cut lists are merged here)
* **Affected Scope:** lines 1–256
* **Discrepancy Description:** the body is about 3,400 words against a budget of about 2,500. Most of the excess repeats the Reference section or the plan, which line 259 already lets the body point to.
* **Rationale & Recommendation:** the first round rated size a blocker because defects hide in bulk, and B1 is one that did. Cuts, with estimated savings (±20%):

| # | Lines | Cut | Saves (words) |
| --- | --- | --- | --- |
| 1 | 12–18, 31 | Line 31 repeats line 18; cut it to "an agent repeats what it is given, so a wrong value travels further". Merge the Overview's project list with the diagram (99–111) | ~60 |
| 2 | 33–37 | Catalogue facts become one line: expected first load, measured from the pre-clock recording. The recording is already at lines 263 and 524 | ~50 |
| 3 | 39 | akabab in one sentence: images only, because the API's image URLs are blocked by Cloudflare; not in the API budget (D4) | ~35 |
| 4 | 43–49 | ID prefixes and the test-naming rule become one line; the naming rule moves to Rule A | ~25 |
| 5 | 73, 75 | Drop these two Non-Goals; they repeat line 18, line 152 and Alternatives rows 250 and 255 | ~40 |
| 6 | 111 | Drop the first sentence (it repeats lines 15–16) | ~20 |
| 7 | 123, 129–131 | After B1 and M5, the trigger is one clause and the "stays 1" explanation goes (net of B1's +60) | ~35 |
| 8 | 141–147 | Mapping: keep "never throws", the publisher rule and `full_name_key` with its example; the rest points to Reference (464–473) | ~65 |
| 9 | 152 | Drop "No API call" (it repeats line 18) | ~8 |
| 10 | 171–179 | Host errors in one sentence, with the three codes inline or moved to the MCP contract | ~30 |
| 11 | 191–200 | Move the template command, `blazor.web.js`, `@rendermode` and `--reset-cache` to step 7 and CLAUDE.md; drop the Ra's al Ghul slug history | ~45 |
| 12 | 202–210 | Token source and `Mode`/`Fault` repeat the Configuration table (500–502); keep the innermost handler, the `finally` restore, removed loggers and the log line | ~50 |
| 13 | 212–223 | Squad in two sentences (the pool and score, the same-full-name rule, one reason each); the greedy steps go to step 9 | ~90 |
| 14 | 225–234 | Drop the `IHeroApiClient` ("Unchanged") and `TimeProvider` (a test seam) rows | ~18 |
| 15 | 246–255 | Drop the Alternatives intro and one row (EF Core, or akabab seeding) to reach the 5 rows A5 set | ~25 |

  - **Result:** about 550–600 words cut, which leaves the body at about 2,850.
  - **Why the rest is justified:** what remains is the contract tables (Goals with measures, the CUJs, Unknowns and data age) that A5 and A8 deliberately kept in the body.
  - **To reach 2,500:** move the age wording (line 167) and the MCP description bullets (184–187), about −60 words, and trim the Goals "Measured by" cells. That moves contracts into the plan. **The author decides: accept about 2,850, or approve that move.**
  - **Outside the body:** the E2E table repeats the CUJ "Then" text, and the package list in the Files table could shrink. Together with N6 and M4, that saves about 350 more words. The whole document would still be about 5,500 words, against the first round's estimate of 4,100–4,500.

### N1. `api_calls.caller` is unused after D1 - Severity: Nit
* **Reviewer Lens:** `egm-zoom-out`, `egm-inventive-catalyst`
* **Affected Scope:** line 445
* **Discrepancy Description:** the sweep is the only caller (line 119), and nothing reads the column.
* **Rationale & Recommendation:** drop it. Keep `units`, which the author kept on purpose (line 76). `user_version` handles adding it back later.

### N2. The tier list repeats the skill - Severity: Nit
* **Reviewer Lens:** `egm-zoom-out`
* **Affected Scope:** line 285
* **Discrepancy Description:** line 285 spells out all five tiers, but only `basic` and `standard` are used.
* **Rationale & Recommendation:** replace it with "standard = examples, error cases and boundaries, plus property tests (dev-flow test-rigor)". Saves about 30 words.

### N3. `order?` is not needed - Severity: Nit
* **Reviewer Lens:** `egm-zoom-out`
* **Affected Scope:** line 479
* **Discrepancy Description:** `search_heroes` takes `order?` as well as `sort_by?`, but CUJ 6 needs only the default sort (stat, descending).
* **Rationale & Recommendation:** drop `order?`, and put it on NEXT.md if wanted.

### N4. A miss on a failed id reads as "No hero matches" - Severity: Nit
* **Reviewer Lens:** `egm-zoom-out`
* **Affected Scope:** line 493
* **Discrepancy Description:** once ids have failed, a miss can be a hero that exists but couldn't be loaded.
* **Rationale & Recommendation:** when `failed_ids > 0`, append the failed-ids clause to the not-found text.

### N5. Steps 5 and 6 are timed the wrong way round - Severity: Nit
* **Reviewer Lens:** `egm-zoom-out`
* **Affected Scope:** lines 329, 338, 347
* **Discrepancy Description:** step 5 has 10 minutes for the repository, `HeroService` and 3 properties. Step 6, the riskiest state machine (and larger after B1's property), has 15.
* **Rationale & Recommendation:** move 5 minutes from step 4 to step 6, or say outright that review round 1 is step 6's buffer.

### N6. Fixture routing has branches that can't run, and one that hides bugs - Severity: Nit
* **Reviewer Lens:** `egm-inventive-catalyst`
* **Affected Scope:** lines 507–510
* **Discrepancy Description:**
  - "Any other query" can't happen: lookups never call the API, and the sweep searches only the 8 letters.
  - The special files for `/1` and `/69` repeat what `/{id}` already serves.
  - Answering an unmatched path with `bad_token` turns a routing bug into `denied`, which stops the sweep and hides the bug.
* **Rationale & Recommendation:** use three rules:
  - the 8 letters return their files;
  - `/{id}` returns the record or the invalid-id body;
  - anything else throws.

  Saves about 40 words and 5–10 build minutes.

### N7. One step 5 property is already guaranteed by how the code is built - Severity: Nit
* **Reviewer Lens:** `egm-inventive-catalyst`
* **Affected Scope:** lines 56, 344
* **Discrepancy Description:** under D1, `HeroService` has no budget or API client, so "no lookup ever reserves a request" can't fail.
* **Rationale & Recommendation:** state "`HeroService` depends only on `IHeroRepository`" and drop the property. CUJ 1's check that the `api_calls` count is unchanged keeps the end-to-end proof. Saves about 5 minutes.

## No new over-engineering found

Both reviewers found D1–D4 applied consistently:
- MCP has no token, budget or schema writes (line 111).
- Images are outside the API budget (line 39).
- Re-mapping is on NEXT.md (lines 116 and 401).
- Stryker is optional (line 292).

Apart from M3–M5 and the nits, the rewrite adds no new scope.

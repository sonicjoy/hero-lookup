# Goldfish Review Report

**Target:** `docs/designs/hero-lookup.md` (lines 1–405)
**Stage:** EGM Stage 5, Initial Zoom Out. Mode: REVIEW.
**Context given to reviewers:** `concepts_brief.md`, `spike/akabab-findings.md`, `spike/spike-output/SPIKE.md`. This is a 4-hour time-boxed build. It is greenfield, and the doc runs to about 6,000 words against a design-review budget of about 2,500.

## Reviewer Status

| Reviewer | Status |
| --- | --- |
| `egm-zoom-out` | completed |
| `egm-inventive-catalyst` | completed |

**Severity counts (after deduplication):** Blocker 2, Major 8, Nit 5.

Notes on triage:
- The inventive-catalyst persona may only assign Major or Nit in REVIEW mode. It recommended treating its F1 (the sweep trigger) as blocking. The synthesizer checked lines 154–161 and raised it to Blocker.
- Both reviewers raised the tiers-vs-schedule conflict, the two-writer MCP path, the doc length and the fixtures-mode cold start. Each of these is merged into one finding below.
- The synthesizer checked the line references for each Blocker against the target.

---

## Prioritized Findings (Blockers -> Major -> Nits)

### B1. Sweep trigger can loop forever, and a crash during cold start never resumes - Severity: Blocker
* **Reviewer Lens:** `egm-inventive-catalyst` (raised from advisory Major)
* **Affected Scope:** Technical Plan > Catalogue sweep, lines 154–161; step 6 model test
* **Discrepancy Description:** Line 154 decides whether the sweep runs from row state: the heroes table is empty, or the oldest `fetched_at` is past the 7-day time-to-live. Two other rules conflict with this:
  - Line 161: a hero missing from a refresh keeps its old `fetched_at`.
  - Line 158: gap-fill only calls `/id` for ids that are not in `heroes`.

  This causes two failures:
  - **Runaway refresh.** No later cycle can refresh a hero that none of the 8 letter searches return, or one removed upstream. After 7 days the oldest `fetched_at` stays stale for good, so the trigger stays true. The warmer then runs cycles back to back and spends its 400-a-day share every day, and the catalogue gets no fresher.
  - **No resume.** If the process crashes partway through a cold start, the table is not empty and every row is fresh. The trigger is false, so `catalogue_complete` is never set. This contradicts "a restart resumes from `letters_done`" (line 161) and CUJ 2.
* **Why it matters:** this is a correctness defect in the floor's core loop. It either burns the real budget the design exists to protect, or leaves the product stuck on "catalogue loading". Step 6's property ("eventually stored, no letter repeated") would not catch either failure.
* **Rationale & Recommendation:**
  - Trigger on cycle state: run when `catalogue_complete != 1`, or when `sweep_completed_at` is older than the time-to-live.
  - Add a step that re-fetches by `/id` any hero whose `fetched_at` is older than `cycle_started_at`, capped at N per cycle. Heroes still missing stay, with their age shown, which the existing honesty rule covers.
  - Add "sweep is idle once complete and fresh" and "a crash mid-cycle resumes to completion" to step 6's properties.

### B2. "Open Questions: None" while the test tiers don't fit the schedule - Severity: Blocker
* **Reviewer Lens:** `egm-zoom-out`, `egm-inventive-catalyst`
* **Affected Scope:** Open Questions, line 66; line 353 ("The tiers cost more than the schedule holds"); steps 2–6 and 8
* **Discrepancy Description:** Line 353 admits that the high and critical tiers do not fit:
  - the tiers add CsCheck model and linearizability tests plus Stryker runs at 80–90% to steps 3, 4, 6 and 8;
  - those steps sit in a 75-minute Core block and a 60-minute host block;
  - the two test rules add about 20 more minutes.

  Line 353 then leaves the choice to the approver. Line 66 says nothing is open.
* **Why it matters:** the plan cannot be carried out as written. The doc names itself the binding spec (line 389), so an implementing agent will follow the tiers and overrun the 1:30 cut trigger. The brief's cut table removes extras, not tiers, so it doesn't save the floor.
* **Rationale & Recommendation:** decide this in the doc before approval and record it as a decision. The reviewers offered complementary options:
  - **Option 1 (zoom-out):** run the floor steps at `standard`. Keep:
    - a two-connection race test on the reservation;
    - FakeTimeProvider window-edge examples on the budget;
    - the sentinel-token test on the client.

    Move CsCheck linearizability, model-based sweep tests and Stryker to NEXT.md, or to one optional review-round activity.
  - **Option 2 (catalyst):**
    - Shrink the surface that needs high rigour by applying M1, which removes the cross-process concurrency.
    - Restore and pin CsCheck and Stryker before the clock starts, and do a dry Stryker run then.
    - Run Stryker in the background during the next step, so it never gates a step, and triage the survivors in the review rounds.
  - If the tiers stay, name which floor items move behind them.

### M1. The two-writer architecture drives most of the complexity, and the reason for keeping it is already given up - Severity: Major
* **Reviewer Lens:** `egm-zoom-out`, `egm-inventive-catalyst`
* **Affected Scope:** Architecture, line 96; Request budget, lines 127–150; Alternatives, line 298; CUJs 3, 4 and 8; steps 1, 3, 4 and 8
* **Discrepancy Description:** Web and MCP may both call the API on a miss. That one choice brings in:
  - the cross-process atomic reservation, with four subqueries and `LIKE @callerGroup` caps;
  - the caller allocation table and the `mcp:*` caps;
  - `auth_state` and `paused_until` shared through `kv`, with a two-client model test;
  - a token in a second process, which doubles the R1.6 surface;
  - the 1–8 concurrent-initializer property test;
  - most of step 3's `critical` tier;
  - the MCP half of CUJ 4.

  Line 298 defers "MCP only reads the cache" because MCP would depend on Web running. It already does: only Web runs the sweep, and CUJ 8 tells the agent to "start the web app once". Once the catalogue is complete a miss costs nothing, so the MCP live path only serves the first few minutes of a live cold start. The brief's Ideal Final Result says "Both hosts only read that store" (concepts_brief.md line 153).
* **Why it matters:** a large share of the 75-minute Core block, and most of B2's test cost, pays for a window a few minutes long.
* **Rationale & Recommendation:**
  - **Minimum:** the MCP host is read-only. It holds no token and never reserves budget. `api_calls` stays, because the budget must survive restarts, but it becomes a single-process check.
  - **Optional:** an MCP miss before completion writes the query to a `wanted` table, the sweep serves wanted queries first, and the MCP answers `catalogue_loading` with progress.
  - **Further:** Web doesn't fetch on a miss either. A miss before completion answers "catalogue loading: N of 732 checked". This also removes the negative cache and the caller caps.
  - Rewrite line 298 to match, and keep two-writer as the named production swap. A single cheap race test can stay, to show the limit holds.

### M2. Length is about 2.4 times the budget, and about 2,000 words can go without loss - Severity: Major
* **Reviewer Lens:** `egm-zoom-out`, `egm-inventive-catalyst`
* **Affected Scope:** whole doc, especially:
  - Alternatives, lines 291–310;
  - tier definitions, lines 316–326;
  - E2E test-name table, lines 359–368;
  - Files table, lines 370–392.
* **Discrepancy Description:** Some of the length is justified. The brief requires the doc to carry:
  - the DDL and the reservation SQL;
  - the allocation table;
  - the failure taxonomy and the MCP contracts;
  - the journeys and the seams;
  - the pinned packages.

  The Mapping, Failures and MCP contract tables are load-bearing. Other sections repeat other material or can be derived:
  - The Alternatives table (about 650 words) largely repeats the brief's "Alternatives Weighed", brief lines 177–201.
  - The Files table (about 450 words) can be derived from the Technical Plan.
  - The E2E test-name table (about 400 words) is too detailed for a design doc.
  - The tier definitions restate the test-rigor skill.
* **Why it matters:** the doc is hard to review, and defects like B1 hide in the bulk.
* **Rationale & Recommendation:**
  - Keep only the 4–5 Alternatives rows that bear on the architecture and link the brief for the rest. Those rows are MCP placement, rolling window, no resilience handler, no EF and no seeding.
  - Cut the Files table or reduce it to the project layout.
  - Fold "written in step" into a column of the CUJ table.
  - Point to the test-rigor skill instead of restating the tiers.

  The expected result is about 3,800–4,200 words, less after M1. To get near 2,500 words, move the contract material and per-step test detail into a marked "Implementation appendix (derived; the body wins)" in the same file. Keep it in one file to avoid the brief's two-sources-of-truth risk.

### M3. Extras the brief expects to cut still shape the floor - Severity: Major
* **Reviewer Lens:** `egm-zoom-out`, `egm-inventive-catalyst`
* **Affected Scope:** lines 109, 123, 246–249, 332, 347–349, 389
* **Discrepancy Description:** The brief says most extras go to NEXT.md and that only the stat filter and squad tool fit (concepts_brief.md line 73). Even so:
  - **Snapshot paging** is the only consumer of `added_at`. That column brings into floor work:
    - the "never `INSERT OR REPLACE`" rule;
    - the upsert-keeps-`added_at` property in step 5;
    - a CLAUDE.md rule.
  - Snapshot paging only protects paging during the few incomplete minutes of a live cold start, yet costs about 20 minutes.
  - The `open=` permalink and the image cache also get design text and a tier.
* **Why it matters:** this is speculative work inside a 75-minute block, a YAGNI violation.
* **Rationale & Recommendation:**
  - Give `open=`, the image cache and snapshot paging one line each, marked "planned for NEXT.md".
  - Drop `added_at` and its rules from the floor. The schema already allows additive changes (line 100).
  - Optionally, hide the list until the letter phase is done (about 80 s live) instead of paging snapshots.
  - Keep the stat filter and squad tool as the extras.

### M4. The traceability table is referenced but missing - Severity: Major
* **Reviewer Lens:** `egm-zoom-out`
* **Affected Scope:** line 34
* **Discrepancy Description:** Line 34 says tests and "the traceability table" refer to goal IDs. There is no such table. The brief requires one, giving requirement ID, section, test, and floor or cut (concepts_brief.md line 255).
* **Why it matters:** at the 4-hour stop, nothing in the doc shows which requirements are floor, which are met, and which moved to NEXT.md.
* **Rationale & Recommendation:** add one compact table (ID, step, test or CUJ, floor or extra) in place of the Files and E2E tables from M2. This saves words overall.

### M5. Fixtures mode simulates a 40-minute cold start and may pollute the real budget ledger - Severity: Major
* **Reviewer Lens:** `egm-zoom-out`, `egm-inventive-catalyst`
* **Affected Scope:** line 257 (fixtures is the development default); line 357 ("roughly 40 minutes of real time"); line 96; line 156
* **Discrepancy Description:**
  - **Slow cold start.** The fixtures hold only `/search/a` plus a few calls, so gap-fill marks about 250 ids absent at 6 a minute. The E2E tests advance a fake clock. Manual runs can't, so every fresh database shows "catalogue loading" for about 40 minutes. That covers review rounds and manual checks of CUJs 1, 5, 6 and 7.
  - **Ledger pollution.** The doc doesn't give fixtures their own database path, and `--reset-cache` never clears `api_calls`. Fixture reservations can therefore use up a rolling day of the warmer's live share.
  - **Unknown live cost.** The real cost of the first live cycle is unmeasured ("can cost more than 10–20").
* **Why it matters:** in fixtures mode the limit protects nothing and blocks manual verification throughout the build.
* **Rationale & Recommendation:**
  - Before the clock, spend 8 live requests to record the 8 letter searches as fixtures. Fixtures mode then finishes in seconds and matches live behaviour, and this also measures how much gap-fill the live catalogue needs.
  - Alternatively, ship a pre-built absent-ids fixture, or let the fixture handler skip the per-minute cap.
  - Either require a separate database path in fixtures mode, or tag `api_calls` rows by mode and leave fixture rows out of the live sums.

### M6. An id that keeps failing forces a choice between never finishing and a false "not found" - Severity: Major
* **Reviewer Lens:** `egm-inventive-catalyst`
* **Affected Scope:** Catalogue sweep steps 3–4, lines 158–159; Mapping ("a bad hero is skipped"), line 165; Lookup rules ("a miss is an answer"), line 181
* **Discrepancy Description:** Only "invalid id" puts an id into `absent_ids`. A timeout, a bad body or an unmappable record leaves the id in neither table. The doc doesn't say whether step 4 still sets `catalogue_complete` in that case:
  - **If it does not:** the poison id is re-fetched forever.
  - **If it does:** a hero that exists is reported "not found" at zero cost. That is exactly the wrong fact the Problem section sets out to prevent.
* **Why it matters:** both outcomes break a stated goal, either budget safety or honest answers.
* **Rationale & Recommendation:**
  - Add a dead-letter table `failed_ids(id, attempts, last_kind, next_try_at)` with backoff and a cap on attempts.
  - Define complete as: every id is in `heroes`, `absent_ids`, or `failed_ids` past the cap.
  - Make a name miss answer "not found; K ids could not be loaded", shown on /health and in the MCP `catalogue` block.

### M7. Dropping the resilience handler also dropped circuit breaking, so an outage drains the budget - Severity: Major
* **Reviewer Lens:** `egm-inventive-catalyst`
* **Affected Scope:** Alternatives ("standard resilience handler"), line 300; Failures table, lines 191–199; Request budget ("every attempt counts"), line 142
* **Discrepancy Description:** Only a real 429 or 503 sets `paused_until`. Timeouts and upstream errors are counted and logged, then ignored. During an outage the sweep keeps reserving 6 a minute, each attempt with a 10 s timeout. That empties the warmer's 400-a-day share in about 67 minutes, and web and MCP misses add to it.
* **Why it matters:** the doc rightly rejects hidden retries, but the circuit breaker went with them.
* **Rationale & Recommendation:**
  - Keep a consecutive-failure counter in `kv`.
  - After 3 timeouts or upstream errors in a row, write `paused_until` with backoff of 1, 2, 4 and so on, up to 30 minutes.
  - This reuses the existing `paused_until` gate (line 144), and nothing spends budget without a reservation.
  - Test it inside step 4's `auth_state` model.

### M8. `.mcp.json` launches the built DLL, which locks the build output in the session that runs the build (Windows) - Severity: Major
* **Reviewer Lens:** `egm-inventive-catalyst`
* **Affected Scope:** step 8, line 342; Files (`.mcp.json`), line 388; Verification (MCP), line 400. Background: concepts_brief.md lines 130–133.
* **Discrepancy Description:** The brief names "a running server locks its DLLs on Windows" as a known problem. Launching the built DLL from `bin/` causes the lock. Claude Code loads the repo's `.mcp.json` at session start and keeps the server running. Every later `dotnet build -warnaserror` then fails to copy `Heroes.Core.dll` into `Heroes.Mcp/bin`, in the middle of the timed build.
* **Why it matters:** a build-breaking failure that will appear mid-build and cost debugging time.
* **Rationale & Recommendation:**
  - Point `.mcp.json` at a throwaway copy, for example a `dotnet publish -o .mcp-run/` step (gitignored) or a small launcher that copies the output to a temp folder before running it.
  - Keep E2E tests on `bin/`.
  - Say in the README that the running server lags the code until republished.

### N1. Implementation detail in Web and Config - Severity: Nit
* **Reviewer Lens:** `egm-zoom-out`, `egm-inventive-catalyst`
* **Affected Scope:** line 154 (`await Task.Yield()`); line 244 (image-loading contingency); lines 261–262 (`ConfigureHttpClientDefaults` lambda)
* **Discrepancy Description:** Line 244 is an if-then implementation plan, a delegated `toggle` listener in capture phase. It conflicts with "no page scripts" (line 230). Lines 154 and 261 are code rather than intent.
* **Rationale & Recommendation:**
  - Replace line 244 with "images in closed panels must not load until opened; verified in step 7". Optionally, check `<details>` lazy loading in a scratch page before the clock and drop the contingency.
  - State intent instead of code: "the worker never blocks startup or stops the host", and "no HttpClient logging".

### N2. The `units` column and `heroes_returned` serve a non-goal - Severity: Nit
* **Reviewer Lens:** `egm-zoom-out`
* **Affected Scope:** lines 62, 112, 143, 309
* **Discrepancy Description:** Budget-in-heroes is listed as a non-goal, yet part of its seam is built. It widens all four reservation subqueries (`SUM` instead of `COUNT`) and is described in three places.
* **Rationale & Recommendation:** drop it and add a NEXT.md line, or keep it and describe it once.

### N3. Seams with no second implementation - Severity: Nit
* **Reviewer Lens:** `egm-zoom-out`
* **Affected Scope:** lines 286–287
* **Discrepancy Description:**
  - `IHeroApiClient`'s production swap is "Unchanged", and fixtures are a handler (line 262), not a second client.
  - `IImageIndex` exists only for the image-cache extra.
* **Rationale & Recommendation:** use concrete classes until a second implementation exists. Keep `IHeroRepository` and `IRequestBudget`, which name real production swaps.

### N4. Re-mapping on startup is machinery to save about 20 requests - Severity: Nit
* **Reviewer Lens:** `egm-zoom-out`
* **Affected Scope:** lines 108, 124, 329
* **Discrepancy Description:** `mapper_version` and re-mapping from `raw_json` at startup add a startup step and a version-bump discipline. `--reset-cache` plus a re-sweep costs about 10–20 of 500 live requests.
* **Rationale & Recommendation:** keep `raw_json` for debugging, use reset-and-resweep, and list re-mapping in NEXT.md. The brief adopted this mechanism, so this is advisory.

### N5. One source of truth: a stale draft and the SPEC.md naming - Severity: Nit
* **Reviewer Lens:** `egm-zoom-out`
* **Affected Scope:** lines 389–392 (Files: "Keep"); concepts_brief.md lines 88–90 and 259
* **Discrepancy Description:**
  - The brief calls the governing design doc `SPEC.md`. This doc and CLAUDE.md use `docs/designs/hero-lookup.md`.
  - `design_draft.md` is at the repo root (the synthesizer confirmed this) and isn't listed in the Files table.
* **Rationale & Recommendation:**
  - State that this file supersedes the brief's `SPEC.md` name.
  - Mark `design_draft.md` as history or remove it, so the implementing agent can't follow it.

---

## What Passes (zoom-out lens)
- **Context.** The Overview, Problem and CUJs make the objective and its reasons clear.
- **Root problem.** The design targets the root problem: an honest cache over a slow, messy, budget-limited API, consistent with the spike facts:
  - errors come back as HTTP 200;
  - all values are strings;
  - search returns full records;
  - ids run up to 732.
- **Load-bearing tables.** The Mapping, Failures and MCP contract tables are at the right level for an implementing agent.
- **Rejected alternatives.** The alternatives turned down are well reasoned: the resilience handler, the redacting logger, the calendar day, EF Core, akabab seeding and the slug rule.
- **Reuse.** The repo has no code, so nothing exists to reuse. The platform choices are standard: Microsoft.Data.Sqlite, the official MCP SDK, FakeTimeProvider, WebApplicationFactory and `dotnet new blazor`.

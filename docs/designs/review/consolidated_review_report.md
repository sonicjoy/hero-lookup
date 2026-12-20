# Consolidated review: hero-lookup design

**Target:** [docs/designs/hero-lookup.md](../hero-lookup.md), as of 2026-12-20, unedited during the review.

**What ran:** five stages of review, each by fresh reviewers given no context from this conversation.

| Stage | Report | Blockers | Majors | Nits |
| --- | --- | --- | --- | --- |
| 5 Zoom out (scope) | [zoom_out_report.md](zoom_out_report.md) | 2 | 8 | 5 |
| 6 Comprehension (naive reader) | [comprehension_report.md](comprehension_report.md) | 0 | 7 | 6 |
| 7 Critic (design, structure, style) | [critic_report.md](critic_report.md) | 1 | 17 | 23 |
| 8 Zoom out (rules on 5–7) | [intermediate_zoom_out_report.md](intermediate_zoom_out_report.md) | 3 | 6 | 1 |
| 9 Implementation readiness | [implementation_readiness_report.md](implementation_readiness_report.md) | 3 | 24 | 22 |

**Verdict:** not ready to approve or build. Removing duplicates leaves 6 distinct blockers.
- Two are design defects: the sweep can stop for good partway through, and the tier cost doesn't fit the schedule.
- Two make the test harness unbuildable: two clocks writing one database, and fixtures mode left undefined.
- Two are about size: the doc is about 2.4× its budget, and applying every fix as proposed would take it past 9,000 words.

Most of the 100+ findings trace back to two choices: both hosts can call the API, and the plan holds high and critical tiers. Change those two and most findings disappear. Patching them one at a time makes the doc and the build longer.

## Where I, the author's agent, disagree with the reviewers

1. **Stage 6 #1 (catalogue counts) is partly a misreading.**
   - 481 is the number of heroes whose name contains "a" (`/search/a`), not the size of the live catalogue. The live catalogue has ids up to 732.
   - The live first cycle is therefore 8 letter searches plus a small gap-fill. "10–20 requests" can hold live; it has not been measured.
   - The ~250 tombstones and 40 minutes are true only in fixtures mode, because the fixtures hold only `search_a`.
   - The doc still needs one line that keeps live and fixture numbers apart, but the design contradiction the reviewer saw isn't there.
2. **Stage 8 F4 says the CsCheck race test "guards nothing" under read-only hosts.** That holds only if Web's own sweep and its request path never reserve at the same time. Under F2, the sweep is the only caller, so it does hold. If F2 is refused, the race test stays.
3. **Stage 9 B2 (two clocks)** is real under any option. F2 removes MCP's writes but not its reads: MCP still computes `stale` from its own clock. Stage 9's fix (b) is the cheaper one: don't advance the web clock in any test that also starts MCP, and seed the catalogue directly.

## Decisions only the author can make

These four came out of Stage 8. Each reverses something the author chose earlier, so none is applied without a yes.

| # | Decision | Reverses | If yes | If no |
| --- | --- | --- | --- | --- |
| D1 | **Read-only hosts (F2).** Only Web's sweep calls the API. MCP holds no token, no client and no budget, and returns `catalogue_loading` until the catalogue is complete. | Alternatives rows 296 and 298; the brief's "Budget split" decision | About −500 words and −30 to −40 min. Settles 9 findings (S7 M1, M2, M6, N3, N5, part of B1, S6 #2 and #13, half of CUJ 4) | Stage 8's fallback applies: about +700 words and +60 to +70 min, and the race test stays |
| D2 | **Every step at `standard`**, plus three named safety tests: the window edges, the sentinel token and restart-resume. Stryker and model tests move to NEXT.md. | "The tiers are not lowered here"; the high and critical tiers approved at the gate | About −350 words and −60 to −80 min. Clears S5 B2 and S9 B1, and makes "Open Questions: None" true | A cut trigger has to be written: "at 1:30, if Core is not green, drop Stryker and model tests". The plan is still 30–70 min short |
| D3 | **Re-mapping to NEXT.md** (S5 N4). Keep `raw_json`; drop `mapper_version` and re-map on startup. | A mechanism the author adopted in the brainstorm | About −60 words and −10 min | Stays; Stage 9 nit 3 moves it to step 5 |
| D4 | **Do browser image loads from akabab's GitHub count against the API budget?** (S7 M12) | Nothing yet; the doc is unclear | The doc says how the author reads the requirements brief, in one sentence | — |

Property-first and one E2E test per CUJ survive under every option. `standard` is the property tier.

**Decisions taken by the author:**
- D1: yes, read-only hosts (2026-12-20).
- D2: yes, every step at `standard` plus the three named safety tests. One optional Stryker run on the budget class goes in review round 3 if time allows; the rest moves to NEXT.md (2026-12-20).
- D3: yes, re-mapping and `mapper_version` go to NEXT.md; `raw_json` stays (2026-12-20).
- D4: browser image loads from akabab's `.backup/images` do not count against the API budget. The requirements brief's "same rate budget" applies only to akabab's REST API used as a fallback data source (2026-12-20).

## Action list, in order (after D1–D4)

Each item names the findings it closes. "Before the clock" means outside the 4 hours.

### Blockers

| # | Action | Closes |
| --- | --- | --- |
| A1 | **Sweep trigger:** run while `catalogue_complete ≠ 1`, or while `sweep_completed_at` is older than the TTL. A refresh clears `letters_done` and repeats the letter searches only; `catalogue_complete` stays 1. Delete `cycle_started_at`. Add the property: "a restart after any prefix of the run reaches complete; complete and fresh means zero calls". | S5 B1, S7 B1, S6 #3, S7 N21, S9 M5 (trigger half) |
| A2 | **Record the tier decision** (D2), then delete line 316's key or align it, and the paragraph at line 353. Give steps 2–8 time windows. | S5 B2, S9 B1, S6 #4, #12, S9 M22 (part) |
| A3 | **Define fixtures mode:** a routing table (`/search/{q}` filters the recorded records; `/{id}` returns the record or invalid-id); the handler unwraps the spike envelope's `body`; files ship as EmbeddedResource; fixtures runs set a sentinel token, which also serves R1.6. **Before the clock:** record the 8 letter searches live (8 requests on the author's token) so that fixtures match the live sweep. | S9 B3, S5 M5, S9 M21 (cold start), S6 #9 |
| A4 | **E2E harness paragraph in step 1:** one temporary database per test, shared by both hosts in that test; a seeding helper that writes a complete catalogue; a setting that turns the sweep off; never advance the web clock in tests that start MCP; launch MCP from a published path with `ContentRootPath` and environment variables; user secrets added *before* environment variables; `ClearAllPools` when cleaning up. | S9 B2, M2, M3, M4, nits 7–8 |
| A5 | **Cut to the budget:** compact the doc, and move the DDL, reservation SQL, mapping, MCP contract and config tables, and the step list into an "Implementation appendix (the body wins)". Alternatives drops to 5 rows; a Goals column replaces the traceability table; a CUJ column replaces the E2E table. | S5 M2, M4, S7 M11, S9 M24 (part), S8 F1, F9 |

### Majors

| # | Action | Closes |
| --- | --- | --- |
| A6 | **Sweep failures, one rule:** pace one call every 10 s; on failure, `paused_until` starts at 1 min and doubles to 30 min, and a success resets it; `absent_ids.kind` is `invalid` or `failed`, with failed ids retried next cycle and shown as "K ids could not be loaded". | S5 M6, M7, S7 M3 |
| A7 | **Token handler** restores the relative URI in a `finally` block; the sentinel test runs over a stub handler that throws, times out, and returns HTML and 503; it is extended in steps 7 and 8 to pages, `/health` and MCP results. | S7 M9, S9 M21 (sentinel) |
| A8 | **Contract minimum:** an "Unknowns and data age" table (6 rows); `catalogue_loading` in the lookup rules and the failure table; `left_out_same_person` in the squad output; stat-filter bullets (`min` inclusive, default order); `/health` JSON uses the same names as the MCP `catalogue` block; the exact wording for the complete status line, not-found and "n days old". | S6 #2, #7, S7 M6, M7, M13, S9 M7, M8, M17, M18 |
| A9 | **Failure table:** split into host errors and sweep faults, add an "Injected by" column and the faults `http_503` and `html`, give 503 one row only, and say "every error seen in the spike", not "every error". | S7 M8, S9 M15 (faults) |
| A10 | **Interfaces named in the steps:** `IRequestBudget.TryReserveAsync → Reserved(id) \| Refused(kind, retryAfter)`, with precedence `budget_day` over `budget_minute` and an explicit `BeginTransaction()`; `IHeroApiClient` result types; `HeroService` methods; `name_norm` defined once, with search through `instr()`. | S9 M12, M15, M16, S7 N1, N4 |
| A11 | **Schema init order** in step 1: open, set `busy_timeout`, set WAL outside a transaction with a bounded retry, then `BeginTransaction`, `user_version`, the DDL and commit. `Default Timeout=5`. A connection factory is added to the files. | S9 M11 |
| A12 | **E2E table fixes:** split CUJ 4 into 4a (step 7) and 4b (step 8); CUJ 1 asserts on the `<details>` body, not on `open=`; CUJ 3 seeds 10 `web` rows at a fixed T and expects the ceiling time; CUJ 5 asserts 198 and 188 cm and `{732, "Ironman"}`; CUJ 7 checks distinct non-null `person_key` from the database; CUJ 8 names its query. A cut CUJ's test is committed with `Skip = "cut: see NEXT.md"`. | S9 M6, M8, M9, M10, M23, nit 1 |
| A13 | **Same person:** say "Same full name as … #id" rather than claiming it is the same person, and add a Risks bullet. No allowlist. | S7 M5, S8 F8 |
| A14 | **Risks list**, 5 bullets: prompt injection through hero text; images loaded at runtime from GitHub; the same-full-name heuristic; SQLite in a synced folder; fixtures drifting from the live API. | S7 M10 |
| A15 | **Files and packages:** exact paths (csproj, `global.json`, `.slnx`, `.gitignore`, the connection factory, the template files to keep or delete, `images-lg.json` built from the listing's `^(\d+)-` prefix); every package pinned to an exact version (Test.Sdk, the xunit choice, Hosting, Http, UserSecrets, AngleSharp, ModelContextProtocol, CsCheck). | S9 M19, M20 |
| A16 | **Extras:** `open=`, the image cache and snapshot paging become one line each in NEXT.md; drop `added_at`. The stat filter goes first and the squad second, with the squad trigger moved to 2:45. | S5 M3, S6 #6, S9 M18 |
| A17 | **Fix step numbering:** label the two rules A and B, put a `### Steps` heading before step 1, and move the review-round lines out of the list. | S9 M1, nit 9 |
| A18 | **Smaller statements:** define akabab once (one sentence, merged with D4); "the brief" vs the requirements brief, and which wins; who approves (an Approver line); goal-ID prefixes; rename caller `warmer` to `sweep`; "no page scripts except the image `onerror`"; R1.1 and R1.3 measures that can fail. | S6 #5, #8, #10, #11, S7 M14, M15, M16, M17 |

### Nits

About 45 nits from Stages 5–9 are applied in place, with wording only (Stage 8's ledger lists them, and Stage 9 nits 2–22). None changes a decision.

## What I'd refuse

- **Applying the Stage 6 and 7 fixes item by item.** This is Stage 8 F1: it adds about 150 build minutes.
- **The capped `/id` re-fetch, a circuit breaker, a `failed_ids` table, a token-hash probe, a `person_key` allowlist, and a reduced-floor section.** A1 and A6 cover the same ground with less.
- **A five-column Risks table and five more Alternatives rows.**

## Expected result

- **The doc:** about 4,100–4,500 words, with a body of about 2,400–2,600. That's an estimate, ±15%.
- **Build time:** about 70–100 minutes less than the doc as written, assuming D1 and D2 are yes. That covers the overrun and keeps the extras block.

## Traceability matrix

| Raw finding | Action |
| --- | --- |
| S5 B1 | A1 |
| S5 B2 | D2, A2 |
| S5 M1 | D1 |
| S5 M2 | A5 |
| S5 M3 | A16 |
| S5 M4 | A5 |
| S5 M5 | A3 |
| S5 M6, M7 | A6 |
| S5 M8 | A4 (published path) |
| S5 N1–N5 | Nits; N4 → D3 |
| S6 #1 | A3 (one facts line), disputed above |
| S6 #2 | D1, A8 |
| S6 #3 | A1 |
| S6 #4 | A2 |
| S6 #5 | A18, D4 |
| S6 #6 | A16 |
| S6 #7 | A8 |
| S6 #8, #10, #11 | A18 |
| S6 #9 | A3 |
| S6 #12 | D2 |
| S6 #13 | Nits; D1 settles the negative-cache item |
| S7 B1 | A1 |
| S7 M1, M2 | D1 |
| S7 M3 | A6 |
| S7 M4 | D2 (refused) |
| S7 M5 | A13 |
| S7 M6, M7 | A8 |
| S7 M8 | A9 |
| S7 M9 | A7 |
| S7 M10 | A14 |
| S7 M11 | A5 |
| S7 M12 | D4 |
| S7 M13 | A8 |
| S7 M14–M17 | A18 |
| S7 N1, N4 | A10 |
| S7 N3, N5 | D1 |
| S7 N21 | A1 |
| S7 other nits | Nits |
| S8 F1 | Refusals above |
| S8 F2 | D1 |
| S8 F3 | A1 |
| S8 F4 | D2 |
| S8 F5 | A6 |
| S8 F6 | A8, A9, A14, A5 |
| S8 F7 | A7 |
| S8 F8 | A13 |
| S8 F9 | A5 |
| S8 F10 | A10 |
| S9 B1 | D2, A2 |
| S9 B2 | A4 |
| S9 B3 | A3 |
| S9 M1 | A17 |
| S9 M2, M3, M4 | A4 |
| S9 M5 | A1, A4 |
| S9 M6 | A12 |
| S9 M7, M8 | A8, A12 |
| S9 M9, M10 | A12 |
| S9 M11 | A11 |
| S9 M12 | A10 |
| S9 M13, M14 | D2 (moved to NEXT.md); if D2 is no, set the parameters as Stage 9 says |
| S9 M15, M16 | A10, A9 |
| S9 M17 | A8 |
| S9 M18 | A16, A8 |
| S9 M19, M20 | A15 |
| S9 M21 | A3, A7 |
| S9 M22 | A2 |
| S9 M23 | A12 |
| S9 M24 | A5, A18 |
| S9 nits 1–22 | Nits; 1 → A12, 7–8 → A4, 9 → A17 |

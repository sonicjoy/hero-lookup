# Goldfish Review Report: Stage 9 Re-audit (Implementation Readiness, second pass)

**Target:** `docs/designs/hero-lookup.md` (lines 257–537, "## Detailed Implementation Plan" to the end; lines 1–256 read for reference)
**Standard:** `resources/document_standards/implementation-readiness-standard.md` (readiness and codebase-details lenses); the style lens used its own rules.
**Context:** `concepts_brief.md`, `spike/akabab-findings.md`, `spike/spike-output/SPIKE.md`, `docs/designs/review/implementation_readiness_report.md` (round 1), `docs/designs/review/consolidated_review_report.md` (D1–D4, A1–A18), and fixtures under `spike/spike-output/fixtures/`. No `token.txt` was opened.

## Reviewer Status

| Reviewer | Status |
| --- | --- |
| `egm-implementation-readiness` | completed |
| `egm-codebase-details` | completed |
| `egm-style` | completed |

## Verdict

**Not ready yet, but close.** All three first-round Blockers are resolved, along with 16 of the 24 Majors. Eight Majors are partly resolved, and none is still fully open.

The rewrite introduced **1 Blocker, 12 Majors and 24 Nits** (counts after merging duplicates across the three lenses):
- **The Blocker:** three floor E2E tests (CUJ 3, 4a and 4b) cannot pass against a correct implementation. Fixing them needs a design decision about how a budget refusal reaches the status line.
- **The Majors:** contradictions inside the budget, client and sweep contracts; harness settings that don't bind; and a handler order that makes the S2 sentinel test prove nothing in Fixtures mode.

Each fix is a few lines.

### Fixture facts the reviewers confirmed

| Fact | Source |
| --- | --- |
| #69 is Batman (Terry McGinnis) and #70 is Batman (Bruce Wayne), both DC Comics. A "batman" search returns 69, 70 and 71, so ordering by name, then id, puts 69 and 70 first | `search_a.json`, `search_batman.json`, `id_69_batman.json` |
| #346 Iron Man and #732 Ironman are both "Tony Stark", 198 cm. #149 Captain America is 188 cm | `search_a.json` |
| Hank Pym's four records are #30, #282, #292 and #726. The publisher of #282 is "Ant-Man" | `search_a.json` |
| #198 Dagger has height `["Shaker Heights, Ohio"]` | `search_a.json` |
| #270 Franklin Storm has power `"0"`. #631 Stardust has durability 110 | `search_a.json` |
| 28 heroes have intelligence 91 or more, and 110 have `"null"`, so CUJ 6 can pass | `search_a.json` |
| The placeholders exist at `assets/placeholder/placeholder-{xs,sm,md,lg}.jpg`. #732 has no image | `fixtures/akabab/backup_images_listing.json` |

---

## Status of first-round findings

R = resolved, P = partly resolved, O = open. A finding is marked R when the rewrite fixed what it asked for, even if the fix created a new problem. Those new problems are reported below as new findings.

| ID | Status | Evidence (lines) | Still missing |
| --- | --- | --- | --- |
| B1 tier and time | R | 263–274, 285–292 (D2), a time box on every step (300–404), 277–280 | — (tight windows: Nit 3) |
| B2 two clocks | R | 413, 418, 426 | — (the CUJ 2 loop is new finding M-8) |
| B3 fixtures mode | R | 209, 501, 505–510, 517, 524 | — (the handler order is new finding M-1) |
| M1 numbering | R | 294, 296, 298 | Review-round lines 359, 382 and 397 still render inside steps 6, 8 and 9 (Nit) |
| M2 MCP launch, `.mcp.json` | P | 410, 414–416, 521 | The SDK version and client API name are still deferred to step 1. `<repo>` in `.mcp.json` is a placeholder Claude Code won't expand *[assumption]*. No step runs `dotnet publish src/Heroes.Mcp -o publish/mcp`. `publish/` isn't git-ignored. `HEROES_DB_PATH` isn't in the Configuration table. A launch from `.mcp.json` doesn't start in the DLL folder, so it needs `ContentRootPath = AppContext.BaseDirectory` |
| M3 user-secrets order | R | 411, 416, 501 | — |
| M4 seeding, sweep switch, a database per test | R | 408, 417 | — (the new conflict with CUJ 3 and 4 is Blocker NB-1; the wrong keys are M-3) |
| M5 sweep and fake clock | P | 123, 350, 418 | The delay after each `RunOnceAsync` result isn't given, nor whether the first iteration runs at once. The CUJ 2 loop is racy (M-8) |
| M6 CUJ 4 split | R | 363, 377, 426–427 | — (the 4a and 4b setup is part of NB-1) |
| M7 `catalogue_loading` | R | 154, 176–179, 431 | — |
| M8 squad key | R | 430, 481 | — |
| M9 CUJ 1 `open=` | R | 196, 364, 423, 516 | — |
| M10 CUJ 2 and 3 exactness | P | 424, 425, 490 | `{checked}` / `ids_checked` is undefined (484, 488). T in CUJ 3 has no anchor. CUJ 3 can't pass (NB-1) |
| M11 schema init | R | 304–305, 309 | — |
| M12 budget interface | R | 322–325 | — (the precedence contradiction is M-4) |
| M13 CsCheck parallel | R (moved to NEXT.md under D2) | 292 | — |
| M14 Stryker gates | R (one optional run) | 292, 397, 516 | No `.config/dotnet-tools.json` for the optional run (Nit) |
| M15 client boundaries and faults | P | 331–334, 473, 502 | No refused result (M-5). The fault → result → `last_failure_kind` mapping is missing (M-6) |
| M16 normalisation and `HeroService` | R | 151, 340–341 | Web query-length limit; a query of only punctuation normalises to "" (Nit 14) |
| M17 rendering, `/health`, wording, errors | P | 364, 484, 486–493, 200, 499, 374 | `notice` and the MCP text content are undefined. It doesn't say where `{code, message}` goes (M-11). Date formats are undefined (Nit 12) |
| M18 extras contracts | P | 385–395, 279 | Sort tie-break and `order` values (M-10). Squad rules (M-9). The squad trigger is 3:10, which leaves 15 minutes against a 25-minute estimate (A16 said 2:45). No rule for an extra still unfinished at 3:40 (Nit 1) |
| M19 Files as allowlist | P | 516–525 | `Model/`, `Api/` and `Mapping/` are folders without file names. The template's Layout, NavMenu, Routes, `_Imports`, Error, `launchSettings.json`, `appsettings.Development.json` and `wwwroot/lib` have no keep-or-delete. The source of `Api/Fixtures/*.json` and of the placeholders isn't named. `publish/` and `TestResults/` aren't in `.gitignore`. There is no `git init`, though every step commits (283) and 531 uses `git grep` |
| M20 package versions | P | 516 | The package list is complete but has no version numbers. This matters most for ModelContextProtocol *[assumption: its client factory and `StructuredContent` API changed between releases]* |
| M21 verification gaps | R | 370, 380, 404, 531–533 | — |
| M22 time boxes and done-checks | R | 283, every step header | — |
| M23 cut journeys | R | 281, 530 | — (a cut-path gap is Nit 1) |
| M24 ID naming | R | 49, 51–66, the step headers | E2E names don't start with the requirement ID. Step 8 should also carry X-DUP (Nit 22) |

**Totals:** 19 resolved (B1–B3 plus 16 Majors), 8 partly resolved, 0 open.

---

## New findings (Blocker, then Major, then Nit)

### NB-1. CUJ 3, 4a and 4b cannot pass as written: seeding contradicts the sweep, and nothing writes the "paused" state - Severity: Blocker
* **Reviewer Lens:** all three. `egm-style` rated it Blocker; `egm-implementation-readiness` and `egm-codebase-details` rated it Major. It stays a Blocker because the fix needs an unstated design decision and it blocks floor tests.
* **Affected Scope:** lines 417, 418, 425–427, 356, 408; body lines 123, 135, 154, 173; Reference 451 and 490.
* **Discrepancy Description:**
  * **The setup rows contradict the harness.** Line 417 says "Tests that seed set `Sweep:Enabled=false`", but CUJ 3 (425) is "Seeded … with the sweep on".
  * **CUJ 3 can't reach "paused" even with the sweep on.**
    * The seed writes a complete, fresh catalogue. Step 6's own property says that state "makes zero calls" (356), so the sweep never reserves, is never refused, and never writes anything.
    * Even if it were refused, the body (135) says a refusal only "waits until `retry_after`". Nothing sets `updates=paused` or `paused_until`.
    * The "Updates paused until" text (490) comes from `kv` (451, 484), so it never appears.
  * **CUJ 4a has two problems.**
    * It doesn't say whether the database is seeded or empty. If it is seeded, the zero-calls problem applies again.
    * Its assertion, "no `api_calls` row above the first denied row", holds even if the sweep never stops. The fake clock isn't advanced (418: "Only CUJ 2 advances it"), so a broken sweep is still waiting in its 10 s delay.
  * **CUJ 4b can't use "the 4a database",** because each test has its own folder (408). If 4b rebuilds that state from an empty database, MCP returns `catalogue_loading` (154), and "searches still answer" fails.
  * **The seeding helper's "sweep keys" are never named** (417). The "complete" status and the not-found rule depend on them.
* **Rationale & Recommendation:**
  * **Decide how a budget refusal reaches the status line, and write it in the body (135) and in step 6.** The preferred rule: "A refusal sets `updates=paused` and `paused_until=retryAfter`, and leaves `pause_ms` unchanged." The alternative is to compute "paused" from the budget windows whether or not the sweep has called; if you choose that, drop "with the sweep on" from CUJ 3.
  * **Define the seed.** The helper sets:
    * `catalogue_complete=1`, `max_known_id=732`, `sweep_completed_at=now`, `updates=ok`, and `letters_done` to all 8 letters;
    * an `absent_ids` row of kind `invalid` for every id from 1 to 732 that isn't in the recording.
  * **Add a "stale seed" variant:** the same state, with `sweep_completed_at` set to now − 8 days.
  * Change line 417 to: "Seeded tests disable the sweep, unless the row says *stale seed, sweep on*."
  * **Rewrite the three rows:**
    * **CUJ 3:** stale seed, sweep on, and 10 `api_calls` rows at T, where T is the fake clock's start. Poll `kv` until `updates=paused`, then GET.
    * **CUJ 4a:** stale seed and `SuperheroApi:Fault=access_denied`. Poll until `updates=denied`. Then advance the web clock by 120 s (allowed, because 4a starts no MCP) and assert that the `api_calls` row count hasn't changed.
    * **CUJ 4b:** stale seed, plus `kv.updates=denied` written by the helper, with no Web host.
  * Change line 418 to "Only CUJ 2 and 4a advance it."
  * State that the worker runs its first `RunOnceAsync` immediately (see M-8).

---

### M-1. The Fault/Fixture handler runs before the Token handler, so S2 proves nothing in Fixtures mode - Severity: Major
* **Reviewer Lens:** `egm-codebase-details`
* **Affected Scope:** lines 333, 337, 370, 501, 505; body lines 107 and 209.
* **Discrepancy Description:**
  * The chain is Timeout → Fault/Fixture → Token. In `Mode=Fixtures`, the Fixture handler returns a response before the Token handler runs, so the sentinel token never enters a URI.
  * As a result, the S2 extensions in steps 7 and 8 (pages, `/health`, MCP) pass even if the Token handler leaks the token, and the `bad_token` route (510) can't depend on the token.
* **Rationale & Recommendation:**
  * Reorder the chain to Timeout → Token → Fault/Fixture, in step 4 and in the diagram at line 107.
  * The Fixture handler checks that the token segment equals the configured sentinel and strips it before routing. A wrong token returns the `bad_token` body.
  * Every E2E test then exercises the real token path.

### M-2. The Token handler can't "restore the relative URI" - Severity: Major
* **Reviewer Lens:** `egm-codebase-details` (Major), `egm-implementation-readiness` (Nit)
* **Affected Scope:** body line 206; lines 333 and 507–510.
* **Discrepancy Description:**
  * `HttpClient` rejects a relative request URI when there is no `BaseAddress`. With a `BaseAddress`, it makes the URI absolute before any handler runs *[assumption, high confidence]*. Handlers therefore never see a relative URI.
  * The fixture routes `/search/{q}` and `/{id}` don't say which base they are relative to.
* **Rationale & Recommendation:**
  * State: "`BaseAddress = https://superheroapi.com/api/`. The Token handler inserts `{token}/` after `/api/` and restores the original, token-free absolute URI in `finally`. Fixture routes match the path after `/api/{token}/`."

### M-3. The E2E harness uses keys that don't bind, and the mode outside Development is undefined - Severity: Major
* **Reviewer Lens:** `egm-codebase-details`, `egm-style` (Major); `egm-implementation-readiness` (Nit)
* **Affected Scope:** lines 412, 417 and 501.
* **Discrepancy Description:**
  * `UseSetting` takes configuration keys with `:` as the separator. Only the environment-variable provider turns `__` into `:` *[assumption, high confidence]*. So `Heroes__DatabasePath` and `Sweep__Enabled` don't bind, and `Mode=Fixtures` lacks its `SuperheroApi:` prefix.
  * `SuperheroApi:Fault`, which CUJ 4a needs, isn't listed.
  * Line 501 makes Fixtures the default only "in Development", but the harness runs as `Testing`.
* **Consequences:**
  * The database-path check fails at startup.
  * If someone fixes only that key, the host runs in Live mode. A developer with `SuperheroApi__Token` set then spends real budget, which breaks line 530 ("no test touches the live API").
* **Rationale & Recommendation:**
  * Line 412 should set `SuperheroApi:Mode=Fixtures`, `SuperheroApi:Fault`, `Heroes:DatabasePath` and `Sweep:Enabled`. Keep the `__` form only for the MCP environment variables (416).
  * Make Fixtures the default in every environment unless Live is set explicitly.
  * The harness also sets `SuperheroApi:Token` to the sentinel.

### M-4. The `retryAfter` precedence contradicts step 3's own property - Severity: Major
* **Reviewer Lens:** all three
* **Affected Scope:** lines 324 and 327.
* **Discrepancy Description:**
  * Line 324 says that when both windows refuse, "the day window wins and sets `retryAfter`". Line 327 says `retryAfter` is "the earliest moment a call would succeed".
  * **Counter-example:** the oldest row in the day window expires in 5 s, and the minute window is full for another 30 s. The day rule returns +5 s, when the call can't succeed before +30 s. The random-sequence property test will find this.
* **Rationale & Recommendation:**
  * "`retryAfter` is the later of the refusing windows' free times. `window` is `day` whenever the day window refuses, and it is used only for the wording."

### M-5. `IHeroApiClient` has no result for a budget refusal - Severity: Major
* **Reviewer Lens:** all three
* **Affected Scope:** lines 331–332 and 349; body line 135.
* **Discrepancy Description:**
  * The client reserves budget (332), but its results are only `Found`, `NotFound`, `Invalid`, `Denied` and `Failed(kind)`.
  * The sweep needs `retryAfter` in order to return `Waiting(until)`.
* **Rationale & Recommendation:**
  * Add `Refused(window, retryAfter)` to the client's results. Or have `CatalogueSweep` reserve the budget itself and pass the reservation id to the client, and say so.

### M-6. The mapping from fault to result to `last_failure_kind` is undefined - Severity: Major
* **Reviewer Lens:** `egm-style` (Major), `egm-implementation-readiness` (M15 partial), `egm-codebase-details` (Nit)
* **Affected Scope:** lines 334, 336, 473 and 502; body lines 136 and 173.
* **Discrepancy Description:**
  * Step 4's property says "every `Fault` value maps to exactly one result kind", but no mapping is given.
  * The `Failed(kind)` values aren't listed; only `bad_body` appears (473).
  * The fault is named `error_body`, but the kind is `bad_body`.
  * `none` passes through to the fixture result, so the property is ill-defined for it.
  * The body that `error_body` injects isn't given.
  * HTTP statuses other than 200, 429 and 503 aren't mapped.
* **Rationale & Recommendation:** add a Reference table with the columns Fault → client result → `last_failure_kind`:

  | Fault | Client result | `last_failure_kind` |
  | --- | --- | --- |
  | `timeout` | `Failed(timeout)` | `timeout` |
  | `error_body` | `Failed(bad_body)` | `bad_body` |
  | `bad_json` | `Failed(bad_body)` | `bad_body` |
  | `html` | `Failed(bad_body)` | `bad_body` |
  | `http_429` | `Failed(http_429)` | `http_429` |
  | `http_503` | `Failed(http_503)` | `http_503` |
  | any other non-200 status | `Failed(http_other)` | `http_other` |
  | `access_denied` | `Denied` | — |

  * Exclude `none` from the property.
  * Give the `error_body` text.
  * Use the same kind names in the body.

### M-7. The sweep's cycle state retries failed ids forever and can't tell a refresh from a finished cycle - Severity: Major
* **Reviewer Lens:** `egm-implementation-readiness`, `egm-codebase-details`
* **Affected Scope:** body lines 123 and 127–134; lines 349 and 354–357; Reference 449.
* **Discrepancy Description:**
  * **Failed ids loop.** Gap-fill picks ids that are "in neither `heroes` nor `absent_ids` with kind `invalid`", which includes `failed` ids. A stateless `RunOnceAsync` that rebuilds this set every step retries a failed id within the same cycle, contradicting "the next cycle retries it".
  * **The catalogue can never finish.** An id that always fails keeps the cycle from finishing, so `catalogue_complete` stays 0 and the status says "loading" forever. Step 6's first property can't hold against such an API.
  * **A refresh is indistinguishable from a finished cycle.** Once a refresh has done its letters, it looks the same as a finished cycle that has gone stale. A naive rule ("stale, so clear `letters_done`") loops and never sets `sweep_completed_at`.
* **Rationale & Recommendation:** write this rule into step 6. It needs no `cycle_started_at`.
  * Store `letters_done` as letter → timestamp. A letter is done in this cycle if its timestamp is later than `sweep_completed_at`.
  * Gap-fill candidates are ids in neither table, plus `failed` ids whose `checked_at` ≤ `sweep_completed_at`.
  * The cycle finishes when all 8 letters are done and no candidates remain.
  * Add the property: "an API that always fails for id X still reaches `catalogue_complete = 1`, with X counted in `failed_ids`."

### M-8. The `SweepWorker` schedule is elided, and the CUJ 2 drive loop is racy - Severity: Major
* **Reviewer Lens:** all three
* **Affected Scope:** lines 333, 349–350, 418 and 424.
* **Discrepancy Description:**
  * **The worker's schedule is unstated.**
    * Line 350 has a literal `Task.Delay(…, timeProvider)`.
    * The delay after each result (`Called`, `Waiting`, `Done`, `Stopped`) isn't given.
    * `Done` has two possible meanings: "just finished a cycle" or "complete and fresh".
    * It doesn't say whether the first iteration runs before any delay. CUJ 3 and 4a need it to.
  * **The CUJ 2 loop is racy.**
    * `FakeTimeProvider` can't tell the test when the worker has registered its delay. An advance made while the worker is still upserting 481 rows is lost, and nothing says whether the 2 s poll timeout counts as a failure.
    * The 10 s Timeout handler uses the same fake clock (333). An advance made between the reservation and the response can cause a spurious `Failed(timeout)`.
* **Rationale & Recommendation:**
  * **The worker:** "It runs `RunOnceAsync` at once, then delays: `Called` → 10 s; `Waiting(until)` → `until − now`; `Done` (complete and fresh) → until `sweep_completed_at + Sweep:Ttl`; `Stopped` → exit the loop."
  * **CUJ 2:** "Wait until the newest `api_calls` row has a non-null `outcome`, then advance 10 s. A 2 s poll timeout isn't a failure; advance again. Stop at `catalogue_complete = 1`, or fail after 300 advances."

### M-9. A squad property is false, and the squad rules are underspecified - Severity: Major
* **Reviewer Lens:** all three
* **Affected Scope:** lines 389 and 393–395; body lines 219–222.
* **Discrepancy Description:**
  * "A single stat gives the plain top N" contradicts the same-full-name exclusion. In the fixtures, #346 and #732 share "tony stark" and both have intelligence 100, so a CsCheck pool with repeated keys breaks the property.
  * Also undefined:
    * whether "average" is over the chosen stats or all six;
    * the tie-break for picks;
    * which reason a member gets when it holds the best value for several stats;
    * whether `{n}` is rounded.
* **Rationale & Recommendation:**
  * "A single stat gives the top N by that stat, ties to the lower id, skipping records whose non-null `full_name_key` is already in the squad."
  * "The average is the mean of the chosen stats, rounded to an integer in the reason."
  * "A member gets the best-stat reason for the first stat, in request order, where its value equals the squad best."

### M-10. The X-STAT sort has no tie-break, so the paging property fails - Severity: Major
* **Reviewer Lens:** `egm-style` (Major); `egm-implementation-readiness` and `egm-codebase-details` (M18 partial)
* **Affected Scope:** line 385, against lines 345 and 479.
* **Discrepancy Description:**
  * Step 5 requires a total ordering whose pages neither overlap nor skip. "Stat, descending" has no tie-break, and many heroes share a stat value.
  * `order?` has no listed values.
  * The behaviour of `sort_by=stat` without `stat` is unspecified.
  * `excluded_unknown` with no stat is unspecified.
* **Rationale & Recommendation:**
  * "With a stat: stat descending, then name, then id."
  * "`order` is `asc` or `desc`."
  * "`sort_by=stat` without `stat` is `invalid_argument`."
  * "`excluded_unknown` is 0 when no stat is given."

### M-11. The MCP `notice`, its text content and where errors go are undefined - Severity: Major
* **Reviewer Lens:** `egm-style` (Major), `egm-implementation-readiness` (Nit and M17 partial)
* **Affected Scope:** lines 378, 374 and 486; contract lines 479–484; body line 176; CUJ 8 (431).
* **Discrepancy Description:**
  * The status wording "appears in MCP `notice`", but no output or `catalogue` block has a `notice` field.
  * Step 8's property, "the text summary and the structured result agree", refers to a text summary the plan never defines.
  * It doesn't say whether the error `{code, message}` goes in `StructuredContent` or in a JSON text block. CUJ 8 has to read it from one of them.
* **Rationale & Recommendation:**
  * Add `notice` (a string: the status-line text) to the `catalogue` block.
  * State: "Each result's text content is the `notice` plus one line per hero, 'Name, Full name, Publisher, #id'."
  * State where the error object goes.

### M-12. The image URL template was lost in the rewrite - Severity: Major
* **Reviewer Lens:** `egm-codebase-details` (Major), `egm-implementation-readiness` (Nit)
* **Affected Scope:** body line 198; lines 483 (`image_url`) and 517.
* **Discrepancy Description:**
  * Neither the base URL nor the escaping rule is stated. The draft and `spike/spike_superhero.py:39` used `https://raw.githubusercontent.com/akabab/superhero-api/master/.backup/images/lg/{file}`.
  * `akabab-findings.md:32` requires escaping `!` and `.`, as in `114-bling!.jpg`.
  * `image_url` with no image is undefined.
* **Rationale & Recommendation:**
  * Add the template to Reference: "filename escaped with `Uri.EscapeDataString`; `image_url` is null when there is no file, and Web shows the placeholder."

---

### Nits

1. **Cut paths (lines 278–281, 296, 530; `egm-style`).**
   * Rule B writes a CUJ's test at the start of its step. If the extras are cut at 3:00, step 9 never starts, so the tests for CUJ 6 and 7 don't exist to be skipped.
   * Fix: "When the extras are cut, write the CUJ 6 and 7 tests with `Skip` and no implementation." Also say what happens to an extra still unfinished at 3:40.
   * Record why the squad trigger is 3:10 rather than A16's 2:45.
   * "Review rounds shrink before the write-up does" implies the write-up can shrink, which line 274 says it can't.
2. **"Absent" and "missing" (lines 309–310, against 431; all lenses).** "Fails fast" must mean the *setting* is unset or relative. A missing *file* is valid, and in MCP it gives `catalogue_loading`. Reword both lines.
3. **Step sizes (lines 300–310, 338).**
   * Step 1 (15 min) builds the MCP half of the harness before any stdio server exists. Move it to step 8.
   * Step 1 can't build the seeding helper either, because it needs `HeroMapper` (step 2) and the repository (step 5). Move the helper to step 7.
   * Step 5's 10 minutes is the tightest window.
4. **"Envelope" (lines 312 and 505).** The word names both the API's `{response, results|error}` wrapper and the spike's recording wrapper. Call the second one "the spike recording wrapper".
5. **Body shapes in fixture routing (lines 505–510; `egm-codebase-details`).**
   * Give the shapes of the synthesised search and `/id` bodies: live `/id` bodies are flat, while search bodies are `{response, results-for, results}`.
   * Say whether the name match is case-sensitive.
6. **Recording files in fixture routing (lines 507 and 524).**
   * Map `-` to `search_dash.json`.
   * Say whether `search_batman` and `search_spid` are used.
   * Say that "the recorded records" means the union of the letter files, de-duplicated by id.
   * State that an unmatched path returning `bad_token` deliberately makes the sweep stop as `denied`.
7. **Files sources (lines 517–518).** Name the sources: `Api/Fixtures/*.json` comes from `spike/spike-output/fixtures/superheroapi/`, and the placeholders from `assets/placeholder/`. Add `assets/` as a Keep row.
8. **The E2E count (lines 306, 379 and 530).** The Web smoke test and the `tools/list` smoke test aren't counted among the 9. Name their projects or fix the count.
9. **"7 appearance fields" (body 88 and 197; line 423).** There are 6 (gender, race, height, weight, eye colour, hair colour). Write "the image and the 6 appearance fields".
10. **The `fetched_at` format (lines 428 and 483–484).** System.Text.Json writes `DateTimeOffset` as `+00:00`, not `Z` *[assumption]*. State one format, `yyyy-MM-ddTHH:mm:ss.fffZ`, for `fetched_at`, `server_time`, `paused_until` and `sweep_completed_at`.
11. **The `--reset-cache` test (lines 200 and 361).** There is none. Add an example: the heroes, `absent_ids` and sweep `kv` are cleared, `api_calls` is unchanged, and the exit code is 0.
12. **Undefined values.**
    * `{checked}`: say "ids in `heroes` or `absent_ids`".
    * The `{date}` and "Data from … UTC" formats.
    * `minute_resets_at` and `day_resets_at` for rolling windows.
    * `failed_ids`: a count or a list?
    * `server_time`.
    * The `per_stat` keys.
    * The known gender values (`Male`, `Female`) and alignment values (`good`, `bad`, `neutral`) at line 472.
    * How a null full name or publisher renders in the summary.
13. **Denied after a restart (body 137).** Say that Web startup resets `updates` from `denied` to `ok`.
14. **Empty normalised query (body 151, line 340).** A query of only punctuation normalises to "", and `instr(x, '')` matches every hero. Treat it as empty, and state the web query-length limit.
15. **`HeroSummary` (lines 341 and 385).**
    * `HeroSummary` is undefined, yet each Web row renders a full `HeroCard`. Say whether `SearchAsync` returns full heroes.
    * Say how step 9 extends the `SearchAsync` signature.
    * `GetAsync(ids)` "returns `heroes` and `not_found`" uses MCP JSON names. Name the C# type.
16. **Test order (lines 294, 296, 363, 377, 386 and 390).** Rule A says property tests come first, while steps 7 and 8 say "E2E first". State one order: "E2E test, then property tests, then examples, then code". Step 9 has no Tier line.
17. **The tier text (line 285).** It still defines the high, critical and proven tiers, which this plan doesn't use. Keep only basic and standard.
18. **Deferred items (lines 292 and 401).** These lines give the same items different names ("the parallel linearizability test", "the deferred tests"). `open=` permalinks and snapshot paging are undefined. Name each item once, with a one-line definition.
19. **Running only one step's tests (line 283).** `--filter "Step=N"` doesn't re-run earlier steps' tests. End each step with a full `dotnet test`.
20. **Line 35 against line 508.** "The fixtures then match what a live first load sees" is false for heroes found only by live gap-fill. Reword it.
21. **The live smoke run (line 533).** An empty database starts a fresh budget ledger, which defeats R1.2. Use `--reset-cache` on the normal database, which keeps `api_calls`.
22. **Traceability.** E2E test names don't start with the requirement ID, as line 49 requires. Step 8 should also carry X-DUP, because CUJ 5 asserts `same_full_name`. The step headers at 338 and 383 disagree with the Goals table's Step column.
23. **.NET checks to add to step 1 *[assumption]*.**
    * `HtmlRenderer` rendering `Home.razor`, which uses `[SupplyParameterFromQuery]`, may need a `NavigationManager`. Render `HeroCard` instead.
    * A `Mode=ReadOnly` connection on a WAL file relies on SQLite's read-only WAL support.
    * `Pooling=False` (419) has no configuration path. Use `SqliteConnection.ClearAllPools()`.
24. **Wording.**
    * Line 259: "this section is fixed" can be read as "can't change". Write "is corrected".
    * Lines 359, 382 and 397: unindent the review-round lines.
    * Line 524: "the 8-letter recording" should be "the recording of the 8 letter searches".
    * Line 531: give the secrets-scan command, make sure it doesn't print the token, and assign it to step 10.
    * Line 532: "3 tools (2 if the squad is cut)", plus a pass criterion for the Claude Code session.
    * Line 537: spell out "EGM".
    * Line 445: drop the `caller` column, or explain why it stays.
    * Line 470: add "any other form → null" for weight.
    * Line 319: Dagger's `"0 kg"` is a weight value, but #198's real anomaly is its height. Fix the wording.

---

## Top fixes, in order
1. NB-1: decide how a refusal sets the paused state, define the seed and the stale seed, and rewrite the CUJ 3, 4a and 4b rows.
2. M-4 to M-8: align the budget, client, fault and sweep contracts, and the worker and CUJ 2 loops.
3. M-1 to M-3: the handler order, `BaseAddress`, and the harness keys and default mode. Without these, S2 and "no live API in tests" aren't guaranteed.
4. M-9 to M-12: the squad and stat rules, `notice`, and the image URL.

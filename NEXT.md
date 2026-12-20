# Next

What we'd do next, including every cut. Each item is named once.

## Cuts

*   None. Both extras (X-STAT and OPT-SQUAD) were built inside the schedule. The optional Stryker run on `SqliteRequestBudget` was not done.

## Sweep caveats

The current sweep works on the API as recorded on 2026-12-20: the 8 letter searches return all 732 heroes, and a cycle costs 13 requests. These are its known limits, kept on purpose for now.

*   **Search has no paging and no total.** A search response holds only `response`, `results-for` and `results`, with no count, page or next link, and no endpoint gives the catalogue's size. If the API started capping results, a letter search would return fewer heroes with no error. Gap-fill would still fetch the missing ones by `/id`, so no hero would be lost, but a cycle would cost up to about 740 requests instead of 13.
*   **A truncated search goes unnoticed.** Next step: when gap-fill fetches a hero whose name contains a letter searched this cycle, log a warning and count it on `/health` (`letters_missed`). About 15 minutes with a test.
*   **Invalid ids are re-checked every cycle.** Gap-fill calls every id in the range that the letters didn't return, `invalid` ones included. Today every id from 1 to 732 is valid, so this costs nothing. But one bogus letter hit within the window adds up to about 99 invalid calls a cycle, every cycle (measured: 141 and 142 calls, against 13). Next step: skip ids that already have an `invalid` row. Stored heroes the letters stop returning are still re-checked, so removal keeps working. The cost is missing an id the API later reuses, unless a letter search returns it.
*   **The 100-id window for letter hits can chain.** It is measured from the current `max_known_id`, which each letter can raise, so 8 chained ids can widen the range by 800 in one cycle (the 500-a-day budget still caps the calls). Next step: widen to a letter's top id only when its results cover at least half the ids up to it. That bounds new invalid ids by the real heroes found, and also lifts the fixed 100 limit for a real batch.
*   **Probes stop at a gap of more than 5 ids.** A new hero more than 5 ids past the last one is found only by a letter search, so a hero whose name has none of the 8 letters, beyond such a gap, is not found.
*   **Two probe edge cases.** A skipped probe id that already holds a hero stored earlier is called once more in a later cycle. A skipped probe that failed is recorded as `invalid`, so it isn't counted in `failed_ids`, and the hero is found a week later.
*   **Heroes stored above the id range** (from a letter hit more than 100 above `max_known_id`, or a wrong-id answer) are refreshed only while a letter search still returns them. They are never re-checked by `/id`, so if the API drops one, it stays until `--reset-cache`. Next step: a refresh or expiry rule for these rows.
*   **Answers have no size cap.** An answer is stored whole, however many heroes it holds. An oversized one should be rejected as `bad_body` and logged.

## Deferred

*   **Redirect-target redaction covers the token's exact escaped form only** (any letter case). A `+` for a space, partial escaping or double encoding would get past it; that needs a token with reserved characters, and real tokens are alphanumeric. Next step: unescape each path and query segment fully before matching, or log the host only. Also: no test pins the log's structured `Outcome` field to `http_other`.
*   **The spike hid a redirect:** Python's `urlopen` follows redirects, so the spike recorded 200s while `superheroapi.com/api/` was (or became) a 302 to `www.superheroapi.com/api.php/`. The first live run found it. A spike should turn redirects off, or log them, like the product does.

*   **Tests:** mutation gates, a parallel linearizability test of the request budget, and model-based tests of the sweep. Three checks are tested only at their helpers: the post-start bound-address check (`LocalhostOnly.CheckBound`), redirects being off, and the worker's error backoff.
*   **A per-hero budget, if the brief means heroes returned rather than requests:** a `Budget:Unit=Heroes` setting that turns off the letter searches and sweeps by `/id` only (see the README, "How the budget is read"). About 20–30 minutes with tests.
*   **A "refresh now" control:** a cycle runs only when Web starts with stale data, or 7 days after the last one finished; the only way to force one is `--reset-cache`, which empties the cache meanwhile. A button or endpoint that clears `sweep_completed_at` and wakes the worker. Untested: how a long laptop sleep affects the 7-day wait.
*   **Squad reasons that tie:** stats top out at 100, so several members can read "speed 100, the squad's best". Next step: "speed 100, joint best" when another member has the same value.
*   **MCP error codes aren't visible to the model in Claude Code:** an error result carries `{code, message}` in its structured content, but Claude Code shows only the text ("page must be 1 or more."), so a model can't tell `invalid_argument` from the retryable `catalogue_loading`. Next step: start the text with the code (`invalid_argument: …`) in `HeroTools.Error`. Found in the Claude Code session on 2026-12-20.
*   **MCP argument type errors:** an argument of the wrong type (`size: "3"`, `min: 90.5`) gets the SDK's generic error, not our `{code: invalid_argument, message}`.
*   **Re-mapping:** re-map stored rows from `raw_json` when the mapper changes.
*   **`open=` permalinks:** a URL that opens one hero's card.
*   **An image cache served by Web.**
*   **Snapshot paging:** stable pages while the sweep inserts rows.
*   **The live smoke run** (design: Verification Plan) and a Claude Code / MCP Inspector session against the published server: both need the author.

## Production swaps

*   Postgres behind `IHeroRepository`; a shared limiter (such as Redis) behind `IRequestBudget` once there are several writers; an image cache or CDN behind `IImageIndex`; MCP over `WithHttpTransport()` with OAuth inside Heroes.Web.

# Next

What we'd do next, including every cut. Each item is named once.

## Cuts

*   None. Both extras (X-STAT and OPT-SQUAD) were built inside the schedule. The optional Stryker run on `SqliteRequestBudget` was not done.

## Deferred

*   **Tests:** mutation gates, a parallel linearizability test of the request budget, and model-based tests of the sweep.
*   **Re-mapping:** re-map stored rows from `raw_json` when the mapper changes.
*   **`open=` permalinks:** a URL that opens one hero's card.
*   **An image cache served by Web.**
*   **Snapshot paging:** stable pages while the sweep inserts rows.
*   **Heroes stored above the id range:** a hero that a letter search returns more than 100 ids above `max_known_id` is stored but never re-checked by `/id`, so if the API drops it, it stays until `--reset-cache`. A refresh or expiry rule for these rows is needed.
*   **A per-hero budget, if the brief means heroes returned rather than requests:** a `Budget:Unit=Heroes` setting that turns off the letter searches and sweeps by `/id` only (see the README, "How the budget is read"). About 20–30 minutes with tests.
*   **A size cap on API answers:** an answer is stored whole, however many heroes it holds; an oversized one should be rejected as `bad_body` and logged.
*   **The live smoke run** (design: Verification Plan) and a Claude Code / MCP Inspector session against the published server: both need the author.

## Production swaps

*   Postgres behind `IHeroRepository`; a shared limiter (such as Redis) behind `IRequestBudget` once there are several writers; an image cache or CDN behind `IImageIndex`; MCP over `WithHttpTransport()` with OAuth inside Heroes.Web.

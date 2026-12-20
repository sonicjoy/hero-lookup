# Next

What we'd do next, including every cut. Each item is named once.

## Cuts

*(none yet)*

## Deferred

*   **Tests:** mutation gates, a parallel linearizability test of the request budget, and model-based tests of the sweep.
*   **Re-mapping:** re-map stored rows from `raw_json` when the mapper changes.
*   **`open=` permalinks:** a URL that opens one hero's card.
*   **An image cache served by Web.**
*   **Snapshot paging:** stable pages while the sweep inserts rows.

## Production swaps

*   Postgres behind `IHeroRepository`; a shared limiter (such as Redis) behind `IRequestBudget` once there are several writers; an image cache or CDN behind `IImageIndex`; MCP over `WithHttpTransport()` with OAuth inside Heroes.Web.

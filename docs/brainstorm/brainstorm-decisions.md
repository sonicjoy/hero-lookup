# Brainstorm decisions so far (author: Joe Luo, 2026-12-20)

## Anchored hypothesis
A production-shaped hero lookup product over superheroapi.com for two users: a person checking a hero's details, and an agent acting for them. Both get data that is honest about unknown values and age before freshness, within 10 requests a minute and 500 a day. A letter-search preload fills a shared SQLite cache used by a server-rendered web UI (Blazor static SSR, .NET 10) and a stdio MCP server, both over one shared core library. The 4 hours cover design review, implementing the full plan, and three independent review rounds; a must-have floor and a cut order protect the stop.

## Users and jobs (agreed)
1. A person checking a hero's details (e.g. a writer or game master). Finds a hero by name, confirms it is the right one (duplicate names such as two Batmans), reads appearance facts, uses them elsewhere. Harm: unknown height shown as 0 cm, wrong unit, wrong Batman.
2. An agent acting for that person: answers questions ("who is taller", "heroes with intelligence over 90"), builds a squad for a purpose. Harm: null read as zero, no data age, an error it cannot act on. Agents repeat what they get, so a wrong value travels further.
Success: any of ~731 heroes found by name from cache with zero API calls; no unknown shown as a value and no wrong unit; every card and tool result shows data age; when the API fails or the budget is spent, cached lookups still work and the user gets a calm message.

## Quality bar (agreed)
"Production-shaped", not "production-ready": the parts that change on deployment (cache repository, budget store, MCP transport) sit behind interfaces, and each swap is named in the out-of-scope table (Postgres, Redis-backed shared rate limiter, MCP streamable HTTP with OAuth). Authentication and hosting are explicitly undecided and out of scope.

## Scope and time (decided by the author)
- Keep the full technical plan (including snapshot paging, warmer with resumable bootstrap, MCP fetch share, image cache option, squad tool). The author rejected cutting the parts made less necessary by the preload.
- Time split: design and its review, then implementation of the full plan, then three rounds of independent review. Rough estimate: 45-60 min design + review, ~2-2.5 h implementation, 45-60 min for three review rounds with fixes.
- Default must-have floor at hour 4 (recorded by the facilitator, to be tested): the brief's requirements for the two users, failure paths, token handling.
- Default cut order if implementation overruns: snapshot paging first, then image cache, then URL-held list state, then the squad tool.
- Open: how design work done before the timed build is presented against "judged as 4 hours".

## Live API spike results (20 Dec 2026, 10 calls)
- Search is a substring match and returns full records identical to the by-id record: /search/a returned 481 heroes with full details in 1 request (~700 KB, ~0.8 s). Ids go up to 732. Whole catalogue: roughly 10-20 requests (one-letter searches, then /id for gaps).
- Every error is HTTP 200 with {"response":"error","error":...}: "character with given name not found", "invalid id", "access denied" (bad token).
- All values are strings (id "1", powerstats "38"); 110 of the 481 have "null" stats.
- No rate-limit headers. Latency 0.8-1.6 s per call.
- Images: 666 of ids 1-732 have a file in akabab .backup/images/lg; 66 do not. Use the saved folder listing as an id -> filename index; placeholder otherwise.
- The token is only accepted in the URL path.

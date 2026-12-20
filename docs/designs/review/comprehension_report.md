# Stage 6: Comprehension Test

Target: `docs/designs/hero-lookup.md` (FeatureRange 1–311, DetailedRange 312–405). Reviewer: egm-comprehension, mode REVIEW. It read the document alone and followed no links. This stage has no document standard.

## What this proposes

The doc proposes a .NET 10 solution with three projects: a shared Core library, a server-rendered Blazor web UI for people, and an MCP server over stdio for AI agents. Both hosts answer hero lookups from one shared SQLite cache instead of calling superheroapi.com live.

A background sweep, run only by the web host, loads the whole catalogue: it runs 8 search strings, then calls `/id` for each missing id from 1 to 732. Every API call must first reserve a slot with one atomic insert into an `api_calls` table. That keeps both processes together under 10 requests a minute and 500 a day, with fixed shares per caller.

The product never shows an unknown as a value, shows each record's age, labels heroes who share a name by `#id`, and links records of the same person through `person_key` (a key built from the full name). Extras, if time allows: a stat filter, a squad builder, permalinks, an image cache and snapshot paging.

The build is a timed series of steps (0:00–4:00). Each step starts with property tests, then examples, then code, and each user journey gets one end-to-end test.

## How the existing system works, per this document

There is no existing product. The only existing system is superheroapi.com. It is slow (0.8–1.6 s a call) and returns messy text: heights and weights as strings in two units, "null" and "-" as literal text, repeated names, and every error as HTTP 200. It allows 10 requests a minute and 500 a day, with the token only in the URL path.

There is also a third-party dataset ("akabab's") with 563 names and a GitHub image folder, and an earlier "spike" that saved API responses as fixtures. Background, the schedule and the cut rules live in concepts_brief.md, which the doc links but does not summarise.

## Findings

No blockers: the reviewer could paraphrase every section. The Major findings are places where sections don't connect (findings 1–3 and 7), or where the meaning depends on the linked brief (findings 4–6).

### 1. Major: the catalogue size numbers don't add up

**Where:** lines 40, 73, 156, 158, 295, 302, 329, 357.

**What the doc says:**
- R1.3 and step 2 say 481 "live records".
- akabab has 563 names.
- `MaxKnownId` is 732.
- Refreshing every hero takes "about 731 requests".
- Fixture mode tombstones "about 250 ids", which takes 40 minutes at 6 a minute.
- CUJ 2 and Alternatives say the live sweep costs "about 10–20 requests".

**The problem:**
- If 481 is the live count, about 250 ids are absent live too, and the first cold start costs about 260 requests, not 10–20.
- If the live catalogue really holds about 731 heroes, "481 live records" is wrong, or it's a fixture-only number.
- Either way, a reader can't tell how many heroes exist, what a cold start costs, or whether CUJ 2's promise holds.

**Fix:** add a short "catalogue facts" paragraph that separates live counts from fixture counts (heroes, absent ids, highest id) and gives the expected first-cycle cost for each.

### 2. Major: `catalogue_loading` doesn't fit the lookup rules

**Where:** lines 79, 182–184, 191–199, 368.

**What the doc says:**
- CUJ 8 and its E2E test expect MCP to return `catalogue_loading` on an empty database.
- The Lookup rules say a cache miss before the catalogue is complete makes one live `/search` call, within the caller's share.
- The Failures table and the MCP error codes never list `catalogue_loading`.

**The problem:** a reader can't tell when MCP searches live and when it refuses with `catalogue_loading`. For example, is the trigger "no sweep has ever started", or "the heroes table is empty"?

**Fix:** add the rule to "Lookup rules", and add a row to the Failures table with its code, its retryable flag and its wording.

### 3. Major: the refresh cycle has no stated end

**Where:** lines 118, 154–161, 184.

**What the doc says:**
- The sweep runs when the oldest `fetched_at` is past the 7-day time-to-live.
- Line 161 says "a hero missing from a refresh keeps its old `fetched_at`".
- Step 3 only fetches ids that are *not* in `heroes`.

**The problem:**
- A hero the 8 strings miss is never refreshed. Its `fetched_at` stays past the time-to-live, so the sweep condition is true again right after each cycle.
- "Cycle", `cycle_started_at` and "until the sweep ends" (the negative cache) are never defined.
- A reader can't say what starts or ends a cycle, or how the sweep avoids re-running forever.

**Fix:**
- Define a cycle: what starts it, what `cycle_started_at` gates, and when it ends.
- Say whether the trigger uses `sweep_completed_at` rather than the oldest `fetched_at`.
- Say what happens to heroes that only the gap-fill reaches.

### 4. Major: the time-box terms are used but not explained

**Where:** lines 249, 296, 314, 334, 343–353; "floor" also at 246, 335, 342, 389.

**What the doc says:** it uses "the clock", "the stop" (3:25), "the floor", "cut triggers", "cut order and time triggers protect the stop", "a 75-minute Core block and a 60-minute host block", and "the approver".

**The problem:**
- These terms assume the reader knows this is a timed build with a fixed scope and an order for cutting things. Only the brief defines them.
- Steps 2–6 have no times, so a reader can't check the claim that "the tiers cost more than the schedule holds". That claim asks the approver for a decision.

**Fix:** add a short paragraph that defines the time box, the floor (R1–R3), the extras, the stop and the cut order. Give each step its time window, so the cost claim can be checked from this doc.

### 5. Major: "akabab" is never introduced

**Where:** lines 60, 156, 243, 302, 305.

**The problem:**
- The doc never says what akabab's dataset is: a third-party static copy of the same heroes, on GitHub, with images. Only the image URL hints at it.
- "The brief gives akabab the same budget" (lines 60 and 302) can't be understood without the brief. Does downloading from akabab count against the 500-a-day limit?
- The doc assumes, without saying so, that akabab's ids match superheroapi's ids. The image lookup depends on that.

**Fix:** add one sentence that defines akabab's dataset and how its ids relate to superheroapi's. Restate the budget point plainly, for example "the brief counts akabab downloads against the same budget".

### 6. Major: snapshot paging is described only in shorthand

**Where:** lines 249, 349.

**What the doc says:** "Snapshot paging (`snapshot=` plus `added_at`; the banner only while the catalogue is incomplete)".

**The problem:**
- It doesn't say what problem this solves: the sweep inserting rows while a person is paging.
- It doesn't say how `snapshot=` uses `added_at`.
- It doesn't say what "the banner" is or what it says.

**Fix:** give it two sentences, one on the problem and one on the mechanism, and give the banner's text.

### 7. Major: the squad contract leaves out `left_out_same_person`

**Where:** lines 216, 278.

**What the doc says:**
- The `build_squad` output gives `pool: {eligible, left_out_unknown, left_out_alignment}`.
- The Squad section says same-person exclusions are listed under `pool.left_out_same_person`, with example text.

**The problem:** a reader building the contract doesn't know which one is right.

**Fix:** add `left_out_same_person` to the table at line 216, and give its shape (a count, or a list of strings).

### 8. Nit: "warmer" vs the sweep

**Where:** lines 111, 148, 298.

**The problem:** the caller label "warmer" is never tied to `CatalogueSweep` or `SweepWorker`.

**Fix:** say "the sweep records its calls as `warmer`", or rename the label.

### 9. Nit: "the spike" isn't explained

**Where:** lines 257, 378, 382.

**The problem:** fixtures and `images-lg.json` come "from the spike", but the doc never says what the spike was (a pre-build exploration that saved live responses) or how many heroes the fixtures hold.

**Fix:** add one sentence. It also helps with finding 1.

### 10. Nit: goal ID prefixes aren't explained

**Where:** lines 34, 47–51.

**The problem:** the doc says "the first nine come from the brief", but doesn't say what the OPT- and X- prefixes mean (optional? added beyond the brief?).

**Fix:** add one line per prefix.

### 11. Nit: it's unclear who decided what

**Where:** lines 295–310, 318, 353, 391.

**The problem:** "Rejected by author" vs plain "Rejected", "set by the author", "the approver" and "overrule log" suggest that someone made recommendations the author overruled. No roles are given.

**Fix:** say who recommends, who overrules and who approves.

### 12. Nit: step 8's tier doesn't match the tier definition

**Where:** lines 316, 342.

**The problem:**
- The "high" tier is defined as including model-based tests, but step 8 is "high" with "No model test".
- Step 3 replaces "bounded model checking" with a "bounded counterexample search".

**Fix:** note both as deliberate exceptions to the definition at line 316.

### 13. Nit: smaller undefined or loose references

- `HeroView` (line 236) is never defined next to `HeroDto`.
- "The main trap" of enhanced navigation (lines 244 and 306) is never named.
- The negative cache (line 184) has no storage location: is it in memory per process, or in SQLite?
- The CUJ 1 row (line 72) leaves out the "· alignment" that line 235 adds.
- CUJ 5 says "one `get_hero` call", but an agent asking by name must first find the ids with `search_heroes`.
- "N of 732 ids checked" (line 73) ignores that `max_known_id` can grow beyond 732.

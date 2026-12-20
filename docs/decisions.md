# Decisions: where the author overruled the agent

Each line: date · the decision · what the agent had proposed.

*   2026-12-20 · A failing letter search is called once a cycle, then marked done; gap-fill fetches its heroes (at most 28 ids, for `a`). · The agent had aligned the step 6 property to the then-current rule, which retried a failing letter until the pause reached its 30-minute cap (up to 7 calls).
*   2026-12-20 · `max_known_id` is raised only by an answered probe or by a letter search hit at most 100 above it; higher ids in answers are stored but don't widen the range; a probe hit writes `invalid` rows for the probe ids it skipped. (Author chose option (a) after review round 1.) · The design had any id seen widen the range, which let one bad id make gap-fill walk toward it at the budget's pace.

# Hero lookup: say what a squad's "average" reason averages (addendum)

*   **Author:** Joe Luo
*   **Date:** 2026-12-22
*   **Status:** Approved by the author on 2026-12-22
*   **Amends:** [hero-lookup.md](hero-lookup.md), the last sentence of "Reasons" in step 9, and the end-to-end test counts, because CUJ 7 gets a second test (9 tests become 10). Everything else in that design stands.

--------------------------------------------------------------------------------

## What you are approving

**Core solution.** A squad member who holds none of the squad's best values gets a reason that names the stats averaged: "average 97 across combat and intelligence" instead of "average 97" ([rule](#the-rule)).

**System design.** One expression changes in `SquadBuilder`. The MCP tool passes the text on unchanged ([where it lives](#where-it-lives)).

**Mechanisms.** Stats appear in the order they were requested. All six read "across all six stats". A single stat reads "speed 60", because nothing is averaged ([rule](#the-rule)).

**Decided for you.** The wording for one and six stats, the order and joining of the names (see Mechanisms), and a second CUJ 7 end-to-end test, which takes the approved design's count from 9 to 10. All are cheap to change.

**Assumptions.** Nothing outside this repo reads the old wording.

**Surprises and traps.**

*   A member is picked for raising one of the squad's best values or, when nobody can, for the highest average ([step 9](hero-lookup.md#steps)). The reason doesn't say which, so a member added on average can still say "joint best": six of eight in one live squad of 10 (combat and intelligence). You chose to leave them ([non-goals](#non-goals)).
*   Three existing assertions pin the old text: property Q7 and two examples. Approving this approves changing them ([plan](#detailed-implementation-plan)).

**Open trade-offs.** None.

**Steps tiered high or above.** None.

## The Problem

`build_squad` gives each member a one-line reason. A member who holds the squad's best value in a chosen stat gets "combat 101, the squad's best" or "joint best". Everyone else gets "average 97", which doesn't say what was averaged. With one chosen stat it is also misleading: a live squad of 4 for combat gives three members "average 100", the average of one number.

The cost is confusion, not wrong data: the value itself is right.

## Goals

*   The "average" reason names the stats it covers.
*   It reads sensibly for one stat and for all six.
*   The approved design, the tests and the code agree.

## Non-Goals

*   Who is picked, and in what order.
*   The "the squad's best" and "joint best" reasons.
*   Saying why a member was picked. In a live squad of 10 for combat and intelligence (2026-12-22), eight members were added on average, and six of them say "joint best".
*   Rounding, and the result's fields.

## Critical User Journeys (CUJs)

### CUJ 7 (extended): an agent asks for a squad

*   **Given**: the catalogue is complete.
*   **When**: an agent calls `build_squad`, and a member of the result holds none of the squad's best values.
*   **Then**: that member's reason names the chosen stats its average covers, or gives the stat and value when one stat was chosen.

## Technical Plan (Architecture)

### The rule

The last sentence of "Reasons" in step 9 of `hero-lookup.md` becomes:

> Otherwise it gets "average {n} across {stats}", with n rounded half away from zero and the chosen stats in request order ("combat and intelligence"; "combat, intelligence and speed"), or "all six stats" when all six are chosen. With one chosen stat there is nothing to average, so it gets "{stat} {value}" (amended 2026-12-22, see `docs/decisions.md`).

| Stats chosen | Reason |
| --- | --- |
| 1 | `speed 60` |
| 2 | `average 97 across combat and intelligence` |
| 3 to 5 | `average 97 across combat, intelligence and speed` |
| 6 | `average 97 across all six stats` |

There is no comma before "and". The number is the member's own average over the chosen stats, as today.

**The text describes the number and never gives a cause.** Reasons are worked out after all the picks, so a member picked for raising a best value can lose it to a later member and end up with this reason. "Average 53 across speed, intelligence and combat" is true of that member. "Picked for the average" would not be.

### Where it lives

`SquadBuilder.Reason` in `src/Heroes.Core` is the only producer. `src/Heroes.Mcp/SquadTool.cs` puts the same string in the `reason` field and in the text line, and nothing in the repo parses it. No new type, setting or helper is needed.

## Alternatives Considered

*   **Make every reason say why the member was picked.** Rejected as out of scope: it means recording why each pick was made and rewriting the "best" reasons too.
*   **"average 60 across speed" for one stat.** Rejected: nothing is averaged, and it could be read as the squad's mean speed, which the result already reports separately as `per_stat.average`.
*   **List all six names.** Rejected: it makes the reason about 75 characters, on up to nine members of a squad of 10 (the maximum), and the names add nothing, since there are only six stats. It would save one branch and one test.
*   **Explain "average" in the tool description.** Rejected: the person reading the squad never sees it.

## Non-Functional Requirements

*   **Rollout:** the new text reaches an MCP client only after a new publish. Stop the MCP server, run `dotnet publish src/Heroes.Mcp -o publish/mcp`, then start it again; it runs from the publish folder, so Windows may refuse to replace its files while it is running.
*   **Rollback:** revert the commit and roll out the same way. No stored data changes.

## Open and contested

None.

## Detailed Implementation Plan

Test tiers (defined in dev-flow's test-rigor skill; at every tier property tests come first and every user journey gets an end-to-end test): basic = properties for the stated rules, examples, error cases and boundaries; standard = + invariants drafted beyond the stated rules; high = + model-based and mutation tests; critical = + bounded model checking; proven = + formal proof.

1.  **Change the reason.** Tier: standard, because it is a business rule in a pure function. No further invariant is needed: Q7 covers every stat count, and the existing squad properties cover the picks and determinism. In this order:
    1.  Write the end-to-end test below and show it failing.
    2.  Change property Q7 in `SquadBuilderPropertyTests.cs` to the new rule and show it failing. It takes the text apart instead of rebuilding it with the code's own join:
        *   one stat: the reason is exactly "{stat} {value}";
        *   otherwise it matches "average {n} across {rest}", with n checked as today (either rounding is accepted at exactly .5);
        *   six stats: the rest is exactly "all six stats";
        *   two to five: split the rest on " and " into exactly two parts, split the first part on ", ", and compare the names with the request's stats in order.
    3.  In `SquadBuilderExampleTests.cs`, change the two pinned examples and add the three new ones, and show them failing:

        | Case | Heroes | Expected |
        | --- | --- | --- |
        | Existing, line 27 | unchanged | `average 90 across speed and intelligence` |
        | Existing, line 37 | unchanged | `average 83 across speed and intelligence` |
        | `OPT_SQUAD_Reasons_OneStat_GivesTheStatAndValue` | speed 70 and 60; size 2 | second member: `speed 60` |
        | `OPT_SQUAD_Reasons_AllSixStats_SayAllSixStats` | one hero with 80 in every stat, one with 70; size 2 | second member: `average 70 across all six stats` |
        | `OPT_SQUAD_Reasons_AMemberPickedForABestThenBeaten_NamesTheStatsInRequestOrder` | size 4; speed, intelligence, combat. #41: 60, 60, 100. #42: 80, 80, 0. #43: 95, 0, 0. #44: 0, 95, 0 | picked in id order; #42: `average 53 across speed, intelligence and combat` |

        The examples' helper `H` fixes four stats at 50, so the last two cases build their heroes with `TestHeroes.Make`.
    4.  Change `SquadBuilder.Reason`. Compare the count with `Powerstats.Names.Length`, not a literal 6.
2.  **Update the documents.** Tier: basic; docs have no rule to state as a property. In this order:
    1.  In `hero-lookup.md`, replace the last sentence of "Reasons" with the one under [The rule](#the-rule).
    2.  In the same file, make the test counts true: "Each CUJ has at least one end-to-end (E2E) test"; "these 10 E2E tests"; "10 E2E tests: 7 for the floor" and "3 for the extras"; and a second CUJ 7 row in the test table, from [Journey Tests](#journey-tests).
    3.  Append to `docs/decisions.md`:

        > *   2026-12-22 · A squad member who holds none of the squad's best values gets "average {n} across {the chosen stats}" (was "average {n}"); all six read "across all six stats", and a single stat reads "{stat} {value}". · The old reason didn't say what was averaged. The tests that pinned the old wording (two squad examples and squad Q7) were changed with the design.

| File | Change | Why |
| --- | --- | --- |
| `src/Heroes.Core/Services/SquadBuilder.cs` | Modify | The only producer of the text |
| `tests/Heroes.Core.Tests/Services/SquadBuilderPropertyTests.cs` | Modify | Q7 and its comment state the old rule |
| `tests/Heroes.Core.Tests/Services/SquadBuilderExampleTests.cs` | Modify | Two assertions pin the old text; three cases have no example |
| `tests/Heroes.E2E/McpJourneyTests.cs` | Modify | The journey test |
| `docs/designs/hero-lookup.md` | Modify | The design wins over the code, so it must state the new rule and the right test counts |
| `docs/decisions.md` | Modify | Records the change and why the pinned tests changed |

### Verification Plan

*   **Build and tests:** a full `dotnet test`, green. No package is added.
*   **Unchanged behaviour:** every other squad test passes without edits, which covers the picks and the "best" reasons.

#### Journey Tests

| CUJ | End-to-end test | Entry point | Written in plan step |
| :-- | :-- | :-- | :-- |
| CUJ 7 (extended) | `E2E_CUJ7_Agent_Squad_AverageReasonNamesItsStats`: on the seeded catalogue, finds the members with no value equal to `per_stat.<stat>.best`. Of 10 heroes on combat then intelligence, they are exactly #637 `average 97 across combat and intelligence` and #278 `average 95 across combat and intelligence` (94.5 rounded). Of 4 on combat, they are exactly three, each `combat 100` | The MCP stdio server | 1 |

The existing `E2E_CUJ7_Agent_Squad_OneFullNameEach` only checks that a reason is not blank, so it stays green throughout.

--------------------------------------------------------------------------------

*Drafted with EGM*

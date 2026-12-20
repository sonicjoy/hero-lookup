# Hero lookup: A–Z index and trading cards (addendum)

*   **Author:** Joe Luo
*   **Date:** 2026-12-20
*   **Status:** Approved by the author on 2026-12-20, after two independent reviews (design; implementation readiness).
*   **Amends:** [hero-lookup.md](hero-lookup.md): goal R2.1 (page size), section "Web (Heroes.Web)", and CUJ 1. Everything else in that design stands: static SSR with no page script except the image `onerror`, `blazor.web.js` kept, pages never call the API, unknown never shown as 0, and X-DUP (every row shows name, full name, publisher and `#id`).

## The Problem

The web page works but reads as unfinished in a demo:

*   Each result is a `<details>` row. Opening one shows the full-size image first (Iron Man's is about 380 × 500 px), so the six appearance fields the brief asks for sit below the fold.
*   `app.css` is the Blazor template's leftover Bootstrap form rules, and the page links `Heroes.Web.styles.css`, which doesn't exist (a 404 in the console).
*   Browsing means paging through 37 pages of 20 rows, with no way to jump to a letter.

## Goals

*   **Browse by letter:** an A–Z bar; one letter's heroes on one page.
*   **Read a hero beside the list:** a row opens that hero's card on the right, and the list stays.
*   **A card that shows the brief's fields at a glance:** image, gender, race, height, weight, eye colour and hair colour, plus the six powerstats and the data age, in a trading-card layout.
*   **Keep every existing rule:** search, X-DUP row labels, unknown shown as unknown, "Oldest data on this page", "Same full name", the status line and not-found wording, no API calls, no script.

## Non-Goals

*   No client-side script, no render mode, no CSS framework or package.
*   No change to the search rule, the sweep, MCP (still 20 per page) or `/health`.
*   No copy of marvel.com's look or of any card game's frames, symbols or fonts: only the A–Z index pattern and a generic trading-card layout.

## Technical Plan

### Parameters

One page, `/`, with four optional query parameters:

| Parameter | Valid values | Invalid or blank |
| --- | --- | --- |
| `q` | Name search, as today | Blank or whitespace-only counts as absent |
| `letter` | `a`–`z` (either case), or `0` for the "#" group | Ignored |
| `page` | Whole number, 100 rows a page | Page 1, as today |
| `open` | A positive whole number (a hero id) | Ignored |

*   **Which list shows:** with `q`, every match across letters (the search rule as today, including a query that normalises to empty listing everyone). Without `q`, the `letter` list; with neither, the letter `a`.
*   **Links, each kind its own rule.** Parameters are written in the order `q`, `letter`, `page`, `open`, leaving out absent ones:

| Link | Sets | Keeps | Drops |
| --- | --- | --- | --- |
| Letter in the bar | `letter` | `open` | `q`, `page` |
| A row, or an alias in "Same full name" | `open`, and the fragment `#card` | `q`, `letter`, `page` | — |
| Previous / Next / "Go to page 1" | `page` (always written) | `q`, `letter`, `open` | — |
| Search form (GET) | `q` only | — | everything else |

*   The existing paging link format (`/?q=bat&page=1`) is unchanged for a search.

### Letter rule (Heroes.Core)

*   A hero's group is the first character of `name_norm` when it is `a`–`z`. **Anything else** (a digit, a non-ASCII letter that `NormaliseName` kept, or an empty `name_norm`) is the "#" group, `0` in the URL. So every hero is in exactly one group, and the group counts add up to the catalogue's size.
*   **Repository** (`IHeroRepository`, `SqliteHeroRepository`):
    *   `Task<(IReadOnlyList<Hero> Heroes, int Total)> SearchByLetterAsync(char group, int offset, int limit, CancellationToken ct = default)`, where `group` is `'a'`–`'z'` or `'0'`; ordered as search is (`name COLLATE NOCASE, name, id`).
    *   `Task<IReadOnlyDictionary<char, int>> LetterCountsAsync(CancellationToken ct = default)`: one `GROUP BY` with the same `CASE` expression, so the two can't disagree.
*   **Service** (`HeroService`):
    *   `SearchAsync(query, page, pageSize = PageSize)` and `ListByLetterAsync(char group, int page, int pageSize)` return `HeroPage`, which gains a `PageSize` field; `NextPage` uses it. `PageSize` stays 20 for MCP; Web passes `WebPageSize = 100`.
    *   `LetterCountsAsync()` passes the repository's counts through.

### Page states

*   **Status line, "Oldest data on this page" and the not-found text:** as today. The list rows are full `Hero` records, so the oldest `fetched_at` is still known.
*   **An empty letter:** "No heroes under B." The bar shows letters with 0 heroes as plain text, not links (on an empty catalogue, every letter is plain text and the not-found wording applies as today).
*   **A page past the end:** as today: "Page n is past the last page (m). Go to page 1".
*   **`open` names an id that isn't stored:** the card panel says "No hero #n in the cache", and adds the loading or failed-ids note from `StatusText.NotFound` when that applies. The list still shows.
*   **`open` names a hero outside the current list:** its card shows; no row is highlighted.

### Layout

```
+------------------------------------------------------------------+
| Hero lookup                       [ Search by name      ] [Search] |
| Catalogue: 732 heroes, updated … (today).                          |
| # A B C D E F G H I J K L M N O P Q R S T U V W X Y Z              |
+---------------------------------------+--------------------------+
| A                                     |  +--------------------+  |
| Oldest data on this page: …           |  | Iron Man      #346 |  |
| A-Bomb, Richard Milhouse Jones,       |  | [   art   box    ] |  |
|   Marvel Comics, #1                   |  | good · Marvel Comics| |
| Abe Sapien, Abraham Sapien, …, #2     |  | Tony Stark         |  |
| …                                     |  | Gender Male  Race… |  |
| Page 1 of 1 (59 heroes)               |  | INT 100  STR 85 …  |  |
|                                       |  | Data from … (today)|  |
+---------------------------------------+--------------------------+
```

*   **Letter bar:** `<nav aria-label="Letters">`; the current letter has `aria-current="page"`. No current letter while searching.
*   **List:** a large letter heading (or "Results for …" when searching), "Oldest data on this page", then an `<ol>` of rows in a CSS grid (2 columns wide, 1 narrow). Each row is `<a class="hero-row" id="hero-{id}">` whose text is `Hero.Label` ("Name, Full name, Publisher, #id", X-DUP). The open hero's row has `aria-current="true"`.
*   **Card panel:** `<section id="card" aria-label="Hero card">`, sticky on screens at least 900 px wide and 700 px tall. With no `open`, it says "Choose a hero to see their card." (hidden under 900 px). Under the card, "Back to list" links to `#hero-{id}`, so the reader's place is kept after the full page load.
*   **Narrow screens (under 900 px):** the card panel comes first, above the list.

### The card (`HeroCard`, restyled)

`<article class="hero-card" aria-labelledby="hero-name-{id}">`, shaped like a collectible fantasy card (the author's reference: borderless Magic cards). The structure follows that genre: full-bleed art with the name bar laid over the top, a banner type line across the middle, a dark text box below, a corner badge, and a small footer. Colours, fonts and shapes are this project's own: no Magic frame, mana or set symbols, or Wizards of the Coast marks. Top to bottom:

1.  **Name bar:** the name (`id="hero-name-{id}"`) and `#id`.
2.  **Art box:** the akabab image or the placeholder ("No image available"), filling the card's width and about 320 px tall, `object-fit: cover`, with the name bar over its top edge. The `onerror` fallback is unchanged.
3.  **Type line:** alignment and publisher as visible text ("good · Marvel Comics"); an unknown part reads "Unknown".
4.  **Text box:** the full name, then the existing six-entry `<dl>`, in this order: Gender, Race, Height, Weight, Eye colour, Hair colour; unknown reads "Unknown". (Unchanged markup, so tests that read the `<dt>` entries keep working.)
5.  **Corner badge:** "STR/DUR" (for example "85/100"), placed like a card's power/toughness box; an unknown side reads "–". The badge repeats two values from the stats box, so it adds no rule.
6.  **Stats box:** `<dl class="stats">` with `<abbr title="Intelligence">INT</abbr>`, STR, SPD, DUR, POW, COM. An unknown stat shows "–" followed by visually hidden text "unknown". Never 0.
7.  **Footer:** the existing `.age` line ("Data from … UTC (n days old)") and "Same full name: …", where each alias is a link (see Links).
*   **Frame colour by alignment** (good, bad, neutral; unknown uses neutral grey). The alignment is always written in the type line too.

### Styling

*   `app.css` is replaced by about 120 lines of plain CSS: system font, page width, letter bar, grid, card. Nothing from the template stays.
*   The `Heroes.Web.styles.css` link is removed from `App.razor`.
*   **On script:** every navigation is a plain `<a href>` or a GET form. `blazor.web.js` may intercept them for enhanced navigation; the page works the same without it.

### Goal R2.1, amended

| ID | Requirement | Measure |
| --- | --- | --- |
| R2.1 | A list of heroes with search, paging and an A–Z index | Search by name over the cache, or browse by first letter; Web shows 100 rows a page, MCP 20 |

### CUJ 1, amended

| # | Given | When | Then |
| --- | --- | --- | --- |
| 1 | The catalogue is complete | A person searches "batman", then opens #70 | The rows include "Batman, Terry McGinnis, DC Comics, #69" and "Batman, Bruce Wayne, DC Comics, #70". The card shows the image, the type line, the 6 appearance fields ("Unknown" where null), the 6 stats ("–" where null) and "Data from … UTC (n days old)". No request is reserved |

## Tests that change

These assertions change with this design; the assertion keeps its meaning, only where it looks changes:

| Test | Change |
| --- | --- |
| `HeroCardTests.R2_1_XDUP_EveryRow_CarriesItsId_AndSameNamesDifferBeyondTheId` | Selects `a.hero-row` instead of `details.hero-row > summary`; same label assertions |
| `HeroCardTests.R2_1_RowSummary_OmitsUnknownParts` | Selects `a.hero-row`; same expected text |
| `WebJourneyTests.E2E_CUJ1_SearchBatman_ShowsBothLabelled_NoApiCall` | Rows from `a.hero-row`; the card from `/?q=batman&open=69` in `#card .hero-card`; same field, image and age assertions, plus the stats box |

| `WebJourneyTests.E2E_CUJ3_…` (budget spent) | Rows from `a.hero-row` instead of `details.hero-row > summary`; same assertion (missed in review, found while building) |
| `HeroCardTests.Render` (helper) | Passes `SameFullName` and `Now` only to `HeroCard`, since `HeroRow` no longer takes them; no assertion changes |

Every other existing test keeps its assertions. `HeroRow.razor` stays, now rendering the row link.

## Alternatives Considered

*   **A side panel filled by script.** Rejected by the design's no-script rule, and it would need a JSON endpoint.
*   **Keep `<details>` rows and only style them.** Smaller, but the image still pushes the fields down, and there is no browsing by letter.
*   **A separate `/heroes/{id}` page.** Loses the list beside the card; `open` gives the same shareable link.
*   **Link all 27 letters and drop the counts.** One query fewer, but empty letters would lead to empty pages. Kept the counts.

## Detailed Implementation Plan

Test tiers (defined in dev-flow's test-rigor skill): basic = examples, error cases and boundaries; standard = + property tests; high = + model-based and mutation tests; critical = + bounded model checking; proven = + formal proof.

1.  **Letter rule** (repository and service methods above, `HeroPage.PageSize`). — standard: a rule over all names. Properties (CsCheck, pinned seed, names including digits, non-ASCII letters and punctuation-only): a group's list is exactly the heroes in that group, in search order; the groups partition the catalogue; the counts equal the list totals and add up to the total; paging with size 100 covers each group once. Examples: `0` for a digit, a non-ASCII first letter and an empty `name_norm`; an empty group; `SearchAsync` with the default page size is unchanged (MCP).
2.  **Page** (`Home.razor`, `HeroRow.razor`, `HeroCard.razor`, `App.razor`, `app.css`). — basic: layout and wiring. AngleSharp examples: default letter `a`; letter bar links, plain-text empty letters, `aria-current`; `q` over `letter`; each link kind's `href` per the Links table; `open` card fields, type line, stats with "–", bad and missing `open`; "Back to list" target; no `<script>` besides `blazor.web.js`. The three changed tests above, then CUJ 1's E2E test, red first.
3.  **Docs:** README's web section; `docs/decisions.md` line; base design's R2.1, CUJ 1 and Web section point here; NEXT.md drops the `open=` permalink item.

| File | Change |
| --- | --- |
| `src/Heroes.Core/Storage/IHeroRepository.cs`, `SqliteHeroRepository.cs` | `SearchByLetterAsync`, `LetterCountsAsync` |
| `src/Heroes.Core/Services/HeroService.cs` | `pageSize` parameter, `ListByLetterAsync`, `LetterCountsAsync`, `WebPageSize`, `HeroPage.PageSize` |
| `src/Heroes.Web/Components/Pages/Home.razor` | Parameters, links, letter bar, two-column layout, card panel |
| `src/Heroes.Web/Components/HeroRow.razor` | Row link with `Hero.Label` |
| `src/Heroes.Web/Components/HeroCard.razor` | Trading-card markup around the existing `<dl>` |
| `src/Heroes.Web/Components/App.razor` | Remove the `styles.css` link |
| `src/Heroes.Web/wwwroot/app.css` | Replaced |
| `tests/Heroes.Core.Tests/…`, `tests/Heroes.Web.Tests/…`, `tests/Heroes.E2E/WebJourneyTests.cs` | Tests above |
| `README.md`, `NEXT.md`, `docs/decisions.md`, `docs/designs/hero-lookup.md` | Docs |

## Risks

*   **Three existing tests change where they look** (listed above). That is this design change, approved by the author, not a weakened test.
*   **Web and MCP page sizes differ** (100 rows vs 20 records). Stated in the README.

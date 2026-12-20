# SuperHero API spike

Run at 2026-12-20 13:39 GMT Standard Time.

## superheroapi.com calls

9 calls on your token, 7 s apart, plus 1 call with a deliberately wrong token.

| Fixture | Path | HTTP | ms | `response` | Results | Notes |
| --- | --- | --- | --- | --- | --- | --- |
| id_1_full | `/1` | 200 | 1543 | success |  |  |
| id_69_batman | `/69` | 200 | 1234 | success |  |  |
| id_1_powerstats | `/1/powerstats` | 200 | 1280 | success |  |  |
| search_batman | `/search/batman` | 200 | 1262 | success | 3 |  |
| search_spid | `/search/spid` | 200 | 1295 | success | 12 |  |
| search_a | `/search/a` | 200 | 840 | success | 481 |  |
| search_no_match | `/search/zzqxv` | 200 | 1258 | error |  | character with given name not found |
| id_0_invalid | `/0` | 200 | 1286 | error |  | invalid id |
| id_99999_invalid | `/99999` | 200 | 847 | error |  | invalid id |
| bad_token | `/1` | 200 | 1559 | error |  | access denied |

### What the calls show

- `search_no_match`: HTTP 200 with error body `character with given name not found` — **error inside a 200, so check `response` on every call**
- `id_0_invalid`: HTTP 200 with error body `invalid id` — **error inside a 200, so check `response` on every call**
- `id_99999_invalid`: HTTP 200 with error body `invalid id` — **error inside a 200, so check `response` on every call**
- `bad_token`: HTTP 200 with error body `access denied` — **error inside a 200, so check `response` on every call**
- `/search/a` returned **481 heroes**; 59 start with A, 422 only contain it. So search is a substring match
- Partial name `spid`: 12 results
- No rate-limit headers on any response: the 10/min and 500/day budget is ours to enforce
- Powerstats come back as ['str']: `{'intelligence': '38', 'strength': '100', 'speed': '17', 'durability': '80', 'power': '24', 'combat': '64'}`
- Height `["6'8", '203 cm']`, weight `['980 lb', '441 kg']` (imperial, metric pairs)
- `id` is a str: `'1'`
- Image URL host: `https://www.superherodb.com/pictures2/portraits/10/100/10060`

## akabab dataset

Loaded in 1024 ms. Note: akabab is a cleaned copy, so the live API may differ (compare `id_69_batman`).

| Check | Result |
| --- | --- |
| Heroes | 563 |
| Powerstats outside 0–100 | 2 [('Ares', 'combat', 101), ('Stardust', 'durability', 110)] |
| Id range | 1–731 |
| Ids missing in that range | 168 (first: [9, 16, 19, 21, 22, 27, 33, 46, 47, 50]) |
| Duplicate names | 8 (e.g. {'Angel': 2, 'Atlas': 2, 'Batman': 2, 'Black Canary': 2, 'Captain Marvel': 2, 'Firestorm': 2}) |
| Names with dots, apostrophes, brackets etc. | 3 (e.g. ['Bling!', 'James T. Kirk', "Ra's Al Ghul"]) |
| Unknown height (metric) | 110 |
| Unknown weight (metric) | 126 |
| Unknown gender | 15 |
| Unknown race | 164 |
| Unknown eye colour | 80 |
| Unknown hair colour | 83 |
| Heroes with no powerstats at all | 0 |
| Heroes missing at least one powerstat | 0 |
| Alignment values | {'good': 367, 'bad': 166, '-': 6, 'neutral': 24} |
| Gender values | {'Male': 396, 'Female': 152, '-': 15} |
| Height/weight not in 'N cm' / 'N kg' form | ['108.0 meters', '15.2 meters', '16 tons', '18 tons', '2 tons', '30.5 meters', '304.8 meters', '4 tons', '58 tons', '61.0 meters', '62.5 meters', '9,000 tons', '90,000 tons'] |

## akabab .backup/images/lg

667 files listed (the GitHub API caps a folder listing at 1000).

| Check | Result |
| --- | --- |
| Files not matching `[id]-[name].jpg` | 1 ['no-portrait.jpg'] |
| Heroes with no image file | 6 (first: [288, 369, 461, 475, 568, 582]) |
| Ids with more than one file | 0 {} |
| Files a naive `lower + spaces→-` slug of the name would miss | 1 |

Examples where the naive slug misses (name → guess → actual file):

- `Ra's Al Ghul` → `538-ra's-al-ghul.jpg` → `538-ras-al-ghul.jpg`

Safer: build an id → filename index from this listing (or match on the `[id]-` prefix) and fall back to a placeholder.

Raw URL check:

- `1-a-bomb.jpg`: HTTP 200, image/jpeg, 420 ms 
- `10-agent-bob.jpg`: HTTP 200, image/jpeg, 250 ms 
- `538-ras-al-ghul.jpg`: HTTP 200, image/jpeg, 604 ms 


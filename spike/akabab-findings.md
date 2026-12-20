# akabab all.json: spike findings

Source: akabab/superhero-api `all.json` (563 heroes), analysed 20 Dec 2026. The live SuperHero API still needs checking with `spike_superhero.py`.

## Coverage

- 563 heroes, ids 1–731, 168 ids missing. Every hero here has all six powerstats, so akabab looks like the subset with complete stats. The live API's other ~168 heroes are probably the ones with `"null"` stats.
- 8 duplicate names: Angel (23, 24), Atlas (48, 49), Batman (69, 70), Black Canary (97, 98), Captain Marvel (156, 157), Firestorm (260, 261), Nova (496, 497), Toxin (671, 672). The id is the key; the UI needs to tell them apart (publisher or full name).

## Values the mapper must handle

| Field | Unknown or odd values |
| --- | --- |
| Height (metric) | 110 unknown (`-`, `0 cm`); metres for giants (`61.0 meters`, `108.0 meters`); one wrong unit (Dagger, id 198: `"0 kg"` as height) |
| Weight (metric) | 126 unknown (`0 kg`); tons for giants (`18 tons`, `90,000 tons` with a thousands comma) |
| Height (imperial) | mixed forms: `6'8`, `10'`, `0'25`, `200`, `-` |
| Race | 164 `null` |
| Eye / hair colour | 80 / 83 `-` |
| Gender | 15 `-` |
| Alignment | 6 `-` (plus good 367, bad 166, neutral 24) |
| Publisher | 6 `null`, 5 empty string |
| Powerstats | integers 0–110: Ares combat 101, Stardust durability 110. Not capped at 100 |

Parse metric values by unit (cm, meters, kg, tons), strip thousands commas, treat `-`, `null`, empty and `0 cm`/`0 kg` as unknown.

## Images

- The brief's folder is really `.backup/images/lg/`: images sit in a size subfolder, e.g. `.backup/images/lg/114-bling!.jpg`. `api/images/{xs,sm,md,lg}/` holds the same names, resized, also on the jsDelivr CDN.
- The brief's rule (`[id]-[name].jpg`, lower case, spaces to hyphens) matches akabab's `slug` for 562 of 563 heroes. Punctuation stays: `114-bling!.jpg` and `353-james-t.-kirk` are real names. The one miss is Ra's Al Ghul: the brief's rule gives `538-ra's-al-ghul`, but both folders have `538-ras-al-ghul.jpg` (akabab commit: "fix ras-al-gul slug and file names"). Rule that fits all 563: lower case, spaces to hyphens, drop apostrophes. Simplest: use the `slug` field.
- **Corrected 20 Dec after the live spike:** `.backup/images/lg` holds 666 hero files (plus `no-portrait.jpg`), not just akabab's 563. 666 of ids 1–732 have a file; 66 don't. Of the 113 live-API heroes that akabab dropped (seen in `/search/a`), 74 have an image. Only 6 akabab heroes lack one (288, 369, 461, 475, 568, 582). The earlier claim that the folders skip akabab's missing ids was wrong.
- So use the folder listing, not a slug rule: commit `backup_images_listing.json` as an id → filename index (no budget cost, no slugging of names akabab never had) and fall back to the placeholder for ids not in it.
- URL-encode the filename (`!`, `.`) when building the image URL. Raw URLs checked: `1-a-bomb.jpg`, `538-ras-al-ghul.jpg` serve `image/jpeg`.

## Live SuperHero API (spike run 20 Dec, fixtures in `spike-output/fixtures/superheroapi/`)

- **Search returns full records** (powerstats, appearance, biography, image) and is a substring match: `/search/a` gave 481 heroes in one call, ids 1–732. A few one-letter searches load the catalogue with details in about 10 requests.
- **Every error is HTTP 200** with `{"response":"error","error":...}`: `character with given name not found`, `invalid id` (for 0 and 99999), `access denied` (bad token). Check `response` on every call; treat `access denied` as a config fault that stops calls, not a missing hero.
- **All values are strings**: `id: "1"`, powerstats `"38"`; 110 of the 481 have `"null"` stats.
- **No rate-limit headers**: the 10/min and 500/day budget is ours to enforce.
- Latency about 0.8–1.6 s per call; set the client timeout with that in mind.

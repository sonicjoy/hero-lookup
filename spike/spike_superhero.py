#!/usr/bin/env python3
"""
Spike: SuperHero API (superheroapi.com) + akabab dataset.

Answers, with real responses saved as test fixtures:
  1. What do success and error responses look like (incl. HTTP 200 error bodies)?
  2. Does search match partially / by single letter, and how many heroes per request?
  3. Are there rate-limit headers?
  4. What data oddities must the mapper handle ("null", "-", "0 cm", duplicate names)?
  5. Do akabab .backup/images names match [id]-[name].jpg cleanly?

Budget: at most 10 calls to superheroapi.com, spaced 7 s apart (< 10/min).
akabab and GitHub calls do not touch the superheroapi.com budget.

Usage (stdlib only, Python 3.9+):
  export SUPERHERO_TOKEN=...      # Windows PowerShell: $env:SUPERHERO_TOKEN="..."
  python spike_superhero.py [--out spike-output] [--skip-api]

The token is never printed or saved: every URL and body is redacted before it
is logged or written.
"""
from __future__ import annotations

import argparse
import collections
import getpass
import json
import os
import re
import sys
import time
import urllib.error
import urllib.request
from pathlib import Path

API_BASE = "https://superheroapi.com/api"
AKABAB_ALL = "https://akabab.github.io/superhero-api/api/all.json"
GH_IMAGES_LIST = "https://api.github.com/repos/akabab/superhero-api/contents/.backup/images/lg"
RAW_IMAGE = "https://raw.githubusercontent.com/akabab/superhero-api/master/.backup/images/lg/{file}"
SPACING_SECONDS = 7.0  # keeps us under 10 requests/minute
UA = "fintel-spike/0.1 (+local test)"

# (fixture name, path after /api/{token}, what it tells us)
API_CALLS = [
    ("id_1_full", "/1", "Full record shape; the first id"),
    ("id_69_batman", "/69", "A well-known hero; compare with akabab id 69"),
    ("id_1_powerstats", "/1/powerstats", "Section endpoint shape"),
    ("search_batman", "/search/batman", "Several results; duplicate names"),
    ("search_spid", "/search/spid", "Does search match a partial name?"),
    ("search_a", "/search/a", "Single letter: how many heroes per request?"),
    ("search_no_match", "/search/zzqxv", "Error shape for no results (HTTP 200?)"),
    ("id_0_invalid", "/0", "Error shape for an invalid id"),
    ("id_99999_invalid", "/99999", "Error shape for an id out of range"),
]
BAD_TOKEN_CALL = ("bad_token", "/1", "Error shape for a bad token")

UNKNOWN_STRINGS = {"null", "-", "", "0 cm", "0 kg", "0", "none"}
RATE_HEADER_HINTS = ("rate", "limit", "remaining", "retry", "quota", "x-ratelimit")


class Redactor:
    def __init__(self, secret: str | None):
        self.secret = secret

    def __call__(self, text: str) -> str:
        if self.secret:
            text = text.replace(self.secret, "<TOKEN>")
        return text


def http_get(url: str, redact: Redactor, timeout: float = 15.0, method: str = "GET"):
    """Returns (status, headers dict, body text, duration ms, error text)."""
    req = urllib.request.Request(url, method=method, headers={"User-Agent": UA, "Accept": "application/json"})
    started = time.perf_counter()
    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            body = resp.read().decode("utf-8", errors="replace") if method == "GET" else ""
            return resp.status, dict(resp.headers.items()), body, _ms(started), None
    except urllib.error.HTTPError as e:
        body = e.read().decode("utf-8", errors="replace") if e.fp else ""
        return e.code, dict(e.headers.items()) if e.headers else {}, body, _ms(started), None
    except Exception as e:  # timeouts, DNS, TLS: report, never crash the spike
        return None, {}, "", _ms(started), redact(f"{type(e).__name__}: {e}")


def _ms(started: float) -> int:
    return int((time.perf_counter() - started) * 1000)


def parse_json(text: str):
    try:
        return json.loads(text)
    except Exception:
        return None


def write_json(path: Path, data) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


def scrub(obj, redact: Redactor):
    """Redact the token anywhere inside a JSON value."""
    return json.loads(redact(json.dumps(obj, ensure_ascii=False)))


# ---------------------------------------------------------------- superheroapi.com

def run_api(token: str, out: Path, report: list[str]) -> dict:
    redact = Redactor(token)
    results = {}
    calls = API_CALLS + [BAD_TOKEN_CALL]
    report.append("## superheroapi.com calls\n")
    report.append(f"{len(API_CALLS)} calls on your token, {SPACING_SECONDS:.0f} s apart, plus 1 call with a deliberately wrong token.\n")
    report.append("| Fixture | Path | HTTP | ms | `response` | Results | Notes |")
    report.append("| --- | --- | --- | --- | --- | --- | --- |")
    for i, (name, path, purpose) in enumerate(calls):
        if i:
            time.sleep(SPACING_SECONDS)
        use_token = "not-a-real-token-123" if name == "bad_token" else token
        url = f"{API_BASE}/{use_token}{path}"
        status, headers, body, ms, err = http_get(url, redact)
        data = parse_json(body)
        rate_headers = {k: v for k, v in headers.items() if any(h in k.lower() for h in RATE_HEADER_HINTS)}
        fixture = {
            "request": {"path": f"/api/<TOKEN>{path}", "purpose": purpose},
            "status": status,
            "duration_ms": ms,
            "headers": {k: redact(v) for k, v in headers.items()},
            "rate_limit_headers": rate_headers,
            "transport_error": err,
            "body": scrub(data, redact) if data is not None else redact(body[:2000]),
        }
        write_json(out / "fixtures" / "superheroapi" / f"{name}.json", fixture)
        results[name] = fixture
        resp_field = data.get("response") if isinstance(data, dict) else None
        n_results = len(data.get("results", [])) if isinstance(data, dict) and isinstance(data.get("results"), list) else ""
        notes = err or (data.get("error") if isinstance(data, dict) and data.get("error") else "")
        if rate_headers:
            notes = (notes + " · rate headers: " + ", ".join(rate_headers)).strip(" ·")
        report.append(f"| {name} | `{path}` | {status} | {ms} | {resp_field} | {n_results} | {redact(str(notes))} |")
        print(f"  {name:<18} HTTP {status}  {ms} ms  {resp_field or ''} {n_results}", flush=True)
    report.append("")
    report.extend(api_findings(results))
    return results


def api_findings(r: dict) -> list[str]:
    lines = ["### What the calls show\n"]
    def body(n):
        return (r.get(n) or {}).get("body")
    # Errors returned with HTTP 200?
    for n in ("search_no_match", "id_0_invalid", "id_99999_invalid", "bad_token"):
        f = r.get(n) or {}
        b = f.get("body")
        if isinstance(b, dict) and b.get("response") == "error":
            lines.append(f"- `{n}`: HTTP {f.get('status')} with error body `{b.get('error')}`"
                         + (" — **error inside a 200, so check `response` on every call**" if f.get("status") == 200 else ""))
        else:
            lines.append(f"- `{n}`: HTTP {f.get('status')}, body not the usual error shape (see fixture)")
    # Search breadth
    a = body("search_a")
    if isinstance(a, dict) and isinstance(a.get("results"), list):
        names = [x.get("name", "") for x in a["results"]]
        starts = sum(1 for x in names if x.lower().startswith("a"))
        lines.append(f"- `/search/a` returned **{len(names)} heroes**; {starts} start with A, "
                     f"{len(names) - starts} only contain it. So search is a substring match"
                     if starts < len(names) else f"- `/search/a` returned **{len(names)} heroes**, all starting with A")
    spid = body("search_spid")
    if isinstance(spid, dict):
        lines.append(f"- Partial name `spid`: {len(spid.get('results', []))} results"
                     if spid.get("response") == "success" else "- Partial name `spid`: no results, so search needs whole words")
    # Rate-limit headers anywhere?
    any_rate = {n: f["rate_limit_headers"] for n, f in r.items() if f.get("rate_limit_headers")}
    lines.append(f"- Rate-limit headers seen: {any_rate}" if any_rate else "- No rate-limit headers on any response: the 10/min and 500/day budget is ours to enforce")
    # Types: are powerstats strings?
    full = body("id_1_full")
    if isinstance(full, dict) and "powerstats" in full:
        ps = full["powerstats"]
        types = sorted({type(v).__name__ for v in ps.values()})
        lines.append(f"- Powerstats come back as {types}: `{ps}`")
        ap = full.get("appearance", {})
        lines.append(f"- Height `{ap.get('height')}`, weight `{ap.get('weight')}` (imperial, metric pairs)")
        lines.append(f"- `id` is a {type(full.get('id')).__name__}: `{full.get('id')!r}`")
        lines.append(f"- Image URL host: `{(full.get('image') or {}).get('url', '')[:60]}`")
    lines.append("")
    return lines


# ---------------------------------------------------------------- akabab dataset

def is_unknown(v) -> bool:
    return v is None or (isinstance(v, str) and v.strip().lower() in UNKNOWN_STRINGS)


def run_akabab(out: Path, report: list[str]) -> list[dict]:
    redact = Redactor(None)
    status, _, body, ms, err = http_get(AKABAB_ALL, redact, timeout=30)
    heroes = parse_json(body) if status == 200 else None
    report.append("## akabab dataset\n")
    if not isinstance(heroes, list):
        report.append(f"Could not load all.json: HTTP {status} {err or ''}\n")
        return []
    write_json(out / "fixtures" / "akabab" / "all.json", heroes)
    ids = sorted(h["id"] for h in heroes)
    missing = sorted(set(range(1, ids[-1] + 1)) - set(ids))
    names = collections.Counter(h["name"] for h in heroes)
    dupes = {n: c for n, c in names.items() if c > 1}
    odd_names = sorted({h["name"] for h in heroes if re.search(r"[^A-Za-z0-9 \-]", h["name"])})

    def count_unknown(get):
        return sum(1 for h in heroes if is_unknown(get(h)))

    stats = ["intelligence", "strength", "speed", "durability", "power", "combat"]
    no_stats = sum(1 for h in heroes if all(is_unknown(h["powerstats"].get(s)) for s in stats))
    some_stats = sum(1 for h in heroes if any(is_unknown(h["powerstats"].get(s)) for s in stats))
    out_of_range = sorted(
        (h["name"], s, h["powerstats"][s]) for h in heroes for s in stats
        if isinstance(h["powerstats"].get(s), (int, float)) and not 0 <= h["powerstats"][s] <= 100)
    rows = [
        ("Heroes", len(heroes)),
        ("Powerstats outside 0–100", f"{len(out_of_range)} {out_of_range[:8]}"),
        ("Id range", f"{ids[0]}–{ids[-1]}"),
        ("Ids missing in that range", f"{len(missing)} (first: {missing[:10]})"),
        ("Duplicate names", f"{len(dupes)} (e.g. {dict(list(dupes.items())[:6])})"),
        ("Names with dots, apostrophes, brackets etc.", f"{len(odd_names)} (e.g. {odd_names[:8]})"),
        ("Unknown height (metric)", count_unknown(lambda h: (h["appearance"].get("height") or [None, None])[1])),
        ("Unknown weight (metric)", count_unknown(lambda h: (h["appearance"].get("weight") or [None, None])[1])),
        ("Unknown gender", count_unknown(lambda h: h["appearance"].get("gender"))),
        ("Unknown race", count_unknown(lambda h: h["appearance"].get("race"))),
        ("Unknown eye colour", count_unknown(lambda h: h["appearance"].get("eyeColor"))),
        ("Unknown hair colour", count_unknown(lambda h: h["appearance"].get("hairColor"))),
        ("Heroes with no powerstats at all", no_stats),
        ("Heroes missing at least one powerstat", some_stats),
        ("Alignment values", dict(collections.Counter(h["biography"].get("alignment") for h in heroes))),
        ("Gender values", dict(collections.Counter(h["appearance"].get("gender") for h in heroes))),
    ]
    heights = collections.Counter(h["appearance"]["height"][1] for h in heroes if h["appearance"].get("height"))
    weights = collections.Counter(h["appearance"]["weight"][1] for h in heroes if h["appearance"].get("weight"))
    odd_units = sorted({v for v in list(heights) + list(weights)
                        if isinstance(v, str) and not re.fullmatch(r"\d+ (cm|kg)", v)})
    rows.append(("Height/weight not in 'N cm' / 'N kg' form", odd_units[:15]))
    report.append(f"Loaded in {ms} ms. Note: akabab is a cleaned copy, so the live API may differ (compare `id_69_batman`).\n")
    report.append("| Check | Result |\n| --- | --- |")
    report.extend(f"| {k} | {v} |" for k, v in rows)
    report.append("")
    return heroes


def run_images(heroes: list[dict], out: Path, report: list[str]) -> None:
    redact = Redactor(None)
    report.append("## akabab .backup/images/lg\n")
    status, _, body, ms, err = http_get(GH_IMAGES_LIST, redact, timeout=30)
    listing = parse_json(body) if status == 200 else None
    if not isinstance(listing, list):
        report.append(f"Could not list the folder via the GitHub API: HTTP {status} {err or ''}. "
                      "(Unauthenticated GitHub API allows 60 requests/hour.)\n")
        return
    files = [x["name"] for x in listing if x.get("type") == "file"]
    write_json(out / "fixtures" / "akabab" / "backup_images_listing.json", files)
    pattern = re.compile(r"^(\d+)-(.+)\.jpg$")
    by_id = {}
    nonmatching = []
    for f in files:
        m = pattern.match(f)
        if m:
            by_id.setdefault(int(m.group(1)), []).append(f)
        else:
            nonmatching.append(f)
    hero_ids = {h["id"]: h for h in heroes}
    no_image = sorted(set(hero_ids) - set(by_id))
    several = {k: v for k, v in by_id.items() if len(v) > 1}

    def naive_slug(name: str) -> str:
        return name.lower().replace(" ", "-")

    # Does "[id]-[name].jpg" with a naive slug of the name find the file?
    misses = []
    for hid, flist in by_id.items():
        h = hero_ids.get(hid)
        if not h:
            continue
        guess = f"{hid}-{naive_slug(h['name'])}.jpg"
        if guess not in flist:
            misses.append((h["name"], guess, flist[0]))
    report.append(f"{len(files)} files listed (the GitHub API caps a folder listing at 1000).\n")
    report.append("| Check | Result |\n| --- | --- |")
    report.append(f"| Files not matching `[id]-[name].jpg` | {len(nonmatching)} {nonmatching[:8]} |")
    report.append(f"| Heroes with no image file | {len(no_image)} (first: {no_image[:12]}) |")
    report.append(f"| Ids with more than one file | {len(several)} {dict(list(several.items())[:4])} |")
    report.append(f"| Files a naive `lower + spaces→-` slug of the name would miss | {len(misses)} |")
    report.append("")
    if misses:
        report.append("Examples where the naive slug misses (name → guess → actual file):\n")
        report.extend(f"- `{n}` → `{g}` → `{a}`" for n, g, a in misses[:15])
        report.append("\nSafer: build an id → filename index from this listing (or match on the `[id]-` prefix) and fall back to a placeholder.\n")
    # Confirm the raw URL actually serves a few images
    sample = files[:2] + [m[2] for m in misses[:2]]
    report.append("Raw URL check:\n")
    for f in sample:
        st, hd, _, ms2, err2 = http_get(RAW_IMAGE.format(file=urllib.request.quote(f)), redact, method="HEAD")
        report.append(f"- `{f}`: HTTP {st}, {hd.get('Content-Type', '')}, {ms2} ms {err2 or ''}")
    report.append("")


# ---------------------------------------------------------------- main

def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--out", default="spike-output")
    ap.add_argument("--skip-api", action="store_true", help="only the akabab checks; spends no API budget")
    args = ap.parse_args()
    out = Path(args.out)
    report = ["# SuperHero API spike", "", f"Run at {time.strftime('%Y-%m-%d %H:%M %Z')}.", ""]

    if not args.skip_api:
        token = os.environ.get("SUPERHERO_TOKEN") or getpass.getpass("SuperHero API token (input hidden): ").strip()
        if not token:
            print("No token given; use --skip-api to run only the akabab checks.", file=sys.stderr)
            return 2
        print(f"Calling superheroapi.com ({len(API_CALLS) + 1} calls, ~{SPACING_SECONDS * len(API_CALLS):.0f} s)...")
        run_api(token, out, report)
    print("Loading akabab all.json...")
    heroes = run_akabab(out, report)
    if heroes:
        print("Checking .backup/images...")
        run_images(heroes, out, report)

    out.mkdir(parents=True, exist_ok=True)
    (out / "SPIKE.md").write_text("\n".join(report) + "\n", encoding="utf-8")
    print(f"Done. Report: {out / 'SPIKE.md'}  Fixtures: {out / 'fixtures'}")
    return 0


if __name__ == "__main__":
    sys.exit(main())

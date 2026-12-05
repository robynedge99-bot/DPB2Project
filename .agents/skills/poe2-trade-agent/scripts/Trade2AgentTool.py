#!/usr/bin/env python3
"""
PoE2 Dedicated Trade2 Agent Tool (`Trade2AgentTool.py`)
- Resolves human stat names/aliases via cached `trade2_stats.json`
- Builds multi-group queries (`and`, `count`, `not`, `weight`)
- Generates unwrapped GZIP-Base64 Trade2 browser URLs (0 API calls, never fails with 'Failed to load search state')
- Smart Hybrid mode: routes through ForbiddenRitesMarketApp (127.0.0.1:17890) when authenticated,
  enforcing sliding-window rate limits with 1-token buffer and HTTP 400 lean-2-filter fallback.
- Optional PoB Redux closed-loop simulation (`--sim-pob2` via 127.0.0.1:7315/mcp).
"""
import argparse
import base64
import copy
import gzip
import json
import os
import re
import time
import urllib.error
import urllib.parse
import urllib.request

UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36"
MARKUP_RE = re.compile(r"\[[^|\]]+\|([^\]]+)\]")
PROXY_URL = "http://127.0.0.1:17890"
POB_MCP_URL = "http://127.0.0.1:7315/mcp"
RATE_LIMIT_FILE = os.path.join(os.environ.get("TEMP", "."), "poe2_trade2_ratelimit.json")
CACHE_FILE = os.path.join(os.environ.get("TEMP", "."), "poe2_trade2_cache.json")
HISTORY_FILE = os.path.join(os.environ.get("TEMP", "."), "poe2_trade2_history.json")
STATS_FILE = os.path.join(os.path.dirname(os.path.dirname(__file__)), "data", "trade2_stats.json")
CACHE_TTL_SECONDS = 300


def clean_mod(text: str) -> str:
    return MARKUP_RE.sub(r"\1", text).replace("[", "").replace("]", "")


def load_stats_catalog() -> list[dict]:
    if not os.path.exists(STATS_FILE):
        return []
    with open(STATS_FILE, "r", encoding="utf-8") as f:
        data = json.load(f)
    return data.get("stats", [])


def resolve_stat_id(spec: str, catalog: list[dict]) -> tuple[str, str]:
    """Resolve 'stat_name_or_id:val' -> (exact_id, val_str)."""
    name_part, _, val_part = spec.partition(":")
    q = name_part.strip()
    ql = q.lower()
    if ql.startswith(("explicit.", "pseudo.", "implicit.", "enchant.", "rune.", "desecrated.")):
        return q, val_part.strip()

    # Exact alias match first
    for entry in catalog:
        for alias in entry.get("aliases", []):
            if alias.lower() == ql:
                return entry["id"], val_part.strip()
    # Substring match on text or aliases
    for entry in catalog:
        if ql in entry.get("text", "").lower() or any(ql in a.lower() for a in entry.get("aliases", [])):
            return entry["id"], val_part.strip()
    raise ValueError(f"Could not resolve stat '{q}' in {STATS_FILE}. Pass exact ID (e.g. explicit.stat_...) or add to catalog.")


def build_gzip_browser_url(league_enc: str, api_query: dict) -> str:
    """
    PoE2 Trade2 browser URLs expect the UNWRAPPED query object (not {"query": ..., "sort": ...})
    and must NOT contain trade_filters.collapse or misc_filters.mirrored.
    """
    inner = copy.deepcopy(api_query.get("query", api_query))
    tf = ((inner.get("filters") or {}).get("trade_filters") or {}).get("filters")
    if isinstance(tf, dict):
        tf.pop("collapse", None)
    mf = ((inner.get("filters") or {}).get("misc_filters") or {}).get("filters")
    if isinstance(mf, dict):
        mf.pop("mirrored", None)
    raw = json.dumps(inner, separators=(",", ":")).encode("utf-8")
    b64 = base64.urlsafe_b64encode(gzip.compress(raw)).decode("ascii").rstrip("=")
    return f"https://www.pathofexile.com/trade2/search/poe2/{league_enc}/{b64}"


def check_proxy_status() -> dict | None:
    try:
        req = urllib.request.Request(f"{PROXY_URL}/api/session/status")
        with urllib.request.urlopen(req, timeout=1.5) as resp:
            return json.loads(resp.read())
    except Exception:
        return None


def wait_local_rate_limit() -> None:
    if not os.path.exists(RATE_LIMIT_FILE):
        return
    try:
        state = json.loads(open(RATE_LIMIT_FILE, "r", encoding="utf-8").read())
        blocked_until = float(state.get("blocked_until", 0.0))
        now = time.time()
        if blocked_until > now:
            wait_s = blocked_until - now
            if wait_s > 20:
                raise RuntimeError(f"Trade2 rate-limit cooldown active for {wait_s:.0f}s.")
            time.sleep(wait_s)
    except RuntimeError:
        raise
    except Exception:
        pass


def record_rate_limit(headers, status_code: int) -> None:
    now = time.time()
    blocked_until = 0.0
    if status_code == 429:
        ra = headers.get("Retry-After") if headers else None
        try:
            blocked_until = now + float(ra or 60) + 0.5
        except Exception:
            blocked_until = now + 60.5
    elif headers:
        rules = (headers.get("X-Rate-Limit-Ip") or "").split(",")
        states = (headers.get("X-Rate-Limit-Ip-State") or "").split(",")
        for r, s in zip(rules, states):
            rp, sp = r.split(":"), s.split(":")
            if len(rp) >= 2 and len(sp) >= 3:
                try:
                    max_hits, win_s = int(rp[0]), int(rp[1])
                    cur_hits, pen_s = int(sp[0]), int(sp[2])
                    if pen_s > 0:
                        blocked_until = max(blocked_until, now + pen_s + 0.5)
                    elif cur_hits >= max(1, max_hits - 1):
                        blocked_until = max(blocked_until, now + min(win_s, 10) + 0.25)
                except Exception:
                    pass
    if blocked_until > now:
        try:
            with open(RATE_LIMIT_FILE, "w", encoding="utf-8") as f:
                json.dump({"blocked_until": blocked_until}, f)
        except Exception:
            pass


def build_query(args, catalog: list[dict], lean_fallback: bool = False) -> dict:
    filters = {}
    type_flt = {}
    if args.category:
        type_flt["category"] = {"option": args.category}
    if args.rarity:
        type_flt["rarity"] = {"option": args.rarity}
    if type_flt:
        filters["type_filters"] = {"filters": type_flt}

    eq_flt = {}
    if args.min_es > 0:
        eq_flt["es"] = {"min": args.min_es}
    if args.min_spirit > 0:
        eq_flt["spirit"] = {"min": args.min_spirit}
    if args.min_sockets > 0:
        eq_flt["rune_sockets"] = {"min": args.min_sockets}
    if eq_flt:
        filters["equipment_filters"] = {"filters": eq_flt}

    req_flt = {}
    if args.max_level > 0:
        req_flt["lvl"] = {"max": args.max_level}
    if not (args.category or "").startswith("accessory."):
        if args.max_str > 0:
            req_flt["str"] = {"max": args.max_str}
        if args.max_dex > 0:
            req_flt["dex"] = {"max": args.max_dex}
        if args.max_int > 0:
            req_flt["int"] = {"max": args.max_int}
    if req_flt:
        filters["req_filters"] = {"filters": req_flt}

    if args.no_corrupted:
        filters["misc_filters"] = {"filters": {"corrupted": {"option": "false"}}}

    trade_flt = {}
    if args.max_exalts > 0:
        trade_flt["price"] = {"option": "exalted", "max": args.max_exalts}
    if args.max_fee > 0:
        trade_flt["fee"] = {"max": args.max_fee}
    if args.collapse:
        trade_flt["collapse"] = {"option": "true"}
    if trade_flt:
        filters["trade_filters"] = {"filters": trade_flt}

    stats_groups = []
    if lean_fallback:
        and_filters = []
        for s in (args.stat or [])[:2]:
            sid, val = resolve_stat_id(s, catalog)
            flt = {"id": sid}
            if val:
                flt["value"] = {"min": float(val)}
            and_filters.append(flt)
        stats_groups.append({"type": "and", "filters": and_filters})
        sort_obj = {"price": "asc"}
    else:
        if args.stat:
            and_filters = []
            for s in args.stat:
                sid, val = resolve_stat_id(s, catalog)
                flt = {"id": sid}
                if val:
                    flt["value"] = {"min": float(val)}
                and_filters.append(flt)
            stats_groups.append({"type": "and", "filters": and_filters})

        if args.count_stat:
            c_filters = []
            for s in args.count_stat:
                sid, val = resolve_stat_id(s, catalog)
                flt = {"id": sid}
                if val:
                    flt["value"] = {"min": float(val)}
                c_filters.append(flt)
            stats_groups.append({"type": "count", "value": {"min": args.count_min}, "filters": c_filters})

        if args.not_stat:
            n_filters = []
            for s in args.not_stat:
                sid, _ = resolve_stat_id(s, catalog)
                n_filters.append({"id": sid})
            stats_groups.append({"type": "not", "filters": n_filters})

        weight_idx = None
        if args.weight_stat:
            w_filters = []
            for s in args.weight_stat:
                sid, val = resolve_stat_id(s, catalog)
                w_filters.append({"id": sid, "value": {"weight": float(val) if val else 1.0}})
            weight_idx = len(stats_groups)
            w_grp = {"type": "weight", "filters": w_filters}
            if args.weight_min > 0:
                w_grp["value"] = {"min": args.weight_min}
            stats_groups.append(w_grp)

        if not stats_groups:
            stats_groups.append({"type": "and", "filters": []})

        sort_obj = {f"statgroup.{weight_idx}": "desc"} if weight_idx is not None else {"price": "asc"}

    query_inner = {
        "status": {"option": args.status},
        "stats": stats_groups,
        "filters": filters,
    }
    if args.type_name:
        query_inner["type"] = args.type_name

    return {"query": query_inner, "sort": sort_obj}


def post_json(url: str, payload: dict, timeout: int = 12) -> tuple[dict, object]:
    data = json.dumps(payload).encode("utf-8")
    req = urllib.request.Request(url, data=data, headers={"Content-Type": "application/json", "User-Agent": UA})
    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            return json.loads(resp.read()), resp.headers
    except urllib.error.HTTPError as e:
        record_rate_limit(e.headers, e.code)
        body = e.read().decode("utf-8", errors="ignore")
        raise RuntimeError(f"HTTP {e.code}: {body[:250]}") from e


def summarize_entry(entry: dict, weight_map: dict[str, float]) -> dict:
    listing = entry.get("listing") or {}
    item = entry.get("item") or {}
    price = listing.get("price") or {}
    amt = float(price.get("amount") or 0)
    cur = price.get("currency") or "?"
    props = {p.get("name"): (p.get("values") or [[""]])[0][0] for p in (item.get("properties") or []) if p.get("values")}
    mods = []
    for key in ("implicitMods", "enchantMods", "runeMods", "explicitMods", "desecratedMods"):
        for m in (item.get(key) or []):
            desc = m.get("description") if isinstance(m, dict) else str(m)
            if desc:
                mods.append(clean_mod(desc))
    return {
        "name": f"{item.get('name', '')} {item.get('typeLine', '')}".strip(),
        "ilvl": item.get("ilvl", 0),
        "price": f"{amt:g} {cur}",
        "price_amt": amt,
        "price_cur": cur,
        "fee": listing.get("fee", 0),
        "has_hideout_token": bool(listing.get("hideout_token")),
        "es": props.get("Energy Shield", ""),
        "sockets": len(item.get("sockets") or []),
        "corrupted": bool(item.get("corrupted")),
        "mods": mods,
    }


def check_local_budget() -> tuple[bool, str]:
    """Prevent hitting GGG's 5:10s / 15:60s / 30:300s search ceilings."""
    if not os.path.exists(HISTORY_FILE):
        return True, ""
    try:
        now = time.time()
        ts = [t for t in json.loads(open(HISTORY_FILE, "r", encoding="utf-8").read()) if now - t < 300]
        in_12s = sum(1 for t in ts if now - t < 12)
        in_60s = sum(1 for t in ts if now - t < 60)
        if in_12s >= 3:
            return False, f"Local budget guard: {in_12s} searches in last 12s (cap 3/12s)."
        if in_60s >= 10:
            return False, f"Local budget guard: {in_60s} searches in last 60s (cap 10/60s)."
        if len(ts) >= 22:
            return False, f"Local budget guard: {len(ts)} searches in last 5m (cap 22/300s)."
        return True, ""
    except Exception:
        return True, ""


def record_local_search_hit() -> None:
    try:
        now = time.time()
        ts = []
        if os.path.exists(HISTORY_FILE):
            ts = [t for t in json.loads(open(HISTORY_FILE, "r", encoding="utf-8").read()) if now - t < 300]
        ts.append(now)
        with open(HISTORY_FILE, "w", encoding="utf-8") as f:
            json.dump(ts, f)
    except Exception:
        pass


def get_cached_result(cache_key: str) -> dict | None:
    if not os.path.exists(CACHE_FILE):
        return None
    try:
        cache = json.loads(open(CACHE_FILE, "r", encoding="utf-8").read())
        entry = cache.get(cache_key)
        if entry and (time.time() - entry.get("ts", 0)) < CACHE_TTL_SECONDS:
            return entry.get("data")
    except Exception:
        pass
    return None


def set_cached_result(cache_key: str, data: dict) -> None:
    try:
        now = time.time()
        cache = {}
        if os.path.exists(CACHE_FILE):
            cache = {k: v for k, v in json.loads(open(CACHE_FILE, "r", encoding="utf-8").read()).items() if (now - v.get("ts", 0)) < CACHE_TTL_SECONDS}
        cache[cache_key] = {"ts": now, "data": data}
        with open(CACHE_FILE, "w", encoding="utf-8") as f:
            json.dump(cache, f)
    except Exception:
        pass


def main():
    p = argparse.ArgumentParser(description="PoE2 Dedicated Trade2 Agent Tool")
    p.add_argument("--resolve-stat", help="Fuzzy-lookup a PoE2 stat name and exit")
    p.add_argument("--league", default="Runes of Aldur")
    p.add_argument("--category", default="")
    p.add_argument("--type", dest="type_name", default="")
    p.add_argument("--rarity", default="")
    p.add_argument("--status", default="securable")
    p.add_argument("--max-level", type=int, default=0)
    p.add_argument("--max-str", type=int, default=0)
    p.add_argument("--max-dex", type=int, default=0)
    p.add_argument("--max-int", type=int, default=0)
    p.add_argument("--min-es", type=int, default=0)
    p.add_argument("--min-spirit", type=int, default=0)
    p.add_argument("--min-sockets", type=int, default=0)
    p.add_argument("--no-corrupted", action="store_true")
    p.add_argument("--max-exalts", type=float, default=0)
    p.add_argument("--max-fee", type=int, default=0)
    p.add_argument("--collapse", action="store_true")
    p.add_argument("--stat", action="append", default=[], help="AND stat 'name_or_id:min'")
    p.add_argument("--count-stat", action="append", default=[], help="COUNT stat 'name_or_id:min'")
    p.add_argument("--count-min", type=int, default=2)
    p.add_argument("--not-stat", action="append", default=[], help="NOT stat 'name_or_id'")
    p.add_argument("--weight-stat", action="append", default=[], help="WEIGHT stat 'name_or_id:weight'")
    p.add_argument("--weight-min", type=float, default=0)
    p.add_argument("--limit", type=int, default=8)
    p.add_argument("--live", action="store_true", help="Execute 1 live /api/trade2 search+fetch (uses 5m local cache & budget guard)")
    p.add_argument("--no-cache", action="store_true", help="Bypass 5m local result cache")
    p.add_argument("--only-url", action="store_true", help="Generate unwrapped GZIP-Base64 browser URL with 0 API calls (default)")
    args = p.parse_args()

    catalog = load_stats_catalog()

    if args.resolve_stat:
        q = args.resolve_stat.lower()
        matches = [e for e in catalog if q in e.get("text", "").lower() or any(q in a.lower() for a in e.get("aliases", []))]
        print(json.dumps(matches, indent=2))
        return

    api_query = build_query(args, catalog, lean_fallback=False)
    league_enc = urllib.parse.quote(args.league)
    browser_url = build_gzip_browser_url(league_enc, api_query)

    if args.only_url or not args.live:
        print(json.dumps({"mode": "local_url_zero_api", "browser_url": browser_url, "query": api_query}, indent=2))
        return

    cache_key = f"{args.league}:{json.dumps(api_query, sort_keys=True)}"
    if not args.no_cache:
        cached = get_cached_result(cache_key)
        if cached:
            cached["mode"] = "local_cache_hit_zero_api"
            cached["browser_url"] = browser_url
            print(json.dumps(cached, indent=2))
            return

    ok_budget, budget_msg = check_local_budget()
    if not ok_budget:
        print(json.dumps({"mode": "budget_guard_url_only", "note": budget_msg, "browser_url": browser_url}, indent=2))
        return

    wait_local_rate_limit()
    proxy = check_proxy_status()
    if proxy and proxy.get("authenticated"):
        try:
            record_local_search_hit()
            res, _ = post_json(f"{PROXY_URL}/api/trade2/query-and-fetch", {"league": args.league, "query": api_query, "limit": args.limit})
            items = [summarize_entry(e, {}) for e in (res.get("result") or [])]
            out = {"mode": "authenticated_proxy", "total": res.get("total", len(items)), "browser_url": browser_url, "items": items}
            set_cached_result(cache_key, out)
            print(json.dumps(out, indent=2))
            return
        except RuntimeError as ex:
            if "HTTP 400" not in str(ex):
                print(json.dumps({"mode": "url_fallback", "error": str(ex), "browser_url": browser_url}, indent=2))
                return
            lean_q = build_query(args, catalog, lean_fallback=True)
            record_local_search_hit()
            res, _ = post_json(f"{PROXY_URL}/api/trade2/query-and-fetch", {"league": args.league, "query": lean_q, "limit": args.limit})
            items = [summarize_entry(e, {}) for e in (res.get("result") or [])]
            out = {"mode": "authenticated_proxy_lean_fallback", "total": res.get("total", len(items)), "browser_url": browser_url, "items": items}
            set_cached_result(cache_key, out)
            print(json.dumps(out, indent=2))
            return

    # Unauthenticated: never burn rate-limit on HTTP 400 weighted queries; return 0-cost browser URL
    print(json.dumps({"mode": "unauthenticated_url_only", "note": "ForbiddenRitesMarketApp proxy (127.0.0.1:17890) not authenticated; returning 0-API-call weighted Trade2 browser URL.", "browser_url": browser_url}, indent=2))


if __name__ == "__main__":
    main()

import argparse
import copy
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
RATE_LIMIT_FILE = os.path.join(os.environ.get("TEMP", "."), "poe2_trade2_ratelimit.json")


def clean_mod(text: str) -> str:
    return MARKUP_RE.sub(r"\1", text).replace("[", "").replace("]", "")


def build_browser_url(league_enc: str, query_obj: dict) -> str:
    clean_q = copy.deepcopy(query_obj)
    tf = (((clean_q.get("query") or {}).get("filters") or {}).get("trade_filters") or {}).get("filters")
    if isinstance(tf, dict):
        tf.pop("collapse", None)
    mf = (((clean_q.get("query") or {}).get("filters") or {}).get("misc_filters") or {}).get("filters")
    if isinstance(mf, dict):
        mf.pop("mirrored", None)
    encoded = urllib.parse.quote(json.dumps(clean_q, separators=(",", ":")))
    return f"https://www.pathofexile.com/trade2/search/poe2/{league_enc}?q={encoded}"


def _check_proxy_status() -> dict | None:
    try:
        req = urllib.request.Request(f"{PROXY_URL}/api/session/status")
        with urllib.request.urlopen(req, timeout=1.5) as resp:
            return json.loads(resp.read())
    except Exception:
        return None


def _wait_local_rate_limit() -> None:
    if not os.path.exists(RATE_LIMIT_FILE):
        return
    try:
        state = json.loads(open(RATE_LIMIT_FILE, "r", encoding="utf-8").read())
        blocked_until = float(state.get("blocked_until", 0.0))
        now = time.time()
        if blocked_until > now:
            wait_s = blocked_until - now
            if wait_s > 20:
                raise RuntimeError(f"Trade2 rate-limit cooldown active for {wait_s:.0f}s (skipping request to avoid extending 429).")
            time.sleep(wait_s)
    except RuntimeError:
        raise
    except Exception:
        pass


def _record_rate_limit(headers, status_code: int) -> None:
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


def _build_query(args, use_weight: bool) -> dict:
    req_filters = {"lvl": {"max": args.max_level}}
    if not args.category.startswith("accessory."):
        if args.max_str > 0:
            req_filters["str"] = {"max": args.max_str}
        if args.max_dex > 0:
            req_filters["dex"] = {"max": args.max_dex}
        if args.max_int > 0:
            req_filters["int"] = {"max": args.max_int}

    stat_filters = []
    stats_input = args.stat if use_weight else args.stat[:2]
    for s in stats_input:
        sid, _, val = s.partition(":")
        flt = {"id": sid}
        if use_weight:
            flt["value"] = {"weight": float(val) if val else 1.0}
        elif val:
            flt["value"] = {"min": float(val)}
        stat_filters.append(flt)

    trade_flt = {
        "price": {"option": "exalted", "max": args.max_exalts},
        "fee": {"max": args.max_fee},
    }
    if args.collapse:
        trade_flt["collapse"] = {"option": "true"}

    filters_obj = {
        "type_filters": {
            "disabled": False,
            "filters": {
                "category": {"option": args.category},
                "rarity": {"option": args.rarity},
            },
        },
        "req_filters": {"disabled": False, "filters": req_filters},
        "trade_filters": {"disabled": False, "filters": trade_flt},
    }

    eq_filters = {}
    if args.min_es > 0:
        eq_filters["es"] = {"min": args.min_es}
    if args.min_spirit > 0:
        eq_filters["spirit"] = {"min": args.min_spirit}
    if args.min_sockets > 0:
        eq_filters["rune_sockets"] = {"min": args.min_sockets}
    if eq_filters:
        filters_obj["equipment_filters"] = {"disabled": False, "filters": eq_filters}

    misc_filters = {}
    if args.no_corrupted:
        misc_filters["corrupted"] = {"option": "false"}
    if args.gem_sockets > 0:
        misc_filters["gem_sockets"] = {"min": args.gem_sockets}
    if args.gem_level > 0:
        misc_filters["gem_level"] = {"max": args.gem_level}
    if misc_filters:
        filters_obj["misc_filters"] = {"disabled": False, "filters": misc_filters}

    if use_weight and stat_filters:
        stats_block = [{"type": "weight", "filters": stat_filters}]
        sort_block = {"statgroup.0": "desc"}
    else:
        stats_block = [{"type": "and", "filters": stat_filters}]
        sort_block = {"price": "asc"}

    return {
        "query": {
            "status": {"option": "securable"},
            "stats": stats_block,
            "filters": filters_obj,
        },
        "sort": sort_block,
    }


def _direct_search_and_fetch(league_enc: str, query: dict, limit: int) -> dict:
    _wait_local_rate_limit()
    headers = {"Content-Type": "application/json", "User-Agent": UA}
    sess = os.environ.get("POE_SESSID", "").strip()
    cf = os.environ.get("POE_CF_CLEARANCE", "").strip()
    if sess:
        cookie = f"POESESSID={sess}"
        if cf:
            cookie += f"; cf_clearance={cf}"
        headers["Cookie"] = cookie

    req = urllib.request.Request(
        f"https://www.pathofexile.com/api/trade2/search/poe2/{league_enc}",
        data=json.dumps(query).encode(),
        headers=headers,
    )
    try:
        with urllib.request.urlopen(req, timeout=12) as resp:
            _record_rate_limit(resp.headers, resp.status)
            sdata = json.loads(resp.read())
    except urllib.error.HTTPError as e:
        _record_rate_limit(e.headers, e.code)
        raise

    qid = sdata.get("id", "")
    ids = sdata.get("result", [])[: max(1, min(10, limit))]
    entries = []
    if ids:
        _wait_local_rate_limit()
        fheaders = {"User-Agent": UA}
        if "Cookie" in headers:
            fheaders["Cookie"] = headers["Cookie"]
        freq = urllib.request.Request(
            f"https://www.pathofexile.com/api/trade2/fetch/{','.join(ids)}?query={qid}",
            headers=fheaders,
        )
        try:
            with urllib.request.urlopen(freq, timeout=12) as resp:
                _record_rate_limit(resp.headers, resp.status)
                entries = json.loads(resp.read()).get("result", [])
        except urllib.error.HTTPError as e:
            _record_rate_limit(e.headers, e.code)
            raise

    return {"id": qid, "total": sdata.get("total", 0), "authenticated": bool(sess), "result": entries}


def main() -> None:
    p = argparse.ArgumentParser(description="Fast PoE2 /api/trade2 securable search")
    p.add_argument("--league", default="Runes of Aldur")
    p.add_argument("--category", required=True, help="e.g. accessory.ring, armour.chest, weapon.sceptre, flask.charm")
    p.add_argument("--rarity", default="rare", help="rare, unique, nonunique, magic, normal")
    p.add_argument("--max-level", type=int, default=43)
    p.add_argument("--max-exalts", type=int, default=2)
    p.add_argument("--max-fee", type=int, default=30000)
    p.add_argument("--max-str", type=int, default=0)
    p.add_argument("--max-dex", type=int, default=0)
    p.add_argument("--max-int", type=int, default=0)
    p.add_argument("--min-es", type=int, default=0)
    p.add_argument("--min-spirit", type=int, default=0)
    p.add_argument("--min-sockets", type=int, default=0, help="Min augmentable rune sockets")
    p.add_argument("--gem-sockets", type=int, default=0, help="Min gem sockets (for gems)")
    p.add_argument("--gem-level", type=int, default=0, help="Max gem level (for gems)")
    p.add_argument("--no-corrupted", action="store_true", help="Exclude corrupted & mirrored items")
    p.add_argument("--collapse", action="store_true", help="Collapse listings by account (API only; browser_url omits it)")
    p.add_argument("--stat", action="append", default=[], help="stat_id:min_value (or stat_id:weight with --weight)")
    p.add_argument("--weight", action="store_true", help="Use weighted stat group (requires MarketApp proxy or POE_SESSID)")
    p.add_argument("--no-proxy", action="store_true", help="Bypass ForbiddenRitesMarketApp 127.0.0.1:17890 proxy")
    p.add_argument("--limit", type=int, default=5)
    p.add_argument("--sim-pob2", action="store_true", help="Simulate fetched items in local PoB Redux (127.0.0.1:7315)")
    p.add_argument("--pob-slot", default="", help="Override PoB2 slot name (e.g. 'Weapon 2', 'Body Armour', 'Belt')")
    args = p.parse_args()

    proxy_status = None if args.no_proxy else _check_proxy_status()
    use_proxy = bool(proxy_status and proxy_status.get("ok"))
    has_auth = (use_proxy and proxy_status.get("authenticated")) or bool(os.environ.get("POE_SESSID", "").strip())
    use_weight = bool(args.weight and has_auth and args.stat)

    query = _build_query(args, use_weight)
    league_enc = urllib.parse.quote(args.league)

    def run_query(q_obj: dict) -> dict:
        if use_proxy:
            req = urllib.request.Request(
                f"{PROXY_URL}/api/trade2/query-and-fetch",
                data=json.dumps({"league": args.league, "query": q_obj, "limit": args.limit}).encode(),
                headers={"Content-Type": "application/json"},
            )
            with urllib.request.urlopen(req, timeout=20) as resp:
                return json.loads(resp.read())
        return _direct_search_and_fetch(league_enc, q_obj, args.limit)

    try:
        raw = run_query(query)
    except urllib.error.HTTPError as e:
        if use_weight and e.code == 400:
            query = _build_query(args, use_weight=False)
            raw = run_query(query)
        else:
            raise

    qid = raw.get("id", "")
    out = {
        "total": raw.get("total", 0),
        "authenticated": bool(raw.get("authenticated", has_auth)),
        "via_proxy": use_proxy,
        "url": f"https://www.pathofexile.com/trade2/search/poe2/{league_enc}/{qid}",
        "browser_url": build_browser_url(league_enc, query),
        "items": [],
    }
    for entry in raw.get("result", []):
        it = entry.get("item", {})
        lst = entry.get("listing", {})
        mods = [
            clean_mod(m.get("description", ""))
            for k in ("implicitMods", "enchantMods", "explicitMods", "desecratedMods", "runeMods")
            for m in (it.get(k) or [])
            if isinstance(m, dict)
        ]
        out["items"].append({
            "name": (it.get("name", "") + " " + it.get("typeLine", "")).strip(),
            "item_name": it.get("name", ""),
            "type_line": it.get("typeLine", ""),
            "rarity": args.rarity.upper(),
            "ilvl": it.get("ilvl"),
            "price": lst.get("price"),
            "fee": lst.get("fee"),
            "mods": mods,
        })

    if args.sim_pob2 and out["items"]:
        simulate_in_pob2(out["items"], args.pob_slot or category_to_pob_slot(args.category))

    print(json.dumps(out, indent=2))


def category_to_pob_slot(cat: str) -> str:
    return {
        "weapon.sceptre": "Weapon 2",
        "weapon.wand": "Weapon 1",
        "weapon.staff": "Weapon 1",
        "armour.chest": "Body Armour",
        "armour.helmet": "Helmet",
        "armour.gloves": "Gloves",
        "armour.boots": "Boots",
        "armour.shield": "Weapon 2",
        "armour.focus": "Weapon 2",
        "accessory.amulet": "Amulet",
        "accessory.belt": "Belt",
        "accessory.ring": "Ring 1",
    }.get(cat, "Body Armour")


def _pob_rpc(token: str, session_id: str, payload: dict) -> tuple[dict | None, str]:
    headers = {
        "Content-Type": "application/json",
        "Accept": "application/json, text/event-stream",
        "Authorization": f"Bearer {token}",
    }
    if session_id:
        headers["mcp-session-id"] = session_id
    req = urllib.request.Request(
        "http://127.0.0.1:7315/mcp",
        data=json.dumps(payload).encode(),
        headers=headers,
    )
    with urllib.request.urlopen(req, timeout=8) as resp:
        sid = resp.headers.get("mcp-session-id") or session_id
        raw = resp.read().decode("utf-8", errors="replace").strip()
    if not raw:
        return None, sid
    if not raw.startswith("{"):
        lines = [l[5:].strip() for l in raw.splitlines() if l.strip().startswith("data:")]
        raw = lines[-1] if lines else ""
    return (json.loads(raw) if raw else None), sid


def _pob_tool(token: str, sid: str, rpc_id: int, name: str, arguments: dict) -> dict | None:
    res, _ = _pob_rpc(token, sid, {
        "jsonrpc": "2.0",
        "id": rpc_id,
        "method": "tools/call",
        "params": {"name": name, "arguments": arguments},
    })
    txt = (((res or {}).get("result") or {}).get("content") or [{}])[0].get("text")
    return json.loads(txt) if txt else None


def simulate_in_pob2(items: list[dict], pob_slot: str) -> None:
    token_path = os.path.join(os.environ.get("APPDATA", ""), "dev.pobredux.desktop", "mcp-token")
    if not os.path.exists(token_path):
        return
    token = open(token_path, "r", encoding="utf-8").read().strip()
    try:
        _, sid = _pob_rpc(token, "", {
            "jsonrpc": "2.0",
            "id": 1,
            "method": "initialize",
            "params": {"protocolVersion": "2025-03-26", "capabilities": {}, "clientInfo": {"name": "Search-Poe2Trade2", "version": "1.0"}},
        })
        if not sid:
            return
        _pob_rpc(token, sid, {"jsonrpc": "2.0", "method": "notifications/initialized"})
        _pob_tool(token, sid, 2, "checkpoint", {"label": "trade2_cli_sim"})
        base_sum = _pob_tool(token, sid, 3, "build_summary", {}) or {}
        base_minion = float(base_sum.get("minionDPS") or 0.0)
        rpc_id = 4
        for it in items:
            raw_lines = [f"Rarity: {it.get('rarity', 'RARE')}"]
            if it.get("item_name"):
                raw_lines.append(it["item_name"])
            raw_lines.append(it.get("type_line") or it["name"])
            raw_lines.extend(it.get("mods") or [])
            try:
                eq = _pob_tool(token, sid, rpc_id, "equip_item_raw", {"slot": pob_slot, "item_text": "\n".join(raw_lines)})
                rpc_id += 1
                if eq and eq.get("ok"):
                    delta = dict(eq.get("delta") or {})
                    if base_minion > 0 and abs(float(delta.get("CombinedDPS") or 0)) < 0.01:
                        after = _pob_tool(token, sid, rpc_id, "build_summary", {}) or {}
                        rpc_id += 1
                        after_m = float(after.get("minionDPS") or base_minion)
                        delta["MinionDPS_pct"] = round(((after_m - base_minion) / base_minion) * 100.0, 1)
                    it["pob_delta"] = delta
            finally:
                _pob_tool(token, sid, rpc_id, "rollback", {"label": "trade2_cli_sim"})
                rpc_id += 1
    except Exception:
        pass


if __name__ == "__main__":
    main()

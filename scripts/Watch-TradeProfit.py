import argparse
import json
import sys
import time
import urllib.parse
import urllib.request

try:
    import winsound
except ImportError:
    winsound = None

UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36"

DEFAULT_WATCHLIST = [
    "Ingenuity",
    "Thief's Torment",
    "Headhunter",
    "Astramentis",
    "Temporalis",
    "Dream Fragments",
    "Ventor's Gamble",
    "Polcirkeln",
]


def http_get_json(url: str, timeout: int = 12):
    req = urllib.request.Request(url, headers={"User-Agent": UA})
    with urllib.request.urlopen(req, timeout=timeout) as r:
        return json.loads(r.read())


def http_post_json(url: str, payload: dict, timeout: int = 12):
    req = urllib.request.Request(
        url,
        data=json.dumps(payload).encode("utf-8"),
        headers={"Content-Type": "application/json", "User-Agent": UA},
    )
    with urllib.request.urlopen(req, timeout=timeout) as r:
        return json.loads(r.read())


def check_faustus_spreads(league: str, min_margin_pct: float, min_vol_ex: float):
    """Check data.aurecueil.uk for Maker-side bid/ask spreads."""
    try:
        data = http_get_json("https://data.aurecueil.uk/poe2/current.json", timeout=10)
    except Exception:
        return []

    leagues = data.get("leagues", {})
    l_data = leagues.get(league) or leagues.get(league.lower()) or {}
    alerts = []
    if isinstance(l_data, dict) and isinstance(l_data.get("c"), list) and isinstance(l_data.get("r"), list):
        currencies = l_data["c"]
        for row in l_data["r"]:
            try:
                if not isinstance(row, list) or len(row) < 10:
                    continue
                h_idx, w_idx = int(row[0]), int(row[1])
                buy_h, buy_w = float(row[4] or 0), float(row[5] or 0)
                sell_h, sell_w = float(row[6] or 0), float(row[7] or 0)
                vol = float(row[8] or 0) + float(row[9] or 0)
                if buy_w <= 0 or buy_h <= 0 or sell_h <= 0 or sell_w <= 0 or vol < min_vol_ex:
                    continue
                bid = buy_h / buy_w
                ask = sell_h / sell_w
                if ask <= bid:
                    continue
                spread_pct = ((ask - bid) / bid) * 100.0
                if spread_pct >= min_margin_pct:
                    have = currencies[h_idx] if 0 <= h_idx < len(currencies) else str(h_idx)
                    want = currencies[w_idx] if 0 <= w_idx < len(currencies) else str(w_idx)
                    alerts.append({
                        "type": "FaustusMakerSpread",
                        "pair": f"{want} <-> {have}",
                        "spread_pct": round(spread_pct, 1),
                        "hourly_vol": round(vol, 1),
                    })
            except Exception:
                continue
        alerts.sort(key=lambda x: x["spread_pct"], reverse=True)
        return alerts[:3]

    pairs = l_data.get("pairs", []) if isinstance(l_data, dict) else []
    for p in pairs:
        try:
            buy_w = float(p.get("buyW") or 0)
            buy_h = float(p.get("buyH") or 0)
            sell_h = float(p.get("sellH") or 0)
            sell_w = float(p.get("sellW") or 0)
            vol = float(p.get("volH") or 0) + float(p.get("volW") or 0)
            if buy_w <= 0 or buy_h <= 0 or sell_h <= 0 or sell_w <= 0 or vol < min_vol_ex:
                continue
            bid = buy_h / buy_w
            ask = sell_h / sell_w
            if ask <= bid:
                continue
            spread_pct = ((ask - bid) / bid) * 100.0
            if spread_pct >= min_margin_pct:
                alerts.append({
                    "type": "FaustusMakerSpread",
                    "pair": f"{p.get('want')} <-> {p.get('have')}",
                    "spread_pct": round(spread_pct, 1),
                    "hourly_vol": round(vol, 1),
                })
        except Exception:
            continue
    alerts.sort(key=lambda x: x["spread_pct"], reverse=True)
    return alerts[:3]


def check_trade2_uniques(
    league: str,
    watchlist: list[str],
    max_exalts: int,
    max_fee: int,
    min_margin_pct: float,
    min_profit_ex: float,
):
    """Scan watchlist Uniques on Trade2 securable with 2nd/3rd-floor anti-bait check."""
    league_enc = urllib.parse.quote(league)
    alerts = []
    for idx, name in enumerate(watchlist):
        if idx > 0:
            time.sleep(2.2)  # Stay safely within 5 searches / 10s
        try:
            q = {
                "query": {
                    "name": name,
                    "status": {"option": "securable"},
                    "stats": [{"type": "and", "filters": []}],
                    "filters": {
                        "misc_filters": {
                            "filters": {
                                "corrupted": {"option": "false"},
                                "mirrored": {"option": "false"},
                            }
                        },
                        "trade_filters": {
                            "filters": {
                                "collapse": {"option": "true"},
                                "price": {"option": "exalted", "max": max_exalts},
                                "fee": {"max": max_fee},
                            }
                        },
                    },
                },
                "sort": {"price": "asc"},
            }
            sdata = http_post_json(f"https://www.pathofexile.com/api/trade2/search/poe2/{league_enc}", q)
            qid = sdata.get("id", "")
            ids = sdata.get("result", [])[:4]
            if len(ids) < 3:
                continue
            fdata = http_get_json(f"https://www.pathofexile.com/api/trade2/fetch/{','.join(ids)}?query={qid}")
            entries = fdata.get("result", [])
            if len(entries) < 3:
                continue

            prices = []
            for e in entries:
                pr = e.get("listing", {}).get("price", {})
                if pr.get("currency") == "exalted" and pr.get("amount"):
                    prices.append((float(pr["amount"]), e))
            if len(prices) < 3:
                continue

            buy_amt, buy_entry = prices[0]
            floor_ref = prices[2][0]  # 3rd lowest listing as conservative anti-bait floor
            profit_ex = floor_ref - buy_amt
            margin_pct = ((floor_ref - buy_amt) / buy_amt) * 100.0 if buy_amt > 0 else 0.0
            fee = int(buy_entry.get("listing", {}).get("fee") or 0)

            if profit_ex >= min_profit_ex and margin_pct >= min_margin_pct:
                alerts.append({
                    "type": "Trade2UniqueFlip",
                    "item": name,
                    "buy_ex": buy_amt,
                    "third_floor_ex": floor_ref,
                    "est_profit_ex": round(profit_ex, 2),
                    "margin_pct": round(margin_pct, 1),
                    "gold_fee": fee,
                    "url": f"https://www.pathofexile.com/trade2/search/poe2/{league_enc}/{qid}",
                })
        except Exception:
            continue
    return alerts


def chime():
    if winsound is not None:
        try:
            winsound.MessageBeep(winsound.MB_ICONEXCLAMATION)
        except Exception:
            pass


def main():
    p = argparse.ArgumentParser(description="Zero-token PoE2 Trade2 & Faustus profit watcher")
    p.add_argument("--league", default="Conquerors of Wraeclast")
    p.add_argument("--interval", type=int, default=90, help="Seconds between scans")
    p.add_argument("--max-exalts", type=int, default=10)
    p.add_argument("--max-fee", type=int, default=20000)
    p.add_argument("--min-margin-pct", type=float, default=30.0)
    p.add_argument("--min-profit-ex", type=float, default=2.0)
    p.add_argument("--once", action="store_true", help="Run one scan and exit")
    args = p.parse_args()

    while True:
        item_alerts = check_trade2_uniques(
            args.league, DEFAULT_WATCHLIST, args.max_exalts, args.max_fee, args.min_margin_pct, args.min_profit_ex
        )
        arb_alerts = check_faustus_spreads(args.league, args.min_margin_pct, min_vol_ex=500.0)

        if item_alerts or (args.once and arb_alerts):
            chime()
            print(json.dumps({
                "timestamp": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()),
                "league": args.league,
                "trade2_flips": item_alerts,
                "faustus_maker_spreads": arb_alerts,
            }, indent=2))
            sys.stdout.flush()
            return

        if args.once:
            print(json.dumps({"status": "no_flips_found", "faustus_maker_spreads": arb_alerts}, indent=2))
            return

        time.sleep(args.interval)


if __name__ == "__main__":
    main()

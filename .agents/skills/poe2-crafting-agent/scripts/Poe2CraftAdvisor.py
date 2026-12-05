#!/usr/bin/env python3
"""
Poe2CraftAdvisor.py — Offline PoE2 Spawn-Weight Probability, 90th-Percentile Bankroll,
Virtual-Finish Advisor, and PoEconomics/EconTrade Craft-Plan Importer.

Zero external API calls. Uses:
  - .agents/skills/poe2-crafting-agent/data/poe2_mod_weights_82.json (82 corpora, 9,301 weighted tiers)
  - evidence/poe2-live-economy-snapshot.json (live Faustus / poe.ninja Exalted & Divine prices)
"""

import argparse
import json
import math
import os
import re
import sys
from pathlib import Path

SKILL_ROOT = Path(__file__).resolve().parent.parent
WORKSPACE_ROOT = SKILL_ROOT.parent.parent.parent
WEIGHTS_PATH = SKILL_ROOT / "data" / "poe2_mod_weights_82.json"
ECONOMY_PATH = WORKSPACE_ROOT / "evidence" / "poe2-live-economy-snapshot.json"

# Verified against Craft of Exile 2 (coe2_package_poe2.js v0.5.5.5)
ORB_MIN_LEVELS = {
    "transmute": (0, "Orb of Transmutation"),
    "greater_transmute": (44, "Greater Orb of Transmutation"),
    "perfect_transmute": (70, "Perfect Orb of Transmutation"),
    "augment": (0, "Orb of Augmentation"),
    "greater_augment": (44, "Greater Orb of Augmentation"),
    "perfect_augment": (70, "Perfect Orb of Augmentation"),
    "regal": (0, "Regal Orb"),
    "greater_regal": (35, "Greater Regal Orb"),
    "perfect_regal": (50, "Perfect Regal Orb"),
    "exalt": (0, "Exalted Orb"),
    "greater_exalt": (35, "Greater Exalted Orb"),
    "perfect_exalt": (50, "Perfect Exalted Orb"),
    "chaos": (0, "Chaos Orb"),
    "greater_chaos": (35, "Greater Chaos Orb"),
    "perfect_chaos": (50, "Perfect Chaos Orb"),
    "ancient_bone": (40, "Ancient Preserved Bone"),
}

ARMOUR_DESECRATE_NO_PREFIX_CORPORA = {
    c for c in [
        "Body_Armours_str", "Body_Armours_dex", "Body_Armours_int",
        "Body_Armours_str_dex", "Body_Armours_str_int", "Body_Armours_dex_int", "Body_Armours_str_dex_int",
        "Helmets_str", "Helmets_dex", "Helmets_int", "Helmets_str_dex", "Helmets_str_int", "Helmets_dex_int",
        "Gloves_str", "Gloves_dex", "Gloves_int", "Gloves_str_dex", "Gloves_str_int", "Gloves_dex_int",
        "Boots_str", "Boots_dex", "Boots_int", "Boots_str_dex", "Boots_str_int", "Boots_dex_int",
    ]
}


def load_weights() -> dict:
    with open(WEIGHTS_PATH, "r", encoding="utf-8-sig") as f:
        return json.load(f)


def load_economy_prices() -> dict:
    """Returns item name (lowercase) -> Exalted Orb value from poe2-live-economy-snapshot.json if present."""
    prices = {"exalted orb": 1.0}
    if not ECONOMY_PATH.exists():
        return prices
    try:
        with open(ECONOMY_PATH, "r", encoding="utf-8-sig") as f:
            snap = json.load(f)
        # Support multiple snapshot layouts
        categories = snap.get("categories") or snap.get("Categories") or {}
        if isinstance(categories, dict):
            for cat_data in categories.values():
                lines = cat_data.get("lines") or cat_data.get("items") or []
                items_meta = {i.get("id"): i.get("name") for i in (cat_data.get("items") or []) if isinstance(i, dict)}
                rates = (cat_data.get("core") or {}).get("rates") or {}
                ex_per_primary = float(rates.get("exalted", 1.0)) if rates else 1.0
                for row in lines:
                    if not isinstance(row, dict):
                        continue
                    nm = row.get("name") or items_meta.get(row.get("id"), "")
                    pval = row.get("exaltedValue")
                    if pval is None and row.get("primaryValue") is not None:
                        pval = float(row["primaryValue"]) * ex_per_primary
                    if nm and pval is not None:
                        prices[nm.lower()] = float(pval)
    except Exception:
        pass
    return prices


def catalyst_multiplier(quality: int) -> float:
    if quality <= 0:
        return 1.0
    if quality <= 20:
        return 1.0 + 0.20 * quality
    return 5.0 + 0.12 * (min(quality, 30) - 20)


def cmd_list_corpora(_args) -> int:
    db = load_weights()
    corpora = db["corpora"]
    print(f"Loaded {len(corpora)} PoE2 corpora ({db['total_tiers']} total weighted tiers):")
    for name in sorted(corpora):
        p_cnt = sum(len(g["tiers"]) for g in corpora[name]["prefixes"])
        s_cnt = sum(len(g["tiers"]) for g in corpora[name]["suffixes"])
        print(f"  {name:<28} | Prefixes: {len(corpora[name]['prefixes']):>2} groups ({p_cnt:>3} tiers) | Suffixes: {len(corpora[name]['suffixes']):>2} groups ({s_cnt:>3} tiers)")
    return 0


def cmd_odds(args) -> int:
    db = load_weights()
    corpora = db["corpora"]
    if args.corpus not in corpora:
        matches = [c for c in corpora if args.corpus.lower() in c.lower()]
        print(f"ERROR: Corpus '{args.corpus}' not found. Closest matches: {matches}", file=sys.stderr)
        return 1

    orb_key = args.orb.lower()
    if orb_key not in ORB_MIN_LEVELS:
        print(f"ERROR: Unknown --orb '{args.orb}'. Valid: {sorted(ORB_MIN_LEVELS)}", file=sys.stderr)
        return 1

    l_min, orb_name = ORB_MIN_LEVELS[orb_key]
    if "jewel" in args.corpus.lower() or args.corpus in ("Ruby", "Emerald", "Sapphire", "Diamond", "Time-Lost_Ruby", "Time-Lost_Emerald", "Time-Lost_Sapphire", "Time-Lost_Diamond"):
        if l_min > 0:
            print(f"SAFETY GUARD TRIGGERED: '{args.corpus}' uses tierless (iLvl 1) modifiers! Using '{orb_name}' (L_min={l_min}) wastes currency or reduces pool to 0.")

    sides = ["prefixes", "suffixes"] if args.side == "both" else [f"{args.side.lower().rstrip('s')}es" if args.side.lower().startswith("prefix") else "suffixes"]
    blocked = [b.lower() for b in (args.block or [])]
    target_re = re.compile(args.match, re.I)
    cat_mult = catalyst_multiplier(args.catalyst_quality)

    eligible_total_weight = 0.0
    target_weight = 0.0
    matched_tiers = []
    cut_by_lmin = []

    for s_key in sides:
        for grp in corpora[args.corpus][s_key]:
            g_label = grp["group"]
            if any(b in g_label.lower() for b in blocked):
                continue
            for t in grp["tiers"]:
                if t["ilvl"] > args.ilvl:
                    continue
                is_target = bool(target_re.search(t["text"]) or target_re.search(g_label))
                if args.max_tier and t["tier"] > args.max_tier:
                    is_target = False
                if t["ilvl"] < l_min:
                    if is_target:
                        cut_by_lmin.append((s_key[:-2], grp["group"], t))
                    continue

                w = float(t["weight"]) * (cat_mult if (is_target and args.catalysing) else 1.0)
                eligible_total_weight += w
                if is_target:
                    target_weight += w
                    matched_tiers.append((s_key[:-2], grp["group"], t, w))

    print(f"=== PoE2 Craft Odds: Corpus={args.corpus} | Side={args.side} | iLvl={args.ilvl} | Orb={orb_name} (L_min={l_min}) ===")
    if cut_by_lmin:
        print(f"WARNING — SAFETY GUARD #1: {len(cut_by_lmin)} target tier(s) EXCLUDED because natural ilvl < Orb L_min ({l_min}):")
        for sd, gl, t in cut_by_lmin:
            print(f"  [BLOCKED BY ORB FLOOR] ({sd}) T{t['tier']} (iLvl {t['ilvl']}, w={t['weight']}): {t['text']}")

    if eligible_total_weight <= 0 or target_weight <= 0:
        print(f"Result: 0.00% probability (Target Weight = 0 / Pool Weight = {eligible_total_weight:.0f}). DO NOT APPLY {orb_name}!")
        return 0

    p = target_weight / eligible_total_weight
    e_tries = 1.0 / p
    n_63 = math.ceil(math.log(1.0 - 0.6321) / math.log(1.0 - p)) if p < 1.0 else 1
    n_90 = math.ceil(math.log(0.10) / math.log(1.0 - p)) if p < 1.0 else 1

    prices = load_economy_prices()
    orb_ex = prices.get(orb_name.lower(), 1.0)
    e_cost_ex = e_tries * orb_ex
    p90_cost_ex = n_90 * orb_ex

    print(f"Eligible Pool Weight : {eligible_total_weight:,.1f}")
    print(f"Target Match Weight  : {target_weight:,.1f} ({len(matched_tiers)} matching tier(s))")
    print(f"Hit Probability (P)  : {p * 100:.3f}% (1 in {e_tries:.2f})")
    print(f"Tries (Mean / 90% CI): {e_tries:.2f} avg | {n_63} (63%) | {n_90} (90% bankroll floor)")
    print(f"Est. Cost (@ {orb_ex:.2f} Ex/orb): Mean = {e_cost_ex:.1f} Ex | 90th-Percentile Bankroll = {p90_cost_ex:.1f} Ex")
    if args.trade2_price_ex is not None:
        gate_limit = 0.80 * args.trade2_price_ex
        verdict = "CRAFT (Beats 0.80x Trade2 Gate)" if e_cost_ex <= gate_limit else "BUY ON TRADE2 (Crafting EV exceeds 0.80x Instant Buyout)"
        print(f"Buy-vs-Craft Verdict : {verdict} (E[Cost]={e_cost_ex:.1f} Ex vs 0.80*Trade2={gate_limit:.1f} Ex)")

    print("\nMatching Target Tiers:")
    for sd, gl, t, w in matched_tiers:
        print(f"  [{sd.upper()}] T{t['tier']} (iLvl {t['ilvl']:>2} | w={w:>6.0f} | {w/eligible_total_weight*100:>5.2f}%): {t['text']}")
    return 0


def cmd_import_plan(args) -> int:
    with open(args.file, "r", encoding="utf-8-sig") as f:
        plan = json.load(f)
    kind = plan.get("kind") or plan.get("Kind") or "unknown"
    name = plan.get("planName") or plan.get("profileName") or Path(args.file).stem
    edition = plan.get("gameEdition") or "PoE2"
    corpus = plan.get("corpus") or "Unknown"
    combos = plan.get("combos") or []
    policy = plan.get("policy") or {}
    print(f"=== Imported PoEconomics Plan: '{name}' ({kind}) ===")
    print(f"Edition: {edition} | Corpus: {corpus} | Mods Target: {plan.get('poolTargetCount')} | Undercut: {plan.get('undercutPct', 15)}%")
    if policy:
        print(f"Policy EV: ExpectedProfit={policy.get('expectedProfitDivine')} Div | ROI={policy.get('roi')} | ExpectedApplies={policy.get('expectedApplies')}")
    print(f"Desired Mods ({len(plan.get('desiredMods') or plan.get('selectedMods') or [])}):")
    for m in (plan.get("desiredMods") or plan.get("selectedMods") or [])[:15]:
        print(f"  - {m}")
    if combos:
        print(f"Priced Outcome Combinations ({len(combos)} total, showing top 10):")
        for c in combos[:10]:
            print(f"  - {c.get('label') or c.get('key')}: Sell={c.get('sellDivine')} Div | Undercut={c.get('undercutDivine')} Div | Profit={c.get('profitDivine')} Div")
    return 0


def main() -> int:
    p = argparse.ArgumentParser(description="PoE2 Offline Spawn-Weight, EV & Craft-Plan Advisor")
    sub = p.add_subparsers(dest="cmd", required=True)

    sub.add_parser("list-corpora", help="List all 82 PoE2 weighted modifier corpora")

    p_odds = sub.add_parser("odds", help="Compute exact single-draw probability, E[Tries], and 90%% bankroll")
    p_odds.add_argument("--corpus", required=True, help="Corpus name (e.g. Wands, Amulets, Boots_int, Sceptres)")
    p_odds.add_argument("--side", choices=["prefix", "suffix", "both"], default="both")
    p_odds.add_argument("--ilvl", type=int, default=82)
    p_odds.add_argument("--orb", default="exalt", help="Orb key (e.g. transmute, perfect_transmute, perfect_augment, exalt, perfect_exalt, chaos)")
    p_odds.add_argument("--match", required=True, help="Regex matching target mod text or group")
    p_odds.add_argument("--max-tier", type=int, default=0, help="Optional max tier number (e.g. 2 for T1-T2 only)")
    p_odds.add_argument("--block", action="append", help="Already-present mod group substring to exclude from denominator")
    p_odds.add_argument("--catalysing", action="store_true", help="Apply Omen of Catalysing Exaltation tag boost")
    p_odds.add_argument("--catalyst-quality", type=int, default=20, help="Catalyst quality pct (0-30)")
    p_odds.add_argument("--trade2-price-ex", type=float, default=None, help="Comparable Trade2 Instant Buyout price in Exalts")

    p_imp = sub.add_parser("import-plan", help="Parse an EconTrade / EconCrafter JSON craft plan")
    p_imp.add_argument("--file", required=True, help="Path to craft-plan JSON")

    args = p.parse_args()
    if args.cmd == "list-corpora":
        return cmd_list_corpora(args)
    if args.cmd == "odds":
        return cmd_odds(args)
    if args.cmd == "import-plan":
        return cmd_import_plan(args)
    return 0


if __name__ == "__main__":
    sys.exit(main())

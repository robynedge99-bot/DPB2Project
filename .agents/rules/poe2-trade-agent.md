---
trigger: model_decision
description: Dedicated PoE2 Trade2 Agent routing rule. Trigger whenever the user asks to find, search, price-check, compare, or upgrade Path of Exile 2 items, flasks, charms, jewels, or gear on Trade2.
---

# Dedicated PoE2 Trade2 Agent Routing

Whenever the user asks to find, search, price-check, or upgrade a Path of Exile 2 item (or asks for a Trade2 link):

1. **Read & Follow `.agents/skills/poe2-trade-agent/SKILL.md`** (or delegate to a dedicated `poe2-trade` subagent defined with `define_subagent` / `invoke_subagent` for multi-slot or deep trade research).
2. **Use `.agents/skills/poe2-trade-agent/scripts/Trade2AgentTool.py`** (and `.agents/skills/poe2-trade-agent/data/trade2_stats.json`) to resolve stat IDs, run Smart Hybrid searches (`127.0.0.1:17890` proxy when authenticated, or `0`-API-call unwrapped GZIP-Base64 weighted URLs), and enforce net swap-loss guards (`Gold`, `Level`, `Str`/`Dex`/`Int`, `Spirit`, `Resists`).
3. **Always present** a structured comparison table (when listings are fetched) + the unwrapped 1-click Weighted Trade2 link, and **always confirm with the user** before queuing any buy to `127.0.0.1:17889`.
4. **Trade2 `1.0` Filter Tricks & Rending Staff Price Benchmarks**:
   - **Reduced Attribute Requirements**: Search equipment/gem reduced attribute requirements by querying the *increased attribute requirements* stat filter with a **negative value** (`max: -<N>`).
   - **Rending Staff (`1.0 CoW`) Market Anchors**: Starter/mid endgame staff `~5–10 div`, T2 cast-speed base `~25 div`, T1 cast-speed base `~39 div`, finished endgame staves `40+ div`.

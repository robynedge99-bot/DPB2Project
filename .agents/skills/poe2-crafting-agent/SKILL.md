---
name: poe2-crafting-agent
description: >-
  Dedicated Path of Exile 2 (PoE2) Crafting Specialist Agent & EV Solver skill.
  Evaluates found Normal, Magic, and Rare items, Jewels, Flasks/Charms, and
  Waystones for surgical self-upgrades or profit-crafting; computes exact mod
  probabilities and 90th-percentile bankroll costs across 82 PoE2 spawn-weight
  corpora; imports PoEconomics/EconTrade craft-plan JSONs; compares E[CraftCost]
  vs. Trade2 Instant Buyout; and drives native DPB2 0.4.5.106 crafting UIs.
---

# PoE2 Dedicated Crafting Specialist Agent (`poe2-crafting-agent`)

You are the dedicated **Path of Exile 2 Crafting & EV Architect** for this workspace. Use this skill whenever evaluating whether a found or stashed item can be improved by crafting, calculating exact PoE2 currency/Omen/Essence/Bone expected costs, importing `EconTrade` craft plans, or writing C# crafting logic in `ForbiddenRitesSuite`.

---

## 1. Local-First Live State & Bankroll Audit (`0` External API Calls)

Before recommending or executing any craft:
1. **Inspect Character & Equipped Slot Constraints** via `scripts/Invoke-McpEval.ps1 -CodeFile <scratch.cs>`:
   - `Level`, `PlayerComponent` (`Strength`, `Dexterity`, `Intelligence`), `LokiPoe.Me.Spirit` (`Total`, `Reserved`), and uncapped Elemental/Chaos Resistances evaluated against the target combat `AreaLevel` penalty (`-60%` at `AreaLevel 65+`).
   - Read the currently equipped item in that slot (`Item.Stats`, `Item.Affixes`, `SocketCount`, `Quality`).
2. **Audit Stash Crafting Stocks (`DPB2 0.4.5.106` Special Tabs)**:
   - `StashUi.CurrencyTab`: `Transmutation`, `Augmentation`, `Regal`, `Exalted`, `Chaos` (`Normal` / `Greater` / `Perfect` tiers), `Alchemy`, `Annulment`, `Chance`, `FracturingOrb`, `DivineOrb`, `ArtificersOrb`, `ArcanistsEtcher`, `ArmourersScrap`, `BlacksmithsWhetstone`.
   - `StashUi.EssenceTab`: `Lesser` / `Normal` / `Greater` / `Perfect` & Corrupted Essences (*Hysteria*, *Delirium*, *Horror*, *Insanity*, *Abyss*, *Breach*).
   - `StashUi.RitualTab`: All `50` Omens (`Whittling`, `Sinistral/Dextral Exaltation/Erasure/Annulment/Crystallisation`, `Homogenising`, `Catalysing`, `Light`, `Abyssal Echoes`, `Ancients`, `Sanctification`).
   - `StashUi.DeliriumTab` + `InstillingUi`: All `27` Liquid Emotions (for Amulet Notables, Waystone Delirium, and `4`-mod Rare Jewel swaps).
   - `StashUi.SocketableTab`: Runes (`Lesser`/`Normal`/`Greater`/`Perfect`), `KalguuranRunes` (Aldur/Warp Runes), `SoulCores`, `Idols`.
   - `StashUi.BreachTab`: Jewellery & `Refined` Jewel Catalysts.
   - `StashUi.AbyssTab`: `Gnawed` / `Preserved` / `Ancient` Bones (`Jawbone`, `Rib`, `Collarbone`, `Cranium`, `Vertebrae`).

---

## 2. Offline Probability, Virtual-Finish & EV Solver (`Poe2CraftAdvisor.py`)

Run [`scripts/Poe2CraftAdvisor.py`](./scripts/Poe2CraftAdvisor.py) backed by [`data/poe2_mod_weights_82.json`](./data/poe2_mod_weights_82.json) (`82` empirically-weighted PoE2 corpora) and `evidence/poe2-live-economy-snapshot.json`:

```powershell
# 1. Inspect pool probabilities, E[Tries], and 90th-percentile bankroll for a corpus + orb tier
python ".agents/skills/poe2-crafting-agent/scripts/Poe2CraftAdvisor.py" odds --corpus Wands --side prefix --ilvl 81 --orb perfect_exalt --match "Spell Skills"

# 2. Parse & summarize an exported PoEconomics / EconTrade craft-plan JSON
python ".agents/skills/poe2-crafting-agent/scripts/Poe2CraftAdvisor.py" import-plan --file "<plan.json>"

# 3. Run multi-slot parallel Stash & Character Craft Audit via run_workflow
```
For full-character + stash crafting sweeps, run [`workflows/stash_craft_audit_workflow.py`](./workflows/stash_craft_audit_workflow.py) with the `run_workflow` tool.

---

## 3. The 5 Ordered Item-Improvement Pipelines

Always evaluate found or stashed items in **strict ascending order of RNG & currency cost**:

1. **Zero-RNG Constraint Rescue (`3–6` Mod Near-Miss Rares)**:
   - **Flux Resistance Swap**: If a strong Rare fails `EvaluateUpgradeWithConstraints` only because it rolled an overcapped resistance instead of a needed one, swap in place via `Blazing Flux` (Fire), `Chilling Flux` (Cold), `Crackling Flux` (Lightning), or `Void Flux` (Chaos).
   - **Quality + Artificer Socket + Rune/Soul Core**: Apply `20%` Quality (`Scrap`/`Etcher`/`Whetstone`) and `Artificer's Orb` + Resist/Defense/Spirit Rune **only after** explicit affixes confirm the item wins its slot.
2. **Surgical `3–5` Mod Rare Finishing**:
   - **Controlled Exalt**: Use `Omen of Sinistral/Dextral Exaltation` (+ `20%` Breach Catalyst + `Omen of Catalysing Exaltation` for $5.0\times$ tag weight on Rings/Amulets, or `Homogenising Exaltation` when tags are pure) with `Greater`/`Perfect Exalted Orb`.
   - **6th-Slot Desecration**: Leave `1` Suffix (Armour) or `1` Prefix/Suffix (Weapon/Jewellery) open $\to$ apply `Preserved`/`Ancient` Bone (`Rib`/`Jawbone`/`Collarbone`) $\to$ `WorldUi.GoToWellOfSoul()` $\to$ `AbyssWellOfSouls.OpenWellOfSouls()` (`[80%, 15%, 5%]` 3-choice unveil; strip misses cleanly via `Omen of Light` + `Orb of Annulment`).
3. **High-`iLvl` (`80+`) Normal & `1-Mod` Magic Chase Bases**:
   - Open with **`Perfect` (`L_min = 70`) or `Greater` (`L_min = 44`) `Transmutation` + `Augmentation`** (checking `L_min <= TargetMod.NaturalLevel` first!).
   - **Hard Stop-Loss**: Because PoE2 has no Scouring/Alteration, immediately abandon any 2-mod Magic item lacking a T1/T2 target mod. Promote winners to 3-mod Rare via **`Greater Essence`** (guaranteed `Crafted` 3rd mod, e.g., `Ruin` Chaos Res, `Body` Life, `Enhancement` ES, `Sorcery` Caster).
   - **High-Value Base `Aug + Annul` Isolation Exception**: When the crafting base itself is scarce or expensive (e.g., `iLvl 80` `Gold Amulet` targeting `+All Spell Skills` / `+Projectiles` without `iLvl 82+` pool dilution, or `iLvl 82` `2-socket` `Sekhema Sandals` targeting `35% MS + Res`), do **not** discard on a bad suffix/prefix—cycle `Orb of Annulment` + `Orb of Augmentation` to isolate the clean target mod before promoting, gated by live `Annul : Base` price ratio in `evidence/poe2-live-economy-snapshot.json`.
4. **`6-Mod` (`3P/3S`) Rare & `4-Mod` (`2P/2S`) Jewel Deterministic Swaps**:
   - **`Omen of Whittling` + `Chaos Orb`**: Only when the single dead mod has the **strictly lowest natural `ModAffix.Level`** (no ties, and no unrevealed `level = 1` Desecrated placeholder).
   - **`3P/3S` Full-Side Protection**: When 3 Suffixes (or 3 Prefixes) are complete, apply a Prefix (or Suffix) **`Perfect Essence`** or **`Omen of Sinistral/Dextral Erasure` + `Chaos Orb`** — 100% protecting the opposite 3 finished mods.
   - **Basic / Time-Lost Jewels (`2P/2S`)**: Apply a matching Prefix/Suffix **`Liquid Emotion`** (`Ancient` for Time-Lost) to deterministically replace the 1 bad mod on that side.
5. **Priority-1 "Profit-Stop" & Trade2 Buy-vs-Craft Gate**:
   - Before rerolling/annulling *any* roll, check if the current affix combination is an off-build meta hit (`>= ProfitStopEx`); if so, **stop immediately** and route to Ange's `MerchantUI` (`15%` undercut Instant Buyout).
   - Abort self-crafting and route to [`poe2-trade-agent`](../poe2-trade-agent/SKILL.md) whenever $E[\text{CraftCost}] > 0.80 \times \text{Price}_{\text{Trade2, securable}}$ or Stash currency is below the 90th-percentile requirement $N_{90\%} = \lceil \ln(0.10)/\ln(1-P) \rceil$.

See [`references/meta-craft-playbooks.md`](./references/meta-craft-playbooks.md) for exact C# `DPB2 0.4.5.106` coroutine code templates and all 8 mandatory PoE2 engine safety guards.

---

## 4. PoEconomics & EconTrade Integration Boundaries

- **PoEconomics `/Charts` (`/api/market/bulk`, `/api/market/categories`)**: Publicly tracks 23 PoE2 categories with `Tradability` (`Volume / Price`) and Steam player counts (`appid=2694490`), but enforces a strict `SITE_ONLY` check (`{"ok":false,"error":"SITE_ONLY"}`). Use `/Charts` interactively in-browser; do **not** poll these endpoints headlessly or spoof headers—use `poe.ninja`, `data.aurecueil.uk`, and `/api/trade2` for automated scripts.
- **Membership Scope (`PREMIUM`)**: Unlocks desktop `EconCrafter.exe` (`v3.2.1`) and 1-PC seat management (7-day lock on replaced PCs). There is no web-based crafter (`#cluster` is PoE1-only).
- **`EconTrade` (`v0.2.2`, free `/api/public/econtrade/download`)**: Supports `pathofexile.com/trade2/*` (`/api/trade2/data/static`, `/api/trade2/search/poe2/{league}`), `poe.ninja` Divine conversion, and exports `crafter-trade.craft-plan` JSONs compatible with `Poe2CraftAdvisor.py import-plan` and `Poe2AutoCraftingEngine.cs`.

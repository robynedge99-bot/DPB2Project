# 18. PoE2 Complete Crafting Encyclopedia, EV Math & DPB2 Bot Crafting Engine (`0.5.5+`)

> **Scope**: Definitive reference synthesizing **Craft of Exile 2 (`beta.craftofexile.com`, `v0.5.5.5`)**, **Path of Crafting (`pathofcrafting.net`)**, **PoE2DB (`/us/Crafting` + 14 subsystems)**, **Maxroll (`ZiggyD` / `CrouchingTuna` / `Tenkiei`)**, **Fextralife**, **Perra's Mobalytics Guide**, **Path of Craft 1 & 2 (`pathofcraft.net`)**, **PoEconomics & `#econtrade` (`poeconomics.com`)**, static reverse engineering of **`EconCrafter.exe` (`v3.2.1.0`)**, and native **`DreamPoeBot2` (`0.4.5.106+`)** C# crafting automation.

---

## 1. Fundamental PoE2 Crafting Laws & Economic Structure

1. **No Scouring & No Alteration Economy**:
   - GGG permanently removed `Orb of Scouring`, `Orb of Alteration`, `Orb of Fusing`, and `Chromatic Orb`.
   - Because Magic and Rare items can **never** be wiped back to clean bases, high-`iLvl` (`80–82+`) **Normal** and **1-mod Magic** chase bases (`Withered/Attuned/Siphoning Wand`, `Omen/Rattling Sceptre`, `Stellar/Bloodstone Amulet`, `Breach/Amethyst Ring`, `Heavy/Utility Belt`, pure-ES `Boots/Gloves/Helmets`) hold permanent consumable value, and **early stop-loss abandonment** on missed 2-mod Magic bases is mathematically mandatory.
2. **Affix & Guaranteed-Tag Capacities**:
   - **Standard Equipment**: Magic = `1P + 1S` (`2` max); Rare = `3P + 3S` (`6` max; Breach exotic jewellery like `Dusk`/`Gloam`/`Penumbra`/`Tenebrous` shift P/S caps; socketed `Serle's Triumph` Warp Rune adds `+1 Suffix`).
   - **Basic & Time-Lost Jewels**: Magic = `1P + 1S`; Rare = `2P + 2S` (`4` max; tierless `iLvl 1` pool).
   - **Flasks & Charms**: Magic-only (`1P + 1S`).
   - **Dual Deterministic Mod Caps (`Crafted` vs. `Desecrated`)**:
     - Greater, Perfect, and Corrupted Essences stamp a **`Crafted`** modifier — strict cap of **`1` Crafted modifier** per item (unless socketed with `Astrid's Creativity` Warp Rune for `+1 Crafted`).
     - Abyssal Preserved Bones stamp a **`Desecrated`** modifier — tracked separately with a cap of **`1` Desecrated modifier** per item (only `Omen of Putrefaction` overrides this to roll `6` Desecrated mods + Corrupted).
     - Therefore, **any Rare item can simultaneously carry `1 Crafted` (Essence) + `1 Desecrated` (Bone) deterministic modifier**!

---

## 2. Exact Engine Formulas (`coe2_calc_worker.js` & `Path of Crafting`)

### 2.1 Single-Draw Probability & Family Blocking
Given an item of level $L_{\text{item}}$ and an orb with minimum modifier level floor $L_{\min}$:
- Eligible pool $\mathcal{E}$ contains all tiers $k$ on open sides (`Prefix`/`Suffix`) satisfying:
  1. `k.ilvl <= L_item` and **`k.ilvl >= L_min`**
  2. `k.modgroup` is **not** already present on the item (rolling *any* tier of a family removes all tiers of that family from future denominators)
  3. Base tags (`spawnWeight = 0` or `CannotRollAttack`/`CannotRollCaster`) do not block `k`
  4. If `Homogenising Exaltation` / `Coronation` is active, `k` shares $\ge 1$ labelled tag with existing item modifiers.
- Effective weight & single-draw probability:
  $$W_{\text{eff}}(m) = W_{\text{base}}(m) \prod_{t \in \text{tags}(m)} M_t, \qquad P(\mathcal{T}) = \frac{\sum_{m \in \mathcal{T}} W_{\text{eff}}(m)}{\sum_{k \in \mathcal{E}} W_{\text{eff}}(k)}$$
- Expected tries, standard deviation, and confidence-interval bankroll floor ($C = 0.90$):
  $$E[N] = \frac{1}{P}, \qquad \sigma = \frac{\sqrt{1 - P}}{P}, \qquad N_{90\%} = \left\lceil \frac{\ln(0.10)}{\ln(1 - P)} \right\rceil$$

### 2.2 Verified Tiered-Currency `L_min` Cutoffs (`0.5.5.5`)

| Currency Family | Normal (`L_min`) | Greater (`L_min`) | Perfect (`L_min`) | Critical Guardrail |
| :--- | :---: | :---: | :---: | :--- |
| **`Orb of Transmutation`** | `0` | **`44`** | **`70`** | Never use `Perfect` (`70`) when target `ilvl < 70` (e.g., `T1 Spirit` on Amulet is `iLvl 54` $\to$ `0%` odds!). |
| **`Orb of Augmentation`** | `0` | **`44`** | **`70`** | Never use `Greater`/`Perfect` on Basic/Time-Lost Jewels (`iLvl 1` tierless mods). |
| **`Regal Orb`** | `0` | **`35`** | **`50`** | Prefer **`Greater Essence`** over Regal whenever a needed missing stat has a matching Essence. |
| **`Exalted Orb`** | `0` | **`35`** | **`50`** | Combine with `Sinistral`/`Dextral` + `Catalysing` (`20%` Catalyst) on Rings/Amulets. |
| **`Chaos Orb`** | `0` | **`35`** | **`50`** | Removes `1` random mod and adds `1` new mod. On a `3P/3S` Rare, `Sinistral`/`Dextral Erasure` 100% protects the opposite `3` mods. |

### 2.3 `Omen of Catalysing Exaltation` Quality Formula (`OmenOnExaltConsumeQuality`)
Consumes all Catalyst quality $Q$ matching tag $t_Q$ on Jewellery, `Grasping Mail`, or `Refined Catalyst` Jewels:
$$M(Q) = \begin{cases} 1 + 0.20\,Q & 0 \le Q \le 20\% \quad (\mathbf{5.0\times}\text{ weight at }20\%) \\ 5.0 + 0.12\,(Q - 20) & 20\% < Q \le 30\% \quad (\mathbf{6.2\times}\text{ weight at }30\%\text{ Vaal Infuser}) \end{cases}$$
*(If paired with `Omen of Greater Exaltation`, quality boosts **only the 1st** of the 2 added modifiers.)*

### 2.4 Abyssal Desecration & Well of Souls Mechanics
- **Bone Tiers**: `Gnawed` (`Max iLvl 64`), `Preserved` (any `iLvl`), `Ancient` (`L_min = 40`) across `Jawbone` (Weapon/Quiver/Focus), `Rib` (Armour), `Collarbone` (Jewellery), `Cranium` (Basic Jewel), and `Vertebrae` (Waystone).
- **Open-Slot vs. Full-Item Behavior**:
  - On `3–5` mod Rares: **adds** an unrevealed Desecrated modifier.
  - On `6`-mod (`3P/3S`) Rares (or full target side under `Sinistral/Dextral Necromancy`): **first annuls 1 random eligible non-fractured mod**, then adds the unrevealed Desecrated modifier.
  - `Essence of the Abyss` (`Mark of the Abyssal Lord`): Desecrating **always removes the Mark**, places the Desecrated mod on the Mark's side, and enforces $L_{\min} = \max(L_{\text{bone}}, \lfloor 0.40 \times \text{ilvl} \rfloor)$.
- **Well of Souls 3-Choice Pool Split (`[0.80, 0.15, 0.05]`)**:
  - `80%` $\to$ `1 Desecrated + 2 Base`, `15%` $\to$ `2 Desecrated + 1 Base`, `5%` $\to$ `3 Desecrated + 0 Base`.
  - Lich Omens (`Liege` = Amanamu, `Sovereign` = Ulaman, `Blackblooded` = Kurgal) force Pick #1 from that Lich pool; `Omen of Abyssal Echoes` grants `1` full reroll (`6` choices total); **`Omen of Light` + `Orb of Annulment`** cleanly removes a failed Desecrated mod without risking the other `5` affixes.
- **Hard Slot Exclusions**:
  - **Body Armour, Helmets, Gloves, and Boots have ZERO Desecrated Prefixes** (Suffixes only!).
  - **Sceptres have ZERO exclusive Desecrated modifiers**.

### 2.5 Fluxes, Liquid Emotions, Sanctification & Recombinator Reference
- **Fluxes (*Return of the Ancients* / `0.5.x`)**: `Blazing Flux` ($\to$ Fire), `Chilling Flux` ($\to$ Cold), `Crackling Flux` ($\to$ Lightning), `Void Flux` (Elemental $\to$ Chaos). Works on hybrid Desecrated `Elemental + Chaos` resists as well.
- **Liquid Emotions (`27` Delirium Items)**:
  1. Instil `875` Passive Tree Notables onto Amulets via `InstillingUi`.
  2. Instil Delirium layers (`7%–50%`) onto Waystones.
  3. **Deterministic `4`-Mod Jewel Swaps**: `Diluted/Normal/Concentrated/Potent` Emotions on Basic Jewels (and `Ancient` Emotions on Time-Lost Jewels) remove `1` mod and stamp `1` guaranteed Delirium Jewel mod (replacing *only* a Suffix when applied to a full `2P/2S` Jewel with a Suffix Emotion!).
- **Sanctification**: `Omen of Sanctification` + `Divine Orb` multiplies each explicit roll independently by $U \sim \text{Uniform}[0.78, 1.22]$ and permanently locks the item.
- **Legacy CoE Bug Note**: `www.craftofexile.com/?game=poe2` (`coe_poe2.js` lines 1953–1965) swaps `dextral` and `sinistral` in Calculator mode; always validate against `beta.craftofexile.com/?game=poe2` or our local [`.agents/skills/poe2-crafting-agent/scripts/Poe2CraftAdvisor.py`](../.agents/skills/poe2-crafting-agent/scripts/Poe2CraftAdvisor.py).

---

## 3. External Crafting Suites & `EconCrafter.exe` (`v3.2.1.0`) Teardown

| Suite | Mechanism | Key Strengths & Reusable Patterns for `ForbiddenRitesBot` |
| :--- | :--- | :--- |
| **`PoEconomics` + `EconTrade` (`v0.2.2`)** | Chrome Extension (`pathofexile.com/trade2`) + Web Analytics | **`Sellers` Bulk Floor Scanner** (`-40% vs cheapest 10%` + `<= 250`-char `"!Corrupted" "!Fractured" "!Crafted"` stash regex, GGG rate-limited `3/5s` search & `6/4s` fetch) and **`Crafts` Isolated Combo Prober** exporting live undercut-priced **`crafter-trade.craft-plan` JSONs**. *(Note: `/Charts` `/api/market/*` endpoints enforce `SITE_ONLY` and are browser-only; Premium unlocks `EconCrafter.exe`, not a web crafter.)* |
| **`EconCrafter.exe` (`v3.2.1.0`)** | `.NET 7.0.20` Single-File Bundle (`SHA-256: e4816308...839269`) using Win32 `SendInput` + `Ctrl+C` | **Quarantined from Live Co-Execution** (fights `SoftMagic.dll` cursor/clipboard/focus). However, its `82` embedded PoE2 weighted mod corpora (`9,301` tiers) are extracted into [`.agents/skills/poe2-crafting-agent/data/poe2_mod_weights_82.json`](../.agents/skills/poe2-crafting-agent/data/poe2_mod_weights_82.json) for offline C#/Python EV math! *(Note: 1-PC membership seat; moving PCs triggers a 7-day lock on the old PC.)* |
| **`Path of Craft 2` (`v0.0.30`)** | Python Coordinate Clicker + `Ctrl+C` + Tesseract OCR | **OR-of-AND `Group Craft` Stop Blocks** (stop & sell whenever an off-build meta combo hits) and **Batch Waystone Chain Pipeline** (`Alch` $\to$ Omen + `Exalt` $\to$ `3x Emotions` $\to$ `Vertebrae` + priority-ranked Well of Souls unveil). |

---

## 4. `DPB2 0.4.5.106+` Native C# Bot Crafting Architecture

1. **Zero-OCR Memory & Stash Tab Mapping**:
   - Read affixes directly via `Item.Affixes` (`ModAffix.Level`, `IsPrefix`, `IsSuffix`, `IsFractured`, `Values`, `Stats`) and `Item.Stats` (normalized via `evidence/poe2-stat-scales.json`).
   - Access all 7 special tabs directly via `StashUi.CurrencyTab`, `EssenceTab`, `RitualTab`, `DeliriumTab`, `SocketableTab`, `BreachTab`, and `AbyssTab`, plus `InstillingUi`, `ReforgingBenchUi`, `DisenchantUi`, `TheGenesisTreeUi`, and `AbyssWellOfSouls`.
2. **3-Phase Execution Roadmap**:
   - **Phase 1 (Surgical Self-Upgrade Finisher & Endgame Sustain)**: Loot compact `iLvl 80+` Chase Bases & Jewels even when `Gold >= 25k`; route near-miss `1–2` mod Magics & `3–5` mod Rares to a `"CRAFT"` stash tab / Virtual Finish Solver (`Flux` swaps $\to$ Controlled Exalt $\to$ `Preserved Bone` + Well of Souls $\to$ Quality + Socket + Rune); batch-juice Waystones + Amulet `InstillingUi` anointing + EV-gated `ReforgingBenchUi` `3-to-1`.
   - **Phase 2 (Priority-1 "Profit-Stop" $\to$ Ange `MerchantUI`)**: Before any reroll/annul, check rolled affixes against multi-build meta templates; route valuable off-build hits directly to `Poe2MarketAndMerchantEngine` (`15%` undercut Instant Buyout).
   - **Phase 3 (Dedicated Stash Profit-Plan Crafting)**: Native C# executor for imported `EconTrade` `crafter-trade.craft-plan` JSON profiles under our 3-Tier Bankroll Policy (`<= 20%` liquid Exalt cap, `>= 50 Ex` & `>= 30,000 Gold` reserve floors, `E[Cost] <= 0.80x Trade2`).

---

## Community Ecosystem References (2026-12 Audit)

- **`IgorBabayan/exile-lens`** (`MIT`, `.NET 10`): Versioned JSON-driven **Disenchantment / Salvage / Vendor** reward rule schemas (`RewardRules.cs`) and numeric `WarnAt` / `DangerAt` **Waystone Modifier** thresholds (`MapModifierAnalyzer.cs`).
- **Faustus / Alva Currency Exchange Gold Fees (`CurrencyExchange.datc64`)**: Per-unit Gold fees (`20` to `2,000+` Gold/unit, e.g. `Exalted Orb = 120`, `Chaos Orb = 160`, `Divine Orb = 800`, `Aldur's Legacy = 1500`) are charged strictly per unit of the **received** item. Indexed in `ForbiddenRitesMarketApp/Data/CurrencyExchangeGoldFees.json` from `poe2db.tw/us/Currency_Exchange`.
- **Desecration / Well of Souls (`Gnawed` / `Preserved` / `Ancient`) & `0.5.x` Crafting Odds**: Referenced in `Dboire9/POE2_HTC` (`0.5` weight overrides & tablet tiers) and `bobcodeemail/PoE2Companion` (3-pick Desecration & Omen pool modeling).

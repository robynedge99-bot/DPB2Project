# Path of Exile 2 Item Filtering, Weighted Sum Evaluation & Build Upgrade Intelligence

> **Reference Module**: Architectural guide and mathematical reference for **Path of Exile 2 (PoE2)** loot filtering, **Weighted Sum (V1/V2)** item scoring, **Path of Building 2 (`PathOfBuilding-PoE2`)** partial-derivative weight generation, and **DreamPoeBot2 (DPB2)** zero-hover memory inspection.

---

## 1. The 3-Stage PoE2 Item Evaluation Funnel

In Path of Exile 2's client-server architecture, **unidentified items on the ground do not expose their rolled explicit affixes to the client** until they are identified (via Scrolls of Wisdom or Doryani / The Hooded One in town/hideout). Consequently, automated item intelligence operates as a **3-Stage Funnel**:

```
[Stage 1: Pre-Pickup (Ground)] ──► [Stage 2: Post-ID (Inventory)] ──► [Stage 3: Build Upgrade / Routing]
 • BaseItemType & DropLevel         • Weighted Sum V1/V2 Scoring       • Marginal Utility (ΔDPS / ΔEHP)
 • Rarity, ilvl, Sockets, Quality   • Pseudo-Stat Aggregation          • Attribute / Spirit / Resist Solver
 • Native .filter Label Visibility  • Open Prefix/Suffix Craft Check   • Equip vs. Stash vs. Salvage/Gold
```

---

## 2. Stage 1: Ground Filtering & Base-Type Tiering (Pre-Identification)

Before picking up a [`WorldItem`](dpb2-web-api-catalog-1052.md#L1107-L1109), the bot can inspect its wrapped [`Item`](dpb2-web-api-catalog-1052.md#L1023) entity without hovering:

| Property / API | DPB2 Type / Source | Role in Pre-Pickup Filtering |
| :--- | :--- | :--- |
| `worldItem.Item.Rarity` | [`Rarity`](dpb2-web-api-catalog-1052.md#L885) (`Normal`, `Magic`, `Rare`, `Unique`, `Currency`, `Gem`) | Separates currency/gems/uniques from rare/magic crafting bases. |
| `worldItem.Item.ItemLevel` | `int` | Determines maximum rollable affix tiers (e.g., `ilvl >= 75`, `79`, `82` breakpoints on [`PoE2DB`](https://poe2db.tw/us/Modifiers)). |
| `worldItem.Item.BaseItemType` | `reports/03-poe2-memory-offsets-and-sdk.md` | Provides `MetadataId`, `DropLevel`, `Width`, and `Height`. Distinguishes endgame *Expert* / *Advanced* bases from low-tier act bases. |
| `worldItem.Item.SocketCount` & `Quality` | `int` | Items with `SocketCount >= 1` or `Quality > 0` salvage into **Artificer's Orbs**, **Armourer's Scraps**, **Blacksmith's Whetstones**, or **Arcanist's Etchers** at [`SalvageBenchUi`](../.agents/skills/dpb2-sdk-navigator/references/lokipoe-api-cheatsheet.md#L71). |
| `worldItem.Item.Components.UltimatumKeyComponent` | [`UltimatumKey`](dpb2-web-api-catalog-1052.md#L1100) | Reads Inscribed Ultimatum `AreaLevel`, `NumberOfTrials`, and `TrialHint` directly without opening tooltips. |
| `WorldItem.WorldItemLabelClass` | [`WorldItemLabelClass`](dpb2-web-api-catalog-1052.md#L1109) | Reflects whether the PoE2 client's active `.filter` file (e.g., **FilterBlade**) rendered or hid the ground label. |

### External Ground Filter Tools
- **[FilterBlade for PoE2 (`filterblade.xyz/?game=Poe2`)](https://www.filterblade.xyz/?game=Poe2)**: Compiles NeverSink strictness matrices and live economy tiering into native `.filter` files.
- **[`PHILter2` (`philtomation.de/philter2`)](https://philtomation.de/philter2)**: DPB2 ecosystem tool providing guarded unique-item live filtering to prevent leaving multi-divine unique bases on the ground.

---

## 3. Stage 2: Post-Identification "Weighted Sum" Scoring

Once an item is identified, rigid boolean rules (`Life >= 100 AND FireRes >= 35 AND ColdRes >= 35`) fail because they discard high-value items that miss a single stat by 1–2 points while rolling top-tier values on other synergistic stats.

Modern PoE2 trade and overlay tools solve this using **Weighted Sum V1 and V2** linear scoring models.

### 3.1 Mathematical Model: Weighted Sum V1 vs. V2

Let $S(I)$ be the vector of normalized stats (or pseudo-stats) on item $I$, and $w_s$ be the build-specific weight assigned to 1 unit of stat $s$:

$$\text{WeightedScore}(I) = \sum_{s \in S(I)} w_s \cdot \text{Value}(I, s) + \text{LocalBaseScore}(I)$$

- **Weighted Sum V1 (Hard Gates + Weighted Sum)**:
  Requires every mandatory stat $m \in M_{\text{req}}$ to meet a hard minimum $\text{Value}(I, m) \ge \text{Min}_m$ (for example, `MovementSpeed >= 25%` on Boots), and then ranks passing items by $\text{WeightedScore}(I) \ge \tau$.
- **Weighted Sum V2 (Soft Compensatory Sum)**:
  Eliminates brittle per-stat gates so an exceptional roll on one stat (e.g., `+35 Spirit` or `+38% Chaos Resistance`) can compensate for a lower roll on another stat as long as $\text{WeightedScore}(I) \ge \tau$.

### 3.2 Weapon & Armour Local Base Normalization

Before summing explicit stat weights, local item properties must be converted into normalized base scores:
1. **Attack Weapons (Bows, Crossbows, Quarterstaves, Maces, Spears)**:
   $$\text{PhysicalDPS}(I) = \frac{\text{MinPhysicalDamage} + \text{MaxPhysicalDamage}}{2} \times \text{AttacksPerSecond}$$
   $$\text{TotalWeaponDPS}(I) = (\text{PhysicalDPS}(I) \times w_{\text{pdps}}) + (\text{ElementalDPS}(I) \times w_{\text{edps}})$$
    multiplied by a critical strike scalar $1 + (\text{CritChance} - \text{BaseCrit}) \cdot w_{\text{crit}}$.
2. **Caster / Minion Weapons (Wands, Staves, Sceptres, Foci)**:
   Anchored on **`+Level of all [Spell / Minion / Elemental] Skills`** (typically weighted equivalent to `80–150` standard stat points per `+1` level), plus `% Spell Damage`, `Cast Speed`, `Spirit`, and `Mana / Mana Regen`.
3. **Armour Pieces (Helmets, Body Armours, Gloves, Boots, Shields)**:
   $$\text{LocalDefenseScore}(I) = (\text{ArmorValue} \cdot w_{\text{ar}}) + (\text{EvasionValue} \cdot w_{\text{ev}}) + (\text{EnergyShieldValue} \cdot w_{\text{es}})$$

### 3.3 Reference Open-Source PoE2 Valuation Tools
1. **[Path of Building 2 (`PathOfBuildingCommunity/PathOfBuilding-PoE2`)](https://github.com/PathOfBuildingCommunity/PathOfBuilding-PoE2)**:
   - In `src/Classes/TradeQueryGenerator.lua`, PoB2 calculates exact build weights via **finite-difference marginal utility**: it perturbs each candidate stat by $+1$ unit against the character's loaded passive tree and `SkillGemPanelUi` skills, measuring:
     $$w_s = \frac{\Delta \text{FullDPS}}{\text{BaseFullDPS}} + \alpha \cdot \frac{\Delta \text{TotalEHP}}{\text{BaseTotalEHP}}$$
   - Clicking **"Trade for these items"** in PoB2 exports these exact weights for every gear slot.
2. **[Exiled Exchange 2 (`Kvan7/Exiled-Exchange-2`)](https://github.com/Kvan7/Exiled-Exchange-2)**:
   - Open-source TypeScript/Electron PoE2 overlay (`Awakened PoE Trade` port for PoE2). Its `stats.ndjson` and parser normalize hybrid modifiers into **Pseudo-Stats** (`+# total maximum Life`, `+#% total Elemental Resistance`, `+# to all Attributes`).
3. **[Sidekick (`Sidekick-Poe/Sidekick`)](https://github.com/Sidekick-Poe/Sidekick)**:
   - Open-source **C# / .NET** PoE2 companion overlay implementing item text parsing, pseudo-stat aggregation, and weighted trade API queries.

---

## 4. Stage 3: Constrained Build Upgrade Solver (Auto-Equip Safety)

A candidate item $I_{\text{new}}$ with a higher raw $\text{WeightedScore}$ than the currently equipped item $I_{\text{old}}$ in the same slot **can still brick a character** if equipped blindly. Any automated upgrade evaluator MUST enforce **three hard post-swap constraints**:

### Constraint 1: Attribute Requirement Floor (`Str`, `Dex`, `Int`)
Swapping out an item that grants `+30 Intelligence` or `+25 Strength` can drop the character below the attribute requirement of their equipped weapons, armour, or active/support gems in [`SkillGemPanelUi`](sdk-public-api.md#L147):
$$\forall a \in \{\text{Str}, \text{Dex}, \text{Int}\}: \quad \text{PlayerAttr}_a - \text{ItemAttr}_a(I_{\text{old}}) + \text{ItemAttr}_a(I_{\text{new}}) \ge \max_{E \in \text{Equipped} \cup \text{Gems}} \text{Req}_a(E)$$
- **DPB2 APIs**: `Item.RequiredStrForLevel(level)`, `Item.RequiredDexForLevel(level)`, `Item.RequiredIntForLevel(level)`, `InventoryControlWrapper.GetStrRequirement(localId)`.

### Constraint 2: PoE2 Spirit Reservation Budget (`LokiPoe.Me.Spirit`)
In Path of Exile 2, persistent buffs, heralds, meta-gems, and permanent minions reserve **Spirit** rather than Mana. Sceptres, Body Armours, and Amulets frequently roll flat/percent Spirit.
- Read `evidence/dpb2-0.4.5.103-core-and-new-apis.json` (`SpiritData`: `Total`, `Reserved`, `Available`).
- Enforce:
  $$\text{Spirit.Total} - \text{SpiritGranted}(I_{\text{old}}) + \text{SpiritGranted}(I_{\text{new}}) \ge \text{Spirit.Reserved}$$

### Constraint 3: Piecewise Resistance Cap Valuation (`75%` Cap)
Elemental resistances (`Fire`, `Cold`, `Lightning`) have non-linear utility centered at the `75%` cap (or higher max-res cap):
- **Uncapped (`< 75%`)**: Every $1\%$ of resistance reduces incoming elemental damage exponentially as it approaches $75\%$ $\rightarrow$ **High Weight ($w_{\text{uncapped}} \approx 2.5$)** and **Swap Deficit Penalty ($-4.0$ per $\%$ dropped below $75\%$)**.
- **Overcapped (`> 75%`)**: Only protects against Elemental Weakness / Exposure $\rightarrow$ **Low Buffer Weight ($w_{\text{overcap}} \approx 0.25$ up to $105\%$, $0$ thereafter)**.

---

## 5. DPB2 Zero-Hover Memory Inspection APIs

Unlike external clipboard tools that send `Ctrl+C` over hovered items, DPB2 reads item components (`ObjectMagicProperties`, `Mods`, `LocalStats`, `Base`, `Sockets`, `Quality`) directly from PoE2 memory:

| Class / Member | Signature / Type | Memory Source & Usage Notes |
| :--- | :--- | :--- |
| `evidence/dpb2-0.4.5.103-core-and-new-apis.json` | `IEnumerable<ModAffix>` | Explicit and implicit rolled affixes (`ModAffix`: `DisplayName`, `InternalName`, `Level`, `IsPrefix`, `IsSuffix`, `Values`). |
| `reports/03-poe2-memory-offsets-and-sdk.md` | `Dictionary<StatTypeGGG, int>` | Aggregated stat dictionary from `ObjectMagicProperties` (`0x01F8: nativeVector_3StatDict`). Localization-independent! |
| `evidence/dpb2-0.4.5.103-core-and-new-apis.json` | `Dictionary<string, StatTypeGGG>` | Maps stat ID strings to `StatTypeGGG` enum values at startup. |
| `evidence/dpb2-0.4.5.103-core-and-new-apis.json` | `ArmorValue`, `BaseArmor`, `BaseEvasion`, `BaseEnergyShield` | Pre-computed local defense values on `Item`. |
| `evidence/dpb2-0.4.5.103-core-and-new-apis.json` | `AttacksPerSecond`, `BaseCritialStrikeChance`, `BaseMinPhysicalDamage`, `BaseMaxPhysicalDamage` | Weapon attack speed, critical chance, and damage bounds. |
| [`Item.RenderArt`](dpb2-web-api-catalog-1052.md) | `string` (`RenderItem.ResourcePath`) | Exposes the 2D/3D art path of an item **even while unidentified on the ground**, allowing exact Unique item identification before pickup (`PHILter2`-style filtering). |
| [`WorldItem.WorldItemLabel`](dpb2-web-api-catalog-1052.md) | `WorldItem.WorldItemLabelClass` | Exposes `HideLabel()`, `ShowLabel()`, and `IsLabelVisible` to hide unwanted unidentified uniques directly in-game. |
| `evidence/dpb2-0.4.5.103-core-and-new-apis.json` | `ViewItemsInInventory(ShouldViewItemDelegate, Func<bool>)` | **Only needed** when reading `GetItemGoldCost`, `GetItemGoldSellPrice`, or `GetItemCost` (because PoE2 builds gold/merchant prices lazily inside UI tooltips). Never needed for affix/stat evaluation! |

---

## 6. Unidentified Unique `RenderArt` Discrimination & Live Economy APIs

### 6.1 How Unidentified Uniques on Shared Bases Are Distinguished (`RenderArt` + `poe2scout`)
Standard PoE2 `.filter` files cannot distinguish between multiple Unique items that share the same `BaseType` while unidentified on the ground (e.g., `Headhunter` vs. `Waistgate` vs. `Zerphi's Genesis` on `Heavy Belt`).
However:
1. In PoE2 client memory, `worldItem.Item.RenderArt` (`item.Components.RenderItemComponent.ResourcePath`) contains the unique-specific 2D art asset path (e.g., `2DItems/Belts/Uniques/Headhunter`).
2. Every Unique entry returned by **`poe2scout.com`** (`https://api.poe2scout.com/poe2/Leagues/{league}/Uniques/ByCategory`) includes a PoE CDN `IconUrl` whose Base64 segment decodes to `{"f":"2DItems/...","w":...,"h":...,"realm":"poe2"}`.
3. Matching `worldItem.Item.RenderArt` against the decoded `"f"` (`RenderArtKey`) in `evidence/poe2-unique-renderart-catalog.json` (`401` PoE2 Uniques) identifies the exact Unique item and its live Exalted Orb market price **while it is still unidentified on the ground**:

| Shared Base Type | Unique Item Name | Live Price (`Ex`) | Decoded `RenderArtKey` (`item.RenderArt` Substring) | Ground Filter Action |
| :--- | :--- | ---: | :--- | :--- |
| **`Wide Belt`** | **The Gnashing Sash** | `846,343.9 Ex` | `2DItems/Belts/Uniques/GnashingSash` | **KEEP / LOOT IMMEDIATELY** |
| **`Wide Belt`** | Byrnabas | `1.0 Ex` | `2DItems/Belts/Uniques/Byrnabas` | `HideLabel()` or Disenchant |
| **`Wide Belt`** | Birthright Buckle | `1.0 Ex` | `2DItems/Belts/Uniques/BirthrightBuckle` | `HideLabel()` or Disenchant |
| **`Stellar Amulet`** | **Strugglescream** | `10,526.0 Ex` | `2DItems/Amulets/Uniques/DeliriumAmulet` | **KEEP / LOOT IMMEDIATELY** |
| **`Stellar Amulet`** | **Astramentis** | `2,167.1 Ex` | `2DItems/Amulets/Uniques/Astramentis` | **KEEP / LOOT IMMEDIATELY** |
| **`Stellar Amulet`** | Fixation of Yix | `3.0 Ex` | `2DItems/Amulets/Uniques/FixationOfYix` | `HideLabel()` or Disenchant |
| **`Stellar Amulet`** | Hinekora's Sight | `1.0 Ex` | `2DItems/Amulets/Uniques/HinekorasSight` | `HideLabel()` or Disenchant |
| **`Amethyst Ring`** | **Original Sin** | `1,083.6 Ex` | `2DItems/Rings/Uniques/OriginalSin` | **KEEP / LOOT IMMEDIATELY** |
| **`Amethyst Ring`** | Ming's Heart / Blackflame | `1.0 Ex` | `2DItems/Rings/Uniques/MingsHeart` / `Blackflame` | `HideLabel()` or Disenchant |
| **`Heavy Belt`** | **Headhunter** | `774.0 Ex` | `2DItems/Belts/Uniques/Headhunter` | **KEEP / LOOT IMMEDIATELY** |
| **`Heavy Belt`** | Waistgate / Zerphi's Genesis | `2.0 Ex` | `2DItems/Belts/Uniques/Waistgate` / `ZerphisGenesis` | `HideLabel()` or Disenchant |
| **`Jade Amulet`** | **Choir of the Storm** | `309.6 Ex` | `2DItems/Amulets/Uniques/ChoirOfTheStorm` | **KEEP / LOOT IMMEDIATELY** |
| **`Jade Amulet`** | **Defiance of Destiny** | `154.8 Ex` | `2DItems/Amulets/Uniques/DefianceOfDestiny` | **KEEP / LOOT IMMEDIATELY** |
| **`Jade Amulet`** | Surefooted Sigil | `2.0 Ex` | `2DItems/Amulets/Uniques/SurefootedSigil` | `HideLabel()` or Disenchant |
| **`Sapphire Ring`** | **Dream Fragments** | `134.3 Ex` | `2DItems/Rings/Uniques/DreamFragments` | **KEEP / LOOT IMMEDIATELY** |
| **`Sapphire Ring`** | Whisper of the Brotherhood | `1.0 Ex` | `2DItems/Rings/Uniques/WhisperOfTheBrotherhood` | `HideLabel()` or Disenchant |

---

### 6.2 External PoE2 Economy, Pricing & Arbitrage Websites

| Website / Endpoint | Extracted Artifacts & Formulas | DPB2 Integration Role |
| :--- | :--- | :--- |
| **1. `poe2scout.com`**<br>(`https://api.poe2scout.com/openapi/v1.json`) | - `evidence/poe2scout-openapi-v1.json`<br>- `evidence/poe2-unique-renderart-catalog.json` (`401` Uniques with `RenderArtKey` & `CurrentPriceEx`) | Maps `item.Metadata` and `item.RenderArt` to live Exalted/Chaos/Divine exchange rates across 20 Currency categories and 7 Unique categories. |
| **2. `pathofprofits.com`**<br>(`https://pathofprofits.com/currency-exchange-poe2.html`) | - **Exact Faustus Gold Fee Table (`poe2GoldFees` per unit received)**: Wisdom (`1g`), Transmutation (`50g`), Regal (`120g`), Exalted (`120g`), Chaos (`160g`), Vaal (`160g`), Augmentation (`200g`), Alchemy (`200g`), Divine (`800g`), Chance (`1,000g`), Annulment (`1,000g`), Artificer's Orb (`1,000g`).<br>- **3-Leg Triangle Arbitrage Formula**: $A \to B \to C \to A$ with `Math.floor` whole-unit rounding per leg, $\ge 10\times$ hourly volume filter, ranked by $\text{Divines} / 100\text{k Gold}$. | Drives automated `LokiPoe.InGameState.CurrencyExchangeUi` (Faustus) currency liquidation and triangle flipping whenever character Gold reserves are sufficient. |
| **3. `poe2.ai`**<br>(`https://poe2.ai/`) | - `/craft` (Craft Appraiser), `/waystones` (Alch $\to$ Exalt $\to$ Vaal & Precursor Tablet EV), `/filter` (Live currency-tiered filter), `/overlay` (`RitualFavorsUi` & `RuneshapeConbinationsUi` reward pricing), `/optimizer` (DPS/EHP gain per Exalted Orb). | Evaluates whether an item in `RitualFavorsUi` is worth deferring/buying with Tribute and whether a craftable base is worth slamming. |
| **4. `poestash.com` & `wealthyexile.com`** | - Bulk stash tab net-worth valuation and Divines/hour session telemetry. | Benchmarks stash tab liquidation priorities via Faustus (`CurrencyExchangeUi`). |
| **5. `pathofexile.com/trade2` (`#weight` / `#weight2`)** | - Client-side `pako.inflateRaw(base64UrlDecode(hash))` trade query state containing `stat_filters` with per-affix `weight` and `weight2` (`min` sum threshold). | Imports build-specific stat weight profiles directly into `BuildWeightProfile` (`Poe2ItemEvaluator`). |

---

## 7. Complete Hideout / Town Disposition Router (Zero Inventory & Stash Bloat)

To prevent the bot's backpack (`InventoryUi.InventoryControl_Main`) and Stash (`StashUi`) from filling with junk, every evaluated item is assigned a deterministic `ItemDisposition` action executed when visiting Town or Hideout:

```mermaid
flowchart LR
    ITEM["Evaluated Inventory Item"] --> D1{"Equipped Slot Upgrade?<br/>(Passes Str/Dex/Int, Spirit, 75% Res)"}
    D1 -->|"Yes"| EQUIP["Auto-Equip Swap<br/>(Old item re-evaluated for Stash/Sink)"]
    D1 -->|"No"| D2{"Trade / Keep Value >= MinExThreshold?<br/>(High WeightedScore or Valuable Unique)"}
    D2 -->|"Yes"| STASH["Stash in Affinity / Trade Tab<br/>(StashUi + TradePriceItemDialogUi)"]
    D2 -->|"No"| D3{"Has Sockets >= 1 or Quality > 0?"}
    D3 -->|"Yes"| SALVAGE["Salvage Bench (SalvageBenchUi)<br/>-> Artificer's Shards / Scraps / Whetstones / Etchers"]
    D3 -->|"No"| D4{"Junk Unique or Need Chance/Regal Shards?"}
    D4 -->|"Yes (Unique or Gold > Floor)"| DISENCHANT["Disenchant (DisenchantUi)<br/>-> Chance Shards (Uniques) / Regal Shards (Rares)"]
    D4 -->|"No (Gold < Floor)"| VENDOR["Vendor Sell (NpcDialogUi -> Sell)<br/>-> Raw Gold for Faustus & Gambling"]
```

| Disposition Enum | Trigger Condition | Target DPB2 UI Wrapper | Economic Output |
| :--- | :--- | :--- | :--- |
| **`EquipUpgrade`** | `EvaluateUpgrade` returns `IsValidUpgrade == true` (`ScoreGain > 0` + passes Attribute, Spirit, and `75%` Resist guards). | `LokiPoe.InGameState.InventoryUi` | Immediate character power progression; old item is recycled into the disposition pipeline. |
| **`KeepOrTradeStash`** | Stackable Currency/Runes/Tablets/Relics, Uniques with `CurrentPriceEx >= MinUniqueEx`, or Rares with `TotalScore >= StashScoreThreshold`. | `LokiPoe.InGameState.StashUi` (`CurrencyTab`, `SocketableTab`, `FragmentTab.Tablets`, `RelicTab`) | Preserves all valuable drops and crafting materials without cluttering tabs with junk rares. |
| **`SalvageBench`** | Non-kept weapon/armour with `SocketCount >= 1` or `Quality > 0`. | `LokiPoe.InGameState.SalvageBenchUi` | Generates **Artificer's Shards/Orbs**, **Armourer's Scraps**, **Blacksmith's Whetstones**, and **Arcanist's Etchers**. |
| **`ReforgeThreeToOne`** | 3x bad-rolled Waystones, Precursor Tablets, or Jewels of the same base/tier. | `LokiPoe.InGameState.ReforgingBenchUi` | Rerolls 3 junk items into 1 fresh uncorrupted item. |
| **`DisenchantForShards`** | Low-value Uniques (`< 5 Ex` when needing **Chance Shards**) or junk Rares when player Gold is comfortably above the reserve floor. | `LokiPoe.InGameState.DisenchantUi` | Converts trash Uniques into **Chance Shards** (`10` = `1` Orb of Chance for `Heavy Belt` / `Stellar Amulet`) and Rares into **Regal Shards**. |
| **`SellForGold`** | Junk Magic/Rare items when character Gold is below the target reserve (e.g. `< 50,000g` for Faustus fees). | `LokiPoe.InGameState.NpcDialogUi` / `MerchantUI` | Replenishes **Gold** required for `CurrencyExchangeUi` (`poe2GoldFees`) and NPC gambling. |
| **`DropOnGround`** | Backpack is full mid-map and a higher-value item drops on the ground (`CandidateValue > LowestInventoryItemValue`). | `LokiPoe.InGameState.InventoryUi` -> Drop | Prevents full-backpack lockouts during juicy maps. |

---
name: dpb2-crafting-and-economy
description: >-
  Automate Path of Exile 2 (PoE2) crafting pipelines (ReforgingBenchUi 3-to-1 and
  Aldur's Legacy recipes, Omen meta-crafting, Normal/Greater/Perfect currencies,
  Essences, Preserved Bone Desecration, Liquid Emotion Amulet Instilling), live
  CurrencyExchangeUi pricing/arbitrage (poe.ninja 13 categories +
  data.aurecueil.uk bid/ask spread), <250-char stash/waystone regex generation,
  and GGG /api/trade2 5-window rate-limiting in DreamPoeBot2 (DPB2).
---

# DPB2 PoE2 Crafting, Reforging & Currency Exchange Automation Skill (`dpb2-crafting-and-economy`)

Use this skill whenever building or updating DreamPoeBot2 (`DPB2`) tasks (`ITask`) or plugins (`IPlugin`) for:
1. **Reforging Bench (`ReforgingBenchUi`)** `3-to-1` tier upgrades and special deterministic combinations.
2. **Omen, 3-Tier Currency (`Normal`/`Greater`/`Perfect`), Essence, Preserved Bone Desecration, and Liquid Emotion** item/waystone/jewel crafting.
3. **Faustus Automated Currency Exchange (`CurrencyExchangeUi`)** pricing, liquidation, and bid-ask arbitrage using live `poe.ninja` and `data.aurecueil.uk` APIs.
4. **In-Game `<250`-Char Stash/Vendor/Waystone Regexes** (`poe2.re` / `renlys.tools`) and **GGG `/api/trade2` 5-Window Rate-Limiting** (`PathOfTrading`).

---

## 1. Zero-Latency Local Economy Cache (`Fetch-Poe2EconomySnapshot.ps1`)

Never block a DPB2 `Coroutine` tick with live HTTP calls. Instead, run [`scripts/Fetch-Poe2EconomySnapshot.ps1`](./scripts/Fetch-Poe2EconomySnapshot.ps1) before or during a session to pull all **13 `poe.ninja` PoE2 Exchange categories** (`Currency`, `Fragments`, `Runes`, `SoulCores`, `Idols`, `UncutGems`, `LineageSupportGems`, `Essences`, `Ritual`/Omens, `Delirium`/Liquid Emotions, `Breach`/Catalysts, `Expedition`, `Abyss`/Preserved Bones) and **`data.aurecueil.uk/poe2/current.json` hourly bid/ask/volume matrices** into `evidence/poe2-live-economy-snapshot.json`:

```powershell
powershell -ExecutionPolicy Bypass -File "<WORKSPACE_ROOT>\.agents\skills\dpb2-crafting-and-economy\scripts\Fetch-Poe2EconomySnapshot.ps1" -League "Forbidden Rites"
```

- **Arbitrage & Liquidation Rule (`CurrencyExchangeUi`)**:
  - Use `poe.ninja` `primaryValue` / `exaltedValue` to rank stash items by total Exalted/Divine value.
  - Before submitting an order via `LokiPoe.InGameState.CurrencyExchangeUi`, check the pair's `buyW / buyH` (best bid) vs. `sellH / sellW` (best ask) and hourly liquidity (`volH`, `volW`) from `data.aurecueil.uk`, and subtract the in-game **Gold Fee** (`GameConstants` + item gold fee) to guarantee net-positive arbitrage or instant-fill liquidation.

---

## 2. Deterministic `ReforgingBenchUi` Automation (`93` Recipes)

Backed by [`knowledgebase/07-poe2db-complete-encyclopedia-deep-dive.md`]() (`/us/Reforging_Bench`):

### 2.1 `3-to-1` Tier Upgrade Families (`#ForgeRecipe`)
When `LokiPoe.InGameState.ReforgingBenchUi.IsOpened` is `true`, batch-upgrade stacks of `>= 3` identical items in `StashUi` / `InventoryControl_Main` whenever `Value(1x Tier N+1) > 3 * Value(1x Tier N)` (or when consolidating low-tier drops for self-use):
- **Runes (`16` Families x `2` Steps = `32` Recipes)**:
  `3x Lesser <Type> Rune` -> `1x <Type> Rune` -> `1x Greater <Type> Rune` across `Desert`, `Glacial`, `Storm`, `Iron`, `Body`, `Mind`, `Rebirth`, `Inspiration`, `Stone`, `Vision`, `Robust`, `Adept`, `Resolve`, `Tempered`, `Ward`, and `Charging`.
- **Essences (`19` Families x `2` Steps = `38` Recipes)**:
  `3x Lesser Essence of <X>` -> `1x Essence of <X>` -> `1x Greater Essence of <X>` across `the Body`, `the Mind`, `Enhancement`, `Abrasion`, `Flames`, `Ice`, `Electricity`, `Ruin`, `Battle`, `Sorcery`, `Haste`, `the Infinite`, `Seeking`, `Insulation`, `Thawing`, `Grounding`, `Alacrity`, `Opulence`, and `Command`.
- **Liquid Emotions (`9` Sequential Steps)**:
  `3x Diluted Liquid Ire` -> `Diluted Liquid Guilt` -> `Diluted Liquid Greed` -> `Liquid Paranoia` -> `Liquid Envy` -> `Liquid Disgust` -> `Liquid Despair` -> `Concentrated Liquid Fear` -> `Concentrated Liquid Suffering` -> `Concentrated Liquid Isolation`.
- **Waystones (`14` Sequential Steps)**:
  `3x Waystone (Tier N)` -> `1x Waystone (Tier N+1)` from `Tier 1 -> Tier 2` through `Tier 14 -> Tier 15`.
- **Catalyst Whitelist Arbitrage (`ReforgingBenchUi` + `CurrencyExchangeUi`)**:
  - Buy floor-priced Catalysts in bulk and 3-to-1 recycle **all** outcomes except the top `4–5` high-demand Breach Catalysts (e.g., `Xoph's`, `Tul's`, `Esh's`, `Reaver`, `Sibilant`), feeding unwanted outcomes back into the bench.
  - Gate profitability against live `CurrencyExchangeUi` spreads **minus Gold fees** (bulk exchange + reforging at `5,000`-unit scale consumes `~1.5–2M Gold`).

### 2.2 Special Deterministic Combinations (`#Forgerecipe`)
- `1x Jade Amulet` + `1x Amber Amulet` + `1x Lapis Amulet` -> **`Pearlescent Amulet`**
- `1x Ruby` + `1x Emerald` + `1x Sapphire` -> **`Diamond`** (Basic Jewel)
- `1x Time-Lost Ruby` + `1x Time-Lost Emerald` + `1x Time-Lost Sapphire` -> **`Time-Lost Diamond`**
- `1x Berek's Grip` + `1x Berek's Pass` + `1x Berek's Respite` -> **`The Taming`**
- `60x Breach Ring` -> **`Grasping Mail`** (Rare, Unidentified)
- `1x Origin Spark` + `1x Origin Cradle` -> **`Origin Core`**
- **`63` `Aldur's Legacy` Recipes**: `1x Aldur's Legacy` + `1x <Target Unique>` -> **`Legacy of <Target Unique>`**.

### 2.3 Reforge Family EV, Salvage, Extraction & Treasury Rules (`EODdb` BYO-Membership)
Backed by [`knowledgebase/21-eoddb-economy-arbitrage-and-crafting.md`](../../../knowledgebase/21-eoddb-economy-arbitrage-and-crafting.md) and implemented in [`FlipScannerService.cs`](../../../ForbiddenRitesMarketApp/Services/FlipScannerService.cs):
- **Weighted Reforge Family Arbitrage:** Feed `3 × cheapest liquid item` in **Catalysts**, **Refined Catalysts**, or **Soul Cores** (`ScanEmpiricalWeightedReforgeArbitrage`). Defaults to uniform family weights; users with their own EODdb membership can place their local model in `evidence/eoddb-arbitrage-model.json` (gitignored). Always price spreads via `Alt` on `CurrencyExchangeUi` (`Available Trades` top = buy cost, `Competing Trades` top = sell price).
- **Quality-Ring Salvage Formula:** `CatalystsReturned = round(QualityPct / 5)` across trade bands `3–7%` (1), `8–12%` (2), `13–17%` (3), `18–20%` (4).
- **Rune Extraction Arbitrage:** `N`-socketed base (`1–6`) + `N × Greater Iron Rune` + `N × Masterwork Rune` + `1 × Orb of Extraction` -> `N × Perfect Iron Rune`.
- **5-League Exalted Decay Treasury Rule:** Exalted Orbs decay after early-league peak in every tracked league; keep working Exalt liquidity (`~250 ex`) and rotate surplus into `Divine Orb` / `Chaos Orb` (`Poe2MarketAndMerchantEngine.EvaluateExaltedTreasuryRotation`).

---

## 3. Omen, 3-Tier Currency & Desecration Crafting State Machine

### 3.1 PoE2 3-Tier Currency, Essence, Liquid Emotion & Flux Progression (`/us/Crafting`)
1. **Normal -> Magic (1 Affix)**:
   - `Orb of Transmutation` (`L_min = 0`) / `Greater` (`L_min = 44`) / `Perfect` (`L_min = 70`).
   - `Lesser` / `Normal Essence`: Upgrades Normal -> Magic with 1 guaranteed Essence modifier (*Third Edict* 4-tier Essence system).
2. **Magic -> 2-Affix Magic**:
   - `Orb of Augmentation` (`L_min = 0`) / `Greater` (`L_min = 44`) / `Perfect` (`L_min = 70`). **Guard**: Never use `Perfect` (`70`) when targeting modifiers with natural `required_level < 70` (e.g., `Lvl 41` `+2 Minion Skills` or `Lvl 54` `T1 Spirit` = `0%` odds).
3. **Magic -> Rare (Adds 1 Affix)**:
   - `Regal Orb` (`L_min = 0`) / `Greater` (`L_min = 35`) / `Perfect` (`L_min = 50`).
   - `Greater Essence`: Deterministically upgrades Magic -> Rare adding 1 guaranteed **`Crafted`** modifier (`Max 1 Crafted` mod per item; tracked separately from `Max 1 Desecrated` mod so an item can hold 1 Crafted + 1 Desecrated simultaneously).
4. **Rare & Jewel Manipulation**:
   - `Exalted Orb` / `Greater` (`35`) / `Perfect` (`50`): Adds 1 affix up to 6 max (`3P/3S`).
   - `Chaos Orb` / `Greater` (`35`) / `Perfect` (`50`): Removes 1 random affix and adds 1 new affix — **never** full-rerolls all 6 mods like PoE1. On a full `3P/3S` 6-mod Rare, `Omen of Sinistral/Dextral Erasure` forces both removal and addition onto the same side, 100% protecting the opposite 3 finished mods.
   - `Perfect Essence` & `Corrupted Essence` (*Hysteria*, *Delirium*, *Horror*, *Insanity*, *Abyss*, *Breach*): Functions like a targeted Chaos Orb on a **Rare** item — removes 1 random modifier and stamps the guaranteed `Crafted` Essence modifier (side-lockable via `Omen of Sinistral/Dextral Crystallisation` or a full `3P/3S` Rare).
   - `Liquid Emotions` on `4`-mod Basic Jewels (`Ancient Liquid Emotions` on Time-Lost Jewels): Removes 1 mod and adds 1 guaranteed Delirium Jewel mod (on a `2P/2S` Jewel, a Suffix Emotion replaces only a Suffix).
   - `Blazing / Chilling / Crackling / Void Flux`: Deterministically converts Elemental/Chaos resistance elements in place (including hybrid Desecrated `Elemental + Chaos` resistance mods).
   - `Orb of Annulment`: Removes 1 modifier from a Magic or Rare item (`Omen of Light` restricts removal to the `Desecrated` modifier only).
   - `Fracturing Orb`: Permanently fractures 1 random modifier on a `>= 4`-mod Rare item so it cannot be removed.

### 3.2 Omen Pre-Activation Protocol (`InventoryControl_Main`)
To apply any of the `50` PoE2 Omens (`/us/Omen`), right-click the Omen in `InventoryUi.InventoryControl_Main` (`UseItem(omen.LocalId)`) **before** picking up and applying the currency orb:
- **Prefix (`Sinistral`) vs. Suffix (`Dextral`) Targeting**:
  - `Omen of Sinistral/Dextral Exaltation` (Next Exalt adds only Prefix/Suffix)
  - `Omen of Sinistral/Dextral Erasure` (Next Chaos removes only Prefix/Suffix)
  - `Omen of Sinistral/Dextral Annulment` (Next Annul removes only Prefix/Suffix)
  - `Omen of Sinistral/Dextral Coronation` (Next Regal adds only Prefix/Suffix)
  - `Omen of Sinistral/Dextral Alchemy` (Next Alch rolls max Prefixes/Suffixes)
  - `Omen of Sinistral/Dextral Crystallisation` (Next Perfect/Corrupted Essence removes only Prefix/Suffix)
  - `Omen of Sinistral/Dextral Necromancy` (Next Desecration adds only Prefix/Suffix)
- **Tier & Tag Determinism**:
  - `Omen of Whittling`: Next `Chaos Orb` removes the modifier with the **lowest `required_level`**!
  - `Omen of Homogenising Exaltation` / `Coronation`: Next `Exalted Orb` / `Regal Orb` adds a modifier sharing a tag (`Fire`, `Cold`, `Lightning`, `Physical`, `Chaos`, `Caster`, `Attack`, `Speed`, `Life`, `Defences`, `Minion`) with existing modifiers on the item.
  - `Omen of Catalysing Exaltation`: Consumes Catalyst quality on a Ring/Amulet/Belt to heavily weight matching modifier tags on the next Exalt.
  - `Omen of Greater Exaltation` / `Greater Annulment`: Next Exalt/Annul adds or removes **2 modifiers** at once.
- **Abyss / Preserved Bone Desecration**:
  - Apply `Gnawed`/`Preserved`/`Ancient Collarbone` (Jewellery), `Jawbone` (Weapon/Quiver), `Rib` (Armour), `Cranium` (Jewel), or `Vertebrae` (Waystone).
  - Combine with `Omen of the Sovereign` (guarantees `Ulaman` mod), `Omen of the Liege` (guarantees `Amanamu` mod), `Omen of the Blackblooded` (guarantees `Kurgal` mod), `Omen of Abyssal Echoes` (rerolls Well of Souls unveil options), or `Omen of Light` (next Annulment removes only a Desecrated mod).
- **Chance, Sanctification & Dual Caps**:
  - `Omen of Chance` (Chance Orb does not destroy item on failure) / `Omen of the Ancients` (Chance Orb upgrades any Normal base of the same item class into a Unique of that class).
  - `Omen of Sanctification` + `Divine Orb`: Multiplies each explicit modifier independently by `0.78x`–`1.22x` and permanently locks the item as Sanctified.
  - **Catalysing Weight Formula**: `Omen of Catalysing Exaltation` consumes Catalyst quality $Q$ (`StashUi.BreachTab`) to multiply matching tag weights by $M(Q) = 1 + 0.20\,Q$ up to `20%` ($5.0\times$), and $5.0 + 0.12(Q-20)$ up to `30%` ($6.2\times$).
  - **Mandatory Safety & Specialist Routing**: For full `82`-corpus spawn-weight EV math, `Whittling` natural-level / unrevealed `level=1` guards, Armour Desecrated-Prefix exclusions, and `EconTrade` craft-plan imports, load [`.agents/skills/poe2-crafting-agent/SKILL.md`](../poe2-crafting-agent/SKILL.md) and [`knowledgebase/18-poe2-complete-crafting-encyclopedia-and-bot-engine.md`](). All 7 crafting stash tabs are exposed in `DPB2 0.4.5.106+` via `StashUi.CurrencyTab`, `EssenceTab`, `RitualTab`, `DeliriumTab`, `SocketableTab`, `BreachTab`, and `AbyssTab` (plus `InstillingUi` and `TheGenesisTreeUi`).

---

## 4. Waystone & Tablet Rolling Rules (`/us/Waystones` & `/us/Tablet`)

When automating Waystone crafting before opening a map on the Atlas:
1. **Hard Brick-Mod Blacklist (Reroll via `Chaos Orb` or Stash for Sale)**:
   - `of Cycling`: *"Players and their Minions deal no damage for 3 out of every 10 seconds"*
   - `of Siphoning`: *"Area has patches of Mana Siphoning Ground"* (`7200` lightning dmg/min + `1200` mana degen/min)
   - `of Retribution`: *"Players are Marked for Death for 10 seconds after killing a Rare or Unique monster"*
   - `of Deceleration`: *"Players have 3% less Movement and Skill Speed for each time they've used a Skill Recently"*
   - `(-15 to -8)% maximum Player Resistances` (unless build overcaps maximum resistances)
   - `Players have (30–40)% less Recovery Rate of Life and Energy Shield`
2. **High-Value Target Modifiers**:
   - Prioritize suffixes/prefixes granting high **`more Waystones found in Area +%`** (`+15%` to `+40%`), **`more Pack size +%`**, **`more Rare Monsters +%`**, and **`more Rarity of Items found in this Area +%`**.
3. **Blind Bulk T15 Waystone + Dutch-Auction Strategy (Zero-Filter Alternative)**:
   - For high-volume T15 Waystone liquidation without mod-filtering, apply a fixed **`1x Orb of Alchemy` + `2x Exalted Orbs` + `1x Vaal Orb`** sequence to every base and route all outcomes directly to Ange `MerchantUI` on an aggressive **Decay-Ladder** (list high initially, e.g. `1,000 Exalts`, decaying `~20%/hr` down to floor) so high-value rolls clear early and average rolls clear as prices drop.

---

## 5. GGG `/api/trade2` 5-Window Rate-Limiter Contract (`PathOfTrading`)

Whenever a C# plugin or external helper queries `https://www.pathofexile.com/api/trade2/*`:
- Parse `X-Rate-Limit-Account`, `X-Rate-Limit-Account-State`, `X-Rate-Limit-Ip`, and `X-Rate-Limit-Ip-State` on every response across all **5 sliding windows** (`Account 8:5s`, `IP 12:4s`, `16:12s`, `50:300s`, `1000:21600s`).
- Maintain a safety buffer of **`1`–`2` tokens below ceiling** in every window to absorb GGG edge-server "Phantom Hits" (where a single HTTP request increments the state counter by `2`), preventing HTTP `429` `Retry-After` lockouts.

---

## 6. Ange `MerchantUI` Selling, `DisplayNoteUi` Pricing & Seller Hideout Instant-Buyout Pickup

Reference implementation: [`Poe2MarketAndMerchantEngine.cs`]().

### 6.1 Auditing Bankroll (`StashUi.CurrencyTab` + `LokiPoe.InstanceInfo.PlayerGolds`)
- Read player Gold via `(int)Math.Min((uint)int.MaxValue, LokiPoe.InstanceInfo.PlayerGolds)`.
- Read Stash currency stacks via `LokiPoe.InGameState.StashUi.CurrencyTab.GetByName("Exalted Orb")?.CustomTabItem?.StackCount`.
- Enforce a Gold Reserve Floor (`>= 30,000 Gold`) and cap any single-item upgrade budget at `<= 35%` of total `Exalted Orbs`.

### 6.2 Listing & Collecting in Ange's `MerchantUI` ("Instant Buyout")
1. **Guard Seller Hideout**: Verify `!LokiPoe.InGameState.IsLeaveHideoutButtonShowing` before interacting with `Ange` for personal shop management.
2. **Collect Earnings**: Read `LokiPoe.InGameState.MerchantUI.Earnings` and call `LokiPoe.InGameState.MerchantUI.FastMoveAllEarnings(earningItem.LocalId)` to pull earned currency into `InventoryControl_Main` for stashing.
3. **Select Tab & Place Item**: Switch shop tabs via `MerchantUI.LowerTabControl.SwitchToTabMouse(tabIndex)` and `FastMove` the sellable item from `InventoryControl_Main` into `MerchantUI.MerchantInventoryControl`.
4. **Set Exact Buyout Price (`DisplayNoteUi`)**:
   - Call `MerchantUI.MerchantInventoryControl.OpenDisplayNote(item.LocalId, true)` and wait for `LokiPoe.InGameState.DisplayNoteUi.IsOpened`.
   - Call `DisplayNoteUi.SelectPriceType(LokiPoe.InGameState.ItemPriceTypeEnum.ExactPrice)`, `DisplayNoteUi.SelectPriceCurrency(LokiPoe.InGameState.PriceCurrencyEnum.ExaltedOrb)`, `DisplayNoteUi.SetPriceCurrencyQuantity(qty.ToString())`, and `DisplayNoteUi.Accept()`.

### 6.3 Stateless Trade2 `securable` Queries & Seller Hideout Pickup (`NPCBuyWindowUi.HighlightedItems`)
1. **Build Stateless `securable` URL**:
   - Set `"status": { "option": "securable" }` (Instant Buyout Only), `"req_filters"` (`lvl.max = LokiPoe.Me.Level`, `str.max`, `dex.max`, `int.max` net of equipped slot attributes), and `"trade_filters"` (`price.option = "exalted"`, `price.max = MaxExaltBudget`, `fee.max = RemainingGold`), then GZIP-compress and URL-safe Base64-encode (`+`→`-`, `/`→`_`) into `https://www.pathofexile.com/trade2/search/poe2/{League}/{GzipBase64}`.
   - **Fast `/browser` Pre-Built URL Workflow**: When assisting via `/browser`, NEVER make the browser subagent click through UI filter dropdowns from scratch (25–40 steps). First read `LokiPoe.InstanceInfo.League`, `LokiPoe.Me` (`Level`, `PlayerComponent` `Str`/`Dex`/`Int`), `LokiPoe.InstanceInfo.PlayerGolds`, and `StashUi.CurrencyTab` via `Invoke-McpEval.ps1`. Then build the JSON query in Python with `"status": { "option": "securable" }`, `"type_filters.filters.category.option"` (e.g., `armour.helmet`, `accessory.belt`, `weapon.wand`), `"req_filters"` (`lvl.max`, `str.max`, `dex.max`, `int.max` net of the currently equipped slot), `"trade_filters.filters.fee.max"` set to remaining `PlayerGolds`, and `"trade_filters.filters.price.max"` within stash currency; GZIP-compress and URL-safe Base64-encode into `https://www.pathofexile.com/trade2/search/poe2/{League}/{GzipBase64}` so the browser opens results in 1 step.
2. **Seller Hideout Pickup Sequence**:
   - When `LokiPoe.InGameState.IsLeaveHideoutButtonShowing && LokiPoe.InGameState.NPCBuyWindowUi.IsOpened`:
   - Read the violet-blinking target item from `LokiPoe.InGameState.NPCBuyWindowUi.HighlightedItems`.
   - Build its tooltip once via `NPCBuyWindowUi.InventoryControl.ViewItemsInInventory(...)` and call `NPCBuyWindowUi.InventoryControl.GetItemCost(targetLocalId, out var costBreakdown, out bool canAfford)` (where `"Gold"` holds the buyer Gold fee).
   - Verify `canAfford`, Gold reserve floor, `targetItem.FitsEquipRequirements`, and `Poe2LootTriageEngine.EvaluateUpgradeWithConstraints`.
   - Call `NPCBuyWindowUi.InventoryControl.FastMove(targetLocalId)` to purchase, then call `LokiPoe.InGameState.LeaveHideout()` to return home.

---

## 7. External Economy Strategy Feeds & Macro Gotchas

- **Upstream PoE 2 Profit-Crafting Case Studies**: Monitor `https://poeautocraft.com/poe2/blog` and `https://api.boosty.to/v1/blog/poeautocraft/post/` for empirical bulk crafting/reforging experiments (exact currency counts, base iLvls, Gold costs, and net margins).
- **External Clipboard Macro Gotcha**: PoE 2 ignores WinAPI `SendInput` for `Ctrl+C` item-text copying; any external Python/AHK helper that reads hovered items via clipboard must use `keybd_event` (or DPB2 in-memory `Item.Stats` / `Item.Affixes` instead).

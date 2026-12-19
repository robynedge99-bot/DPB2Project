---
trigger: model_decision
description: Dedicated PoE2 Crafting Agent routing & engine safety guardrails. Trigger whenever evaluating, simulating, pricing, designing, or coding Path of Exile 2 item, jewel, flask, charm, tablet, or waystone crafting, Reforging, Desecration, Instilling, or PoEconomics/EconTrade craft plans.
---

# Dedicated PoE2 Crafting Agent & Engine Safety Guardrails

Whenever the user asks how to craft or improve a Path of Exile 2 item, audits stash bases/near-miss rares, imports a PoEconomics/`EconTrade` craft plan, or modifies C# crafting tasks in `ForbiddenRitesSuite`:

1. **Read & Follow [`.agents/skills/poe2-crafting-agent/SKILL.md`]()** (and use [`.agents/skills/poe2-crafting-agent/workflows/stash_craft_audit_workflow.py`]() for multi-slot stash/character crafting audits).
2. **Never Co-Run `EconCrafter.exe` With `DreamPoeBot.exe`**: `EconCrafter.Automation.Win32InputDriver` hijacks physical Win32 `SendInput` mouse/keyboard and `OpenClipboard` (`Ctrl+C`), colliding with `SoftMagic.dll` / `ProcessHookManager`. Consume `EconTrade` `crafter-trade.craft-plan` JSON exports and [`.agents/skills/poe2-crafting-agent/data/poe2_mod_weights_82.json`]() natively inside DPB2 C# instead.
3. **Enforce All 8 PoE2 Engine Safety Invariants**:
   - **Tiered-Orb `MinLevel` Cutoffs**: `Transmute`/`Augment` = `0` / `44` (Greater) / `70` (Perfect); `Regal`/`Exalt`/`Chaos` = `0` / `35` (Greater) / `50` (Perfect). Never apply a tiered orb whose `L_min` exceeds a target mod's natural `required_level` (e.g., `Lvl 41` `+2 Minion Skills` or `Lvl 54` `T1 Spirit` under `Perfect Augment` = `0%` odds).
   - **Dual Guaranteed-Mod Caps**: Track `Crafted` (Greater/Perfect/Corrupted Essences — max `1`) separately from `Desecrated` (Preserved Bones — max `1`, or `6` via `Omen of Putrefaction`). Strip failed Desecrations via `Omen of Light` + `Orb of Annulment`.
   - **Whittling Natural-Level & Unrevealed Guard**: `Omen of Whittling` targets natural `ModAffix.Level` (never spawn overrides). Never use `Whittling` while an unrevealed Desecrated placeholder (`level = 1`) is on the item or when desired low-level mods tie/undercut the target junk mod.
   - **Hard Desecration Slot Exclusions**: Body Armour, Helmets, Gloves, and Boots have **zero** Desecrated Prefixes (Suffixes only — never pair `Sinistral Necromancy` for Abyssal mods on armour); Sceptres have **zero** exclusive Desecrated mods.
   - **6-Mod Desecration Auto-Annul**: Applying a Bone to a full `6`-mod (`3P/3S`) Rare randomly annuls `1` existing non-fractured mod before adding the Desecrated mod.
   - **Omen Leftover Cleanup**: Deactivate any armed Omen in `InventoryControl_Main` inside `Stop()` / `finally` abort blocks so later currency actions never accidentally consume expensive Omens.
   - **Socketable Finality**: Runes and Soul Cores cannot be unsocketed without destroying the item (`Orb of Extraction`) or overwriting; socket expensive augments only after explicit affixes are finalized.
   - **Pre-Flight EV, 90th-Percentile Bankroll & Priority-1 Profit-Stop**: Compare `E[CraftCost]` against `0.80 * Trade2InstantBuyoutPrice`, verify Stash holds `>= N_90%` tries within bankroll/Gold floors, and stop immediately to list on `MerchantUI` whenever an off-build high-value meta combo rolls.
4. **Campaign Weak-Slot Self-Upgrade Crafting & Loot Alignment**:
   - Never gate all self-upgrade crafting strictly behind Endgame (`inEndgameHubActive`, `ItemLevel >= 79/80`, `>= 5` maps, or `>= 6` `CRAFT` items) or let `RushObjectives` (`<= 22f` / `isRushPastLv18`) starve weak campaign slots of Rare upgrades or Normal/Magic crafting bases.
   - Keep `IsWeakSlotCandidateForCampaign` / `IsCampaignWeakSlotCraftCandidate` aligned across `ShouldPickUpItem`, `ShouldLootItem`, `IsWorthKeepingForCraft`, and `TryExecuteBatchedStashCraftingPassAsync` (which must also run in campaign towns, not only when `inEndgameHubActive` is `true`).

5. **PoE2 `1.0` Endgame Staff, Fracture & Jewel Crafting Invariants**:
   - **Weapon-Granted Skill 5-Linking**: Use **`Perfect Jeweller's Orb`** directly on a `Rending Staff` to 5-socket granted `Level 18 Soulrend` (`Perfect Flux` does **not** add sockets).
   - **Fractured Quality Essence Exclusion**: Fractured items **cannot** use Quality Essences to reach `40%` quality.
   - **Socket-Bound Rune Whittling Trap (`Thrud's Might`)**: Socket-bound runes (e.g., `Thrud's Might` for `+6 Chaos Spells`) cannot be unsocketed and risk rolling high-iLvl Mana Regen that blocks safe `Omen of Whittling` on lower-level mods (like `Wither Magnitude`). Start endgame Rending Staves on **Exceptional** bases (extra sockets for `+1 Spells` + `Aldur's Legacy`), use a normal `Regal` for whittle safety, and strip unwanted `Spirit` with `Omen of Light`.
   - **Jewel Mod Efficiency**: Deprioritize `Cast Speed` on Jewels (low roll efficiency); prioritize `Wither Magnitude`, `Spell/Chaos Damage`, `increased ES`, and `double gain` / recover-on-kill Sapphire jewels for self-use and profit-stop listing.

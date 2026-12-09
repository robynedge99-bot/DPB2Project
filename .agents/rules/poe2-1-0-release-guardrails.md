---
trigger: model_decision
description: PoE2 1.0.0 ("Full Release") breaking mechanics (Acts 5-6, Forgemaster's Bench, 6 Charm slots, Ward Honour loss, zero-revive Pinnacle Bosses), CI/Keystone/Gemcutting traps (Atziri's Disdain, Withering Disintegration, Convalescence), and T15 combat-survival thresholds.
---

# PoE2 1.0.0 ("Full Release") & Bot Survival Guardrails

Apply these rules whenever planning PoE2 1.0.0 builds, campaign/endgame routing, item/gem automation, or `IRoutine` combat logic:

1. **1.0.0 Campaign, Crafting Bench & Charm Slots**:
   - **Acts 5–6 Replace Interludes**: Campaign Interludes (`Wolvenhold`, `Qimah Seven Pillar` bonuses, `Recruit the Ezomytes/Maraketh/Vaal`, `Clearing the Way`, `Howling Winds`, `Siege of Oriath`) are removed in 1.0.0; progression continues from Kingsmarch into **Acts 5–6**, and `Finding the Forge` starts from Renly after healing the Hooded One.
   - **`Forgemaster's Bench` & 6 Charm Slots**: `Reforging Bench` is renamed to `Forgemaster's Bench`, and maximum **Charm Slots** increased from `3` to **`6`** (amulets can also anoint `+1 Charm Slot` via `3x Distilled Paranoia`).

2. **1.0.0 Endgame Atlas, Zero-Revive Bosses & Sekhemas Ward Rule**:
   - **Atlas & Failable Maps**: Core Atlas Tree uses `75` points (`3` pts per Pinnacle Boss); `The Jade Isles`, `Sacred Reservoir`, `Derelict Mansion`, `Sealed Vault`, `The Patriarch Halls`, and `The Matriarch Halls` cannot be repeated on death.
   - **No-Revive Pinnacle Bosses (`Doryani's Head of the Snake`)**: Players cannot revive during Pinnacle Boss encounters—never rely on `Task.Resurrection.cs` for Pinnacle recovery.
   - **Trial of the Sekhemas `Ward`**: Damage dealt to `Ward` now causes **Honour loss**; never rely on `Ward` to absorb Honour hits.

3. **1.0.0 Build, Keystone & Gemcutting Traps**:
   - **`Atziri's Disdain` CI Rule**: Never equip `Atziri's Disdain` on a `Chaos Inoculation` (`1 HP`) build unless the character is a Witch **Lich** with **`Eternal Life`** allocated (`10–25%` ES-bypass causes instant `1 HP` deaths on Stormweaver/other CI classes).
   - **`Withering Disintegration` DoT Trap**: Never allocate `Withering Disintegration` on `Essence Drain` / `Contagion` / `Decay` DoT builds (*"You deal no Damage over Time"* zeroes DoT and leaves `Soul Extraction` without `Decay` to consume).
   - **`Convalescence` Gemcutting**: `Convalescence` was removed from the Witch Spirit page—cut it via the **Sorceress / All Gems** tab on any Uncut Spirit Gem.
   - **1.0.0 Caster Gear & Crit Purge**: Wand/Staff/Focus `+Spell` levels are **Prefixes** (`Wand +3/+4`, `Focus +1`, `Staff +4/+5`) competing with `more` Spell/Elemental Damage prefixes; Passive Tree & Jewel `Critical Hit Chance` sources were largely removed.
   - **`Soul Extraction` & `"Extra"` Damage DoT Rule**: Use `Soul Extraction` strictly as a Rare/Boss `Decay`-consume burst utility (not a primary clear skill), and remember `"gain damage as extra"` modifiers scale **hits** (`Soul Extraction` / `Dark Effigy`), not pure DoT (`Essence Drain` / `Contagion` / `Decay`).

4. **T15–T16 Routine Combat Survival Thresholds**:
   - Trigger `Convalescence` / defensive escape at **`ES <= 55%`** (not `ES < 20%`).
   - Never suppress ground-hazard movement while `healthy` when `LokiPoe.Me.Auras` has active beam/ground-degen stacks (`twilightsorceror_fire_beam_damage`, `searing_bond_in_beam`, `seawitch_lightning_beam`) or `ES < 80%`.
   - When a hostile has `proximal_intangibility_visuals`, clamp engagement to `10f–14f` instead of kiting out of its damageable bubble.

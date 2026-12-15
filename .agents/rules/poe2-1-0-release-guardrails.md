---
trigger: model_decision
description: PoE2 1.0.0 ("Full Release") breaking mechanics (Acts 5-6, Forgemaster's Bench, 6 Charm slots, Ward Honour loss, zero-revive Pinnacle Bosses), CI/Keystone/Gemcutting traps (Atziri's Disdain, Withering Disintegration, Convalescence), and T15 combat-survival thresholds.
---

# PoE2 1.0.0 ("Full Release") & Bot Survival Guardrails

Apply these rules whenever planning PoE2 1.0.0 builds, campaign/endgame routing, item/gem automation, or `IRoutine` combat logic:

1. **1.0.0 Campaign, Crafting Bench & Charm Slots**:
   - **Acts 5–6 Replace Interludes**: Campaign Interludes (`Wolvenhold`, `Qimah Seven Pillar` bonuses, `Recruit the Ezomytes/Maraketh/Vaal`, `Clearing the Way`, `Howling Winds`, `Siege of Oriath`) are removed in 1.0.0; progression continues from Kingsmarch into **Acts 5–6**, `Finding the Forge` starts from Renly after healing the Hooded One, verified Act 5 rewards include `Dear Veronica` (`Book of Specialisation`), `The Blighted` (`Uncut Skill Gem Level 14`), `Pinned Down` (`iLv 44` Boots), `Den of Pleasure — Theater of Flesh` (+2 Passives), `The Grand Arena — Thrax, Cyclops of Trarthus` (+2 Passives), and `Blighted Crypt — Source of the Blight` (**`+40` Spirit**), and Act 6 includes `Oriana's Dream — Church of the Fractured` (+2 Passives).
   - **`Forgemaster's Bench` & 6 Charm Slots**: `Reforging Bench` is renamed to `Forgemaster's Bench`, and maximum **Charm Slots** increased from `3` to **`6`** (amulets can also anoint `+1 Charm Slot` via `3x Distilled Paranoia`).
   - **Verified Acts 5–6 & Endgame Hub Area IDs (`poe2_1_0_campaign_hooks.json`)**: Act 5 uses `G5_town` (`The Hideaway`), `G5_1` (`Oriath Harbour`), `G5_3_1` (`The Cisterns`), `G5_4` (`Den of Pleasure`), `G5_5` (`Plaza of Patrons`), `G5_6` (`The Grand Arena`), `G5_7` (`Eternal Pantheon`), `G5_8_1` (`The Hallowed Tombs`), `G5_8_2` (`Blighted Crypt`), `G5_9` (`Gardens of Cecilia`), `G5_10` (`Fallen Estates`), `G5_11` (`Estate of the High Templar`), `G5_12` (`The Undercroft`), `G5_13` (`Cradle of the Nine`), `G5_14` (`The Procession Hall`), `G5_15` (`Noble Terraces`), and `G5_16` (`Square of the Saviour`); Act 6 uses `G6_town` (`All That Remains`), `G6_1` (`Corrupted Expanse`), `G6_2` (`Asala's Dream`), `G6_3` (`Doryani's Dream`), `G6_4` (`Tavakai's Dream`), `G6_5` (`Oriana's Dream`), `G6_6_1` (`Domain of the Beast`), `G6_6_2` (`Nexus of Nightmare`), and `G_Endgame_Town` (`The Ziggurat Refuge`).
   - **Waypoint UI `"The "`-Prefix Normalization**: World Map / Waypoint UI labels can omit a leading `"The "` (e.g., `"The Hideaway"`, `"The Cisterns"`, `"The Grand Arena"`). Always normalize/fallback-match with and without leading `"The "` when resolving waypoint UI elements to prevent open/close waypoint loops.

2. **1.0.0 Endgame Atlas, Zero-Revive Bosses & Sekhemas Ward Rule**:
   - **Atlas & Failable Maps**: Core Atlas Tree uses `75` points (`3` pts per Pinnacle Boss); `The Jade Isles`, `Sacred Reservoir`, `Derelict Mansion`, `Sealed Vault`, `The Patriarch Halls`, and `The Matriarch Halls` cannot be repeated on death.
   - **No-Revive Pinnacle Bosses (`Doryani's Head of the Snake`)**: Players cannot revive during Pinnacle Boss encounters—never rely on `Task.Resurrection.cs` for Pinnacle recovery.
   - **Trial of the Sekhemas `Ward`**: Damage dealt to `Ward` now causes **Honour loss**; never rely on `Ward` to absorb Honour hits.

3. **1.0.0 Build, Keystone & Gemcutting Traps**:
   - **`Atziri's Disdain` CI Rule**: Never equip `Atziri's Disdain` on a `Chaos Inoculation` (`1 HP`) build unless the character is a Witch **Lich** with **`Eternal Life`** allocated (`10–25%` ES-bypass causes instant `1 HP` deaths on Stormweaver/other CI classes).
   - **`Withering Disintegration` DoT Trap**: Never allocate `Withering Disintegration` on `Essence Drain` / `Contagion` / `Decay` DoT builds (*"You deal no Damage over Time"* zeroes DoT and leaves `Soul Extraction` without `Decay` to consume).
   - **`Convalescence` Gemcutting**: `Convalescence` was removed from the Witch Spirit page—cut it via the **Sorceress / All Gems** tab on any Uncut Spirit Gem.
   - **1.0.0 Caster Gear & Crit Purge**: Wand/Staff/Focus `+Spell` levels are **Prefixes** (`Wand +3/+4`, `Focus +1`, `Staff +4/+5`) competing with `more` Spell/Elemental Damage prefixes; Passive Tree & Jewel `Critical Hit Chance` sources were largely removed.
   - **`Soul Extraction` & `"Extra"` Damage DoT Rule**: `Soul Extraction` (`Metadata/Items/Gems/SkillGemSoulExtraction`, `ActiveSkillsCode: blight`, Tier 11 / **Requires Level 41**, `74–157 Int`) is a Rare/Boss `Decay`-consume burst utility (not a primary clear skill), and `"gain damage as extra"` modifiers scale **hits** (`Soul Extraction` / `Dark Effigy`), not pure DoT (`Essence Drain` / `Contagion` / `Decay`).
   - **`poe2db.tw` Direct Verification (No `poedb.tw` PoE1 Bleed-Over)**: Never trust `search_web` summaries that cite `poedb.tw` (PoE1) when researching PoE2 1.0.0 skills, gems, or Acts 5–6 quests; always scrape `https://poe2db.tw/us/...` directly via `firecrawl_scrape` or `browser`.
   - **`Poison I/II/III` Supports Removed in 1.0.0**: `Poison I`, `II`, and `III` can no longer be obtained in 1.0.0—never configure them on `Dark Effigy` or `Ravenous Swarm` (use `Envenom` / `Comorbidity` instead).
   - **Lich `Full Life` vs. `Low Life` vs. `CI` Tradeoff**: `Soulless Form` (`6%` Max Life/s Mana Regen) and `Atziri's Disdain` (`10–15%` Max Life as Extra ES) both drop to `0` at `1` Life (`CI`). `Full Life` preserves both while `Eternal Life` protects HP as long as `ES > 0`; avoid `Low Life` (`<35%` HP) for unattended bot runs since it requires a manual `Visage of Ayah` + `Lifetap` ES-drop trick.
   - **Creator Guide & Discord Verification**: When ingesting creator `.build` JSONs or Mobalytics guides for 1.0.0, cross-check against verified 1.0.0 patch notes to catch pre-1.0 holdovers (removed Interlude Qimah, old `+5` Wand / `+3` Focus caps, `3` vs `6` Charm slots). For authenticated creator Discord monitoring, use `chrome-devtools-plugin_chrome-devtools` against the user's active Chrome session.

4. **T15–T16 Routine Combat Survival Thresholds**:
   - Trigger `Convalescence` / defensive escape at **`ES <= 55%`** (not `ES < 20%`).
   - Never suppress ground-hazard movement while `healthy` when `LokiPoe.Me.Auras` has active beam/ground-degen stacks (`twilightsorceror_fire_beam_damage`, `searing_bond_in_beam`, `seawitch_lightning_beam`) or `ES < 80%`.
   - When a hostile has `proximal_intangibility_visuals`, clamp engagement to `10f–14f` instead of kiting out of its damageable bubble.

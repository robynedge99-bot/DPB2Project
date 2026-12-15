---
trigger: model_decision
description: PoE2 1.0 Conquerors of Wraeclast & Strongholds mechanics (Varek/Varric, Supply Caches, Ezomyte/Maraketh/Karui factions, Siege Catapults, 3 Atlas Commanders, Mark of Silas, Forgemarks/Bloodvials) and DPB2 0.4.6.1 SDK UI boundaries.
---

# PoE2 Conquerors of Wraeclast & Strongholds

Apply whenever working on Conquerors of Wraeclast missions, Strongholds, Supply Caches, faction recruits, Atlas Castles, or Blood-Infused Reforging:

1. **Campaign vs. Endgame**:
   - **Campaign (Acts 1–6)**: Rescue **Varric (Varek)** near Clearfell (Act 1); loot guarded **Supply Caches** for **Supplies**; spend Gold + Supplies on finite campaign troops for `70+` POIs and `20+` tactical battles (protect siege units / clear defenders).
   - **Endgame Stronghold**: Unlocks after campaign on the eastern Atlas; choose **Ezomyte**, **Maraketh**, or **Karui** (`23` buildings each; passive infinite troop generation). Recruit up to **3 Commanders** and assign troops + Waystones + Tablets for autonomous Atlas runs.
2. **Castle Sieges & Rewards**:
   - **Siege Flow**: Prep Grid (melee front, ranged back, Catapults/Elephants aimed at gates) → **Defend Catapults** until gate breaches → Kill Castle Lord for **Key** → Loot **Treasury**. Use **Mark of Silas** (`ConquerorsBloodmoon`) to drain tough Castle garrisons.
   - **Crafting Drops**: **Forgemarks** (`Crimson Iron`, `Scarlet Hide`, `Vermilion Gold`, `Raw Bloodstone`) and **Boss Bloodvials** (`Komaki`, `Eldra`, `Rithva`, `Sevira`) apply/upgrade **locked Fractured modifiers** at the Reforging / Forgemaster's Bench.
3. **DPB2 `0.4.6.1` SDK Boundary**:
   - `DreamPoeBot.dll` exposes 1.0 stat/item/quest enum strings (`ConquerorsBloodmoon`, `MapConquerorsSupply*`, `ConquerorsReforge*`, `MapIsConquerorsCastleRevealArea`), **but has zero `*Ui` wrapper classes** for Stronghold/Faction/Commander/Castle management.
   - Campaign automation must use in-zone **Supply Cache / battle POI** interaction, **Varric/Varek** dialog checks (`Recruit` / `Mission` / `Supply`, without looping `WorldUi`), and loot triage for Conquerors currencies.

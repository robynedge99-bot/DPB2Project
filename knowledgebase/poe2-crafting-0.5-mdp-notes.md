# PoE2 0.5.0 Crafting Mechanics & MDP Optimization Notes

Distilled from public PoE2 0.5.0 crafting-pool research (including `Dboire9/POE2_HTC` documentation) as a reference for `dpb2-crafting-and-economy` and `ForbiddenRitesMarketApp`.

---

## 1. Core Orb & Currency Rules (0.5.0)

* **Slot & Family Limits:**
  * Magic: `1` Prefix + `1` Suffix; Rare: `3` Prefixes + `3` Suffixes (base exceptions like a socketed *Serle's Triumph* allow a 4th suffix).
  * At most **one modifier per family** can exist on an item; rolling a mod removes its family from future denominators.
* **Greater / Perfect Orb Modifier-Level Floors (`CURRENCY_FLOOR`):**
  * **Transmutation / Augmentation:** Greater = `ilvl >= 55`, Perfect = `ilvl >= 70`.
  * **Regal / Exalted:** Greater = `ilvl >= 35`, Perfect = `ilvl >= 50`.
  * *Implication:* If a desired mod tier is below a Greater/Perfect orb's floor, that orb **cannot** roll it (probability = `0`).
* **Omens:**
  * **Sinistral / Dextral Exaltation:** Restricts Exalt addition to Prefix / Suffix side.
  * **Sinistral / Dextral Annulment:** Restricts Annulment removal to Prefix / Suffix side.
  * **Omen of Light:** Removes only the Desecrated (bone-placed) modifier.
  * **Crystallisation Omens:** Fixes which side a **Perfect Essence** replaces.
  * **Omen of Whittling:** Forces a Chaos Orb to remove the lowest-level modifier.
* **Desecration (Bones):**
  * Maximum **one** bone-placed modifier per item.
  * Without a boss omen: draws by weight over the base's ordinary + desecrated pools combined, presenting **3 choices** (best-of-3 selection).
  * With a boss omen: picks uniformly among that boss's carved mods (3 choices).
* **Fractured Modifiers:**
  * Never removed by Annulment/Chaos/Essence; permanently occupies one slot on its side and locks its family out of the pool.

---

## 2. True Expected Cost via MDP (In-Place Recovery vs. Fixed Recipes)

Fixed step sequences ("Transmute → Augment → Regal") price restarting from scratch on any miss. Optimal crafting instead models the item as a **Markov Decision Process (MDP)** over abstract states:
* State = `(rarity, target_prefixes_hit, target_suffixes_hit, junk_prefixes, junk_suffixes, has_bone_mod, fractured_side)`
* Actions = `{Transmute, Augment, Regal, Exalt, Chaos, Annul, Essence, PerfectEssence, Desecrate, Omen+Orb, Restart}`
* Solving the Bellman equation gives the **true expected cost** when you recover bad rolls in place (Annul, Omen of Light, Whittling, Perfect Essence) whenever that is cheaper than restarting from a white base.

---

## 3. Key Patch 0.5.0 Mod-Pool Shifts

* **Body Armours (`str`, `dex`, `int`, hybrids):**
  * Added `prefix:BaseSpirit`.
  * Replaced individual `ReducedBleedingDuration` / `ReducedPoisonDuration` / `ReducedIgniteDuration` suffixes with unified `suffix:ReducedAilmentDuration`.
  * `int` / `dex_int` / `str_int` armours replaced `suffix:EnergyShieldDelay` with `suffix:EnergyShieldRegeneration`.
* **Amulets:** Added `prefix:MaximumLifeIncreasePercent`, `prefix:MaximumManaIncreasePercent`, `prefix:BaseSpirit`.
* **Boots (all archetypes):** Replaced `ReducedShockDuration` / `ReducedChillDuration` / `ReducedFreezeDuration` with `suffix:ReducedAilmentDuration`.
* **Shields:** `Shields_str_int` gained `suffix:AllResistances`; `Shields_str_dex` gained `suffix:EvasionAppliesToDeflection` and `suffix:ReducedExtraDamageFromCrits`; `MaximumLightningResist`/`MaximumChaosResist` renamed to `MaximumLightningResistance`/`MaximumChaosResistance`.
* **Quivers:** Replaced `IncreasedDamageWithBowSkillsPercent` with `prefix:DamageWithWeaponTypeSkill` and added `suffix:AdditionalArrows`.
* **Rings / Sceptres / Staves / Wands:** Added `suffix:LightRadiusAndManaRegeneration`.

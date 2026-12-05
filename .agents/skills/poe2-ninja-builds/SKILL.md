---
name: poe2-ninja-builds
description: >-
  Query and inspect https://poe.ninja/poe2/builds for a target PoE2 league,
  ascendancy, skill, or item setup; extract meta consensus (support gems,
  spirit skills, uniques, anoints, keystones, passive heatmaps) and PoB2
  import codes; and feed findings into PoB Redux, BuildProfile JSONs, and
  Trade2 upgrade searches.
---

# poe.ninja PoE2 Builds Workflow (`poe2-ninja-builds`)

Use this skill when researching what other players in the active league are
running for a skill, ascendancy, or item, or when looking for build ideas,
support-gem setups, anoints, passive pivots, or upgrade targets.

## 1. Resolve Active League & Character Context

1. Check the bot's active league and build profile in `DPB2_Live/Settings/Default/ForbiddenRitesBot.json` (`ActiveTrade2League`, `ActiveBuildProfileName`) and `DPB2_Live/Settings/Default/ForbiddenRitesRoutine.json` (skill toggles).
2. Resolve the exact `leagueUrl` slug from the public metadata API:
   - `GET https://poe.ninja/poe2/api/data/build-index-state`
   - Maps display names (e.g., `"Runes of Aldur"` -> `runesofaldur`, `"Forbidden Rites"` -> `forbiddenrites`, `"Standard"` -> `standard`).
   - Note: `/api/protected/poe2/builds/{hash}/search` and `/api/protected/characters/...` are session-protected, so use URL-driven browser inspection (`browser` subagent) for build queries and character details.

## 2. Construct Direct Filter URLs

Base URL: `https://poe.ninja/poe2/builds/{leagueUrl}`

| Filter | Query Param | Example |
|---|---|---|
| Ascendancy / Class | `class` | `?class=Lich` |
| Main Skill(s) | `skills` | `&skills=Essence+Drain` |
| Spirit Skill(s) | `spiritgems` | `&spiritgems=Virtuous+Barrier` |
| Linked Supports | `linkedgems-<Skill>` / `spiritlinkedgems-<Skill>` | `&spiritlinkedgems-Virtuous%20Barrier=Armour+Demolisher+II` |
| Any Socketed Gem | `allskills` | `&allskills=Magnified+Area+II` |
| Items (Include / Exclude) | `items` | `&items=Lavianga%27s+Spirits%2C!Rare+Ring` (`!` excludes) |
| Keystones / Passives | `keypassives` | `&keypassives=Chaos+Inoculation` |
| Anointed Passives | `anointed` | `&anointed=Paragon` |
| Weapon Setup | `weaponmode` | `&weaponmode=Wand+%2F+Focus` |
| Traits | `traits` | `&traits=Crit` |
| Level / Life / Sort | `min-level`, `max-level`, `sort` | `&min-level=70&max-level=90&sort=dps` |
| Progression Snapshot | `timemachine` | `&timemachine=day-5` (`day-1`..`day-6`, `week-1`..`week-12`) |
| Passive Tree Heatmap | `heatmap` | `&heatmap=true` |

## 3. Browser Inspection Checklist

Delegate to the `browser` subagent with the constructed URL to extract:
1. **Sidebar Meta Consensus:** Top `Main Skills`, `Spirit Skills`, `<Skill> Linked Gems`, `Items` (Uniques + base types), `Anointed Passives`, `Keystones`, and `Weapon Configuration` percentages.
2. **Progression Comparison:** Check `timemachine=day-3` / `day-5` vs. `Latest snapshot` when looking for mid-game or budget-friendly transitions instead of mirror-tier endgame gear.
3. **Character Detail & PoB2 Export:** Open 1–3 representative characters (matching level/budget) and extract:
   - `Import Code for Path of Building` (base64 PoB2 share code) or `pob2://poeninja/overview/code?...`
   - Full `Skills` + linked supports, `Equipment` + `Base Jewels`, `Quest Rewards`, and `Defensive` stats.

## 4. Closed-Loop Stack Integration & Meta Diff

1. **Level-Bracketed Query:** Filter `poe.ninja` to `&min-level=<charLevel-4>&max-level=<charLevel+12>` so comparisons reflect realistic next-step upgrades rather than Level 99 mirror gear.
2. **Side-by-Side Gain/Loss Matrix (Before Editing):** Compare the active PoB Redux build (`build_summary`, `get_stats`, `get_items`, `get_skills`) against 1–2 representative `poe.ninja` characters across:
   - **Offense & Gem Levels:** Total/Combined DPS, `+All Spell` / `+Chaos Spell` levels on Wand/Focus/Amulet, support gem links, and Cast Speed.
   - **Spirit Budget:** `spirit` vs. `spiritReserved` (flag negative `spiritUnreserved` immediately) and which Spirit skills are worth keeping.
   - **Defense & Resistances:** Life, ES, EHP, Physical/Elemental/Chaos Max Hit, and Chaos/Elemental resistance gaps.
   - **Passives & Uniques:** Unspent passive points (`pointsAvailableMax - passivePointsSpent`), Keystones, Anoints, and meta Uniques.
3. **Test in PoB Redux (`poe2-pob-redux`):** Use `checkpoint` on the active build to simulate specific item/gem/node changes before buying or respec'ing.
4. **Update `BuildProfiles/*.json` & Search Trade2:** Translate validated `TargetUniques`, `StatWeights`, and `PassiveTargetNotables` into `BuildProfiles/<ProfileName>.json` and run `poe2-trade-agent` Instant Buyout searches within budget.

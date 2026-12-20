---
name: poe2-mobalytics-builds
description: >-
  Scrape and diff all variant tabs (ACT 1-4, Early Endgame, Endgame) of a
  Mobalytics PoE2 build guide (https://mobalytics.gg/poe-2/builds/...) by
  parsing window.__PRELOADED_STATE__ from rawHtml. Use whenever checking for
  Mobalytics build guide updates, gem/support progressions, uniques, or
  passive priorities.
---

# Mobalytics PoE2 Build Guide Extractor (`poe2-mobalytics-builds`)

## Why `rawHtml` Instead of `markdown`
Standard `firecrawl_scrape` (`formats: ["markdown"]`) only renders the default first variant tab (`ACT 1`) and omits `ACT 2`, `ACT 3`, `ACT 4 - Endgame`, `EARLY ENDGAME`, `ENDGAME (LOW LIFE)`, and the exact `updatedAt` ISO timestamp.

## Procedure
1. Call `firecrawl_scrape` with `formats: ["rawHtml"], maxAge: 0` on the Mobalytics build URL.
2. Locate the `<script>` tag containing `window.__PRELOADED_STATE__=` and decode the JSON object.
3. Navigate to:
   `state["poe2State"]["apollo"]["graphqlV2"]["queries"][i]["state"]["data"][0]["game"]["documents"]["userGeneratedDocumentBySlug"]`
   (find the query entry containing `userGeneratedDocumentBySlug`).
4. Extract:
   - **Variant titles & notes:** `data.content[11].data.childrenVariants` (`id` -> `title`, rich-text notes).
   - **Variants array:** `data.data.buildVariants.values`:
     - **Skills & Supports:** `skillGems.gems[]` -> `activeSkill.name`, `weaponSet`, `subSkills[].gemSlug`.
     - **Equipment & Uniques:** `equipment.<slot>.commonItem` -> `name`, `isUnique`, `stats`.
     - **Passives & Ascendancy:** `passiveTree.ascendancyTree.priorityList[].name`, `passiveTree.mainTree.priorityList[].name`, and `selectedSlugs` counts (`mainTree`, `set1Tree`, `set2Tree`).
   - **Prose & Inline Skill Chips (Lexical JSON):** Mobalytics stores guide text in Lexical JSON under
     `simplifiedContent.value.root`, `descriptionPoeEquipment.value.root`, `descriptionPoeSkillGems.value.root`,
     `descriptionPoe2PassiveTree.value.root`, and `childrenVariants[].description.value.root`.
     When converting Lexical nodes to Markdown, **render `type == "static-data-widget"` as `node["label"]`**
     (otherwise inline skill/item/passive names vanish and rotations print as `" ->  ->  ->  /"`).
   - **Mapping Content Blocks to Variants:** Map each widget block ID back to its tab using
     `NgfDocumentCmWidgetContentVariantsV1.data.childrenVariants[].childrenIds`.
   - **Script Hygiene:** For complex `rawHtml` JSON parsing on Windows PowerShell 5.1, write a standalone
     `.py` script in `scratch/` instead of inline `python -c` f-strings.
5. Compare extracted variants against `DPB2_Live/Plugins/ForbiddenRitesBot/BuildProfiles/*.json` (e.g. `RequiresChaosInoculation`, `TargetUniques`, `PassiveTargetNotables`, support gem priorities).

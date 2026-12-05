---
trigger: model_decision
description: Official GGG Path of Exile 2 forum monitoring, patch-note/announcement triage, and PoE1/PoE2 forum isolation rules.
---

# PoE2 Official Forum Intelligence Rules

1. **PoE2 Forum Exclusivity**: Only treat PoE2-specific sections (`view-forum/2211`, `2212`, `2213`, `2214`, `2215`, `2216`, `2217`, `2218`, `xboxgamepreviewbugs`, `2220`, `poe2-press`) as authoritative for PoE2 mechanics, patches, and known bugs. Never apply PoE1-only `patch-notes`, `dev-manifesto`, or `bug-reports` threads to PoE2.
2. **Rate-Limit & Staff-Filter Discipline**: When scraping `pathofexile.com/forum`, batch `<= 5` `firecrawl_scrape` calls per turn (`10 req/min` limit) and append `/filter-account-type/staff` on multi-page official threads.
3. **Use `poe2-forum-intel` Skill**: Load [`.agents/skills/poe2-forum-intel/SKILL.md`]() whenever checking for new PoE2 announcements, patch notes, item filter updates, or GGG known issues, and update [`knowledgebase/19-poe2-official-forum-directory-and-update-sources.md`]() with new findings.

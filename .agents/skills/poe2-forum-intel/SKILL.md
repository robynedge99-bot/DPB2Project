---
name: poe2-forum-intel
description: >-
  Monitor, scrape, and triage official Path of Exile 2 (PoE2) community channels
  (pathofexile2.com/community/{patch-notes/new,announcement,feedback,post/11087,post/1758})
  and map findings to DPB2 offsets, loot filters, GGPK sync, and ForbiddenRitesSuite impacts.
  Use whenever checking for upcoming PoE2 updates, patch notes, hotfixes,
  item filter changes, or confirmed game bugs.
---

# PoE2 Official Forum Intelligence (`poe2-forum-intel`)

Use this skill whenever checking for upcoming **Path of Exile 2** announcements, patch notes, hotfixes, item filter changes, or confirmed GGG bugs.

---

## 1. Authoritative PoE2 Forum Channels

Full directory & historical snapshot: `knowledgebase/19-poe2-official-forum-directory-and-update-sources.md`.

| Channel | URL | Primary Signal |
| :--- | :--- | :--- |
| **Patch Notes (1.0+)** | `https://pathofexile2.com/community/patch-notes/new` | Exact patch notes (`1.0.0c`, hotfixes, restarts, and server maintenance windows). |
| **Announcements (1.0+)** | `https://pathofexile2.com/community/announcement` | Feature spotlights, league/`1.0` mechanics, **Item Filter Information**. |
| **Feedback & Bug Reports** | `https://pathofexile2.com/community/feedback` | Active community bug reports and GGG triage. |
| **Known Issues / Tracker** | `https://pathofexile2.com/community/post/11087` & `https://pathofexile2.com/community/post/1758` | Confirmed active GGG game bugs (check before blaming DPB2/bot code for softlocks). |
| **Legacy EA Forums (Locked 2026-12-13)** | `https://www.pathofexile.com/forum/view-forum/{2211,2212,2214}` | Read-only historical archive only — do **not** poll for new patches. |

---

## 2. Throttled Scraping & Staff-Filter Workflow

1. **Respect `firecrawl_scrape` Rate Limits (`10 req/min`)**:
   - Batch **at most 5–6 `firecrawl_scrape` calls per turn** (`formats: ["markdown"]`).
2. **Isolate GGG Staff Posts**:
   - On multi-page announcement or patch-note threads, append `/filter-account-type/staff` to the thread URL (e.g., `https://www.pathofexile.com/forum/view-thread/4022238/filter-account-type/staff`) so player replies do not waste context or credits.
3. **Parallel Full-Forum Audit**:
   - For a comprehensive multi-section sweep, run [`workflows/poe2_forum_audit_workflow.py`](./workflows/poe2_forum_audit_workflow.py) via `run_workflow`.

---

## 3. Post-Patch & Pre-Release Impact Triage Matrix

Whenever a new announcement, patch, or hotfix is found, map it to the affected workspace subsystems:

| Forum Signal | Workspace Action |
| :--- | :--- |
| **New `Item Filter Information` classes/bases** | Update loot filters, verify `RenderArt` entries in `evidence/poe2-unique-renderart-catalog.json`, and run `scripts/Sync-ExileData.ps1` once live. |
| **Engine / CPU / Memory / Major Patch (`1.0`, `0.x.y`)** | Expect PoE2 C++ struct/offset shifts. Run `dpb2-patch-differ` (`Sync-Dpb2WebPortal.ps1`, `Extract-Dpb2Release.ps1`, `Compare-Poe2Offsets.ps1`). |
| **New Classes, Ascendancies, Skills, or UI (`Active Pause`, `Death Recap`, `Reforging`)** | Audit `ForbiddenRitesSuite` (`ForbiddenRitesBot`, `ForbiddenRitesRoutine`, `ForbiddenRitesMover`) for new UI wrappers, skill/gem rules, or quest states. |
| **Confirmed GGG Bug (`3594260` / `2214`)** | Add defensive workarounds or avoid false-positive bot-bug diagnoses during live `Watch-Dpb2Session.ps1` monitoring. |

---

## 4. Knowledgebase Sync & Verification

1. Record significant new announcements, patch notes, and dates in `knowledgebase/19-poe2-official-forum-directory-and-update-sources.md`.
2. On Windows PowerShell, use `Select-String` (not `rg`) when searching local knowledgebase/codebase files.

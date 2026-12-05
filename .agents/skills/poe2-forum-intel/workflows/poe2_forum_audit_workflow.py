"""
poe2_forum_audit_workflow.py — Antigravity run_workflow script for parallel
triage of official Path of Exile 2 GGG forum channels.

Usage via run_workflow tool:
  run_workflow(
      ScriptPath="<WORKSPACE_ROOT>/.agents/skills/poe2-forum-intel/workflows/poe2_forum_audit_workflow.py",
      Description="Audit official PoE2 GGG forums (2211, 2212, poe2-press, 3594260) for updates and DPB2 impacts",
  )
"""

FORUM_TARGETS_DEFAULT = [
    ("Early Access Announcements (2211)", "https://www.pathofexile.com/forum/view-forum/2211"),
    ("Early Access Patch Notes (2212)", "https://www.pathofexile.com/forum/view-forum/2212"),
    ("PoE2 Press Releases (poe2-press)", "https://www.pathofexile.com/forum/view-forum/poe2-press"),
    ("Known Issues Sticky (3594260)", "https://www.pathofexile.com/forum/view-thread/3594260"),
]

targets = (args or {}).get("targets") or FORUM_TARGETS_DEFAULT

with phase("Parallel PoE2 Forum Channel Triage"):
    channel_reports = parallel([
        agent(
            prompt=(
                f"You are auditing the official Path of Exile 2 forum channel: {label} ({url}).\n"
                "1. Read `.agents/skills/poe2-forum-intel/SKILL.md`.\n"
                "2. Scrape the target URL using `firecrawl_scrape` (`formats=['markdown']`). "
                "For any high-priority new thread, scrape it with `/filter-account-type/staff` appended.\n"
                "3. Summarize the latest threads/notes, dates, and concrete impacts on DPB2 offsets, "
                "loot filters (`Item Filter Information`), `ForbiddenRitesSuite` combat/questing/UI, "
                "or known GGG game bugs."
            ),
            type_name="self",
            role=f"Forum Auditor ({label.split('(')[0].strip()})",
        )
        for label, url in targets
    ])

with phase("Synthesize Prioritized PoE2 Update & Impact Report"):
    summary = agent(
        prompt=(
            "Combine the per-channel PoE2 forum audit reports below into a single prioritized "
            "Update & Engineering Impact Report (grouped into: 1. New Announcements & Features, "
            "2. Patch Notes & Hotfixes, 3. Confirmed Known Issues, 4. Action Items for DPB2 / "
            "ForbiddenRitesSuite / Loot Filters / knowledgebase):\n\n"
            + "\n\n---\n\n".join(str(r) for r in channel_reports)
        ),
        type_name="research",
        role="Lead PoE2 Update Analyst",
    )

return summary

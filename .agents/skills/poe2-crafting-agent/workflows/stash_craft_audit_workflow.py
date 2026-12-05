"""
stash_craft_audit_workflow.py — Antigravity run_workflow script for parallel multi-slot
PoE2 Crafting vs. Trade2 Upgrade Evaluation.

Usage via run_workflow tool:
  run_workflow(
      ScriptPath="<WORKSPACE_ROOT>/.agents/skills/poe2-crafting-agent/workflows/stash_craft_audit_workflow.py",
      Description="Audit equipped gear and Stash craft candidates across slots in parallel",
      Args={"slots": ["Wand/Sceptre", "Focus", "Helmet", "Body Armour", "Boots", "Gloves", "Amulet", "Rings & Belt"]}
  )
"""

SLOTS_DEFAULT = [
    "Weapon & Offhand (Wand / Sceptre / Focus)",
    "Body Armour & Helmet (ES / Spirit / +Minion)",
    "Boots & Gloves (30-35% MS / ES / Resists)",
    "Jewellery & Jewels (Amulet / Rings / Belt / Basic & Time-Lost Jewels)",
]

slots = (args or {}).get("slots") or SLOTS_DEFAULT

with phase("Parallel Slot & Stash Craft EV Audit"):
    slot_reports = parallel([
        agent(
            prompt=(
                f"You are auditing PoE2 crafting & virtual-finish opportunities for slot group: {slot_group}.\n"
                "1. Read `.agents/skills/poe2-crafting-agent/SKILL.md`.\n"
                "2. Use `.agents/skills/poe2-crafting-agent/scripts/Poe2CraftAdvisor.py` (`odds` / `list-corpora`) "
                "and `evidence/poe2-live-economy-snapshot.json` to compute exact probabilities, 90th-percentile "
                "currency requirements, and the 8 PoE2 Engine Safety Guards for the highest-ROI self-craft or "
                "near-miss Rare virtual finish in this slot group.\n"
                "3. Return a concise markdown table of: Base/Candidate, Recommended Craft Sequence, Hit Odds, "
                "Mean & 90% Cost (Ex), Safety Guards Triggered, and Craft-vs-Trade2 Verdict."
            ),
            type_name="research",
            role=f"Craft Auditor ({slot_group.split('(')[0].strip()})",
        )
        for slot_group in slots
    ])

with phase("Synthesize Ranked Crafting Action Plan"):
    summary = agent(
        prompt=(
            "Combine the per-slot PoE2 crafting audit reports below into a single prioritized, bankroll-safe "
            "Crafting Action Plan ranked by Expected Upgrade Value per Exalted Orb spent, highlighting any "
            "0-RNG rescues (Flux swaps, Quality/Rune sockets, Amulet Instilling) first:\n\n"
            + "\n\n---\n\n".join(str(r) for r in slot_reports)
        ),
        type_name="research",
        role="Lead PoE2 Crafting Strategist",
    )

return summary

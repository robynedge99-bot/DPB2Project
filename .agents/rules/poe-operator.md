---
trigger: model_decision
description: Dedicated live in-game operator (@poe) routing rule. Trigger whenever the user writes @poe or asks Antigravity to inspect or execute direct in-game Path of Exile 2 actions (stash withdraw/deposit, tab switch, inventory/UI/entity queries, crafting/gear/vendor actions, or bot start/stop) via DPBMcpEval (:5100/mcp) and Dpb2Supervisor (:5150).
---

# `@poe` Live In-Game Operator Routing

Whenever the user types **`@poe`** or asks you to perform a direct in-game action in Path of Exile 2:

1. **Read & Follow [`.agents/skills/poe-in-game-operator/SKILL.md`](../skills/poe-in-game-operator/SKILL.md)** before issuing any live game action.
2. **Enforce the Stop-First Safety Gate**:
   - Check `http://localhost:5100/health` (or `get_health`) first.
   - Mutating direct-control tools **require** `InGame == true`, `IsDead == false`, and `BotRunning == false` (DPB2 stopped). Never fight with a running autonomous `ForbiddenRitesBot` loop.
   - For irreversible, high-value, or destructive actions (consuming expensive currency/Omens, vendoring/disenchanting rares/uniques, dropping items, deleting/spending currency on trades), confirm with the user first unless they explicitly instructed that exact action.
3. **Prefer Structured MCP Tools Over Roslyn `execute`**:
   - Use `scripts/Invoke-McpTool.ps1` for `get_health`, `list_open_uis`, `get_inventory`, `get_nearby_entities`, `get_stash_info`, `switch_stash_tab`, `stash_withdraw`, and `stash_deposit`.
   - Use `scripts/Invoke-McpEval.ps1 -CodeFile <scratch.cs>` only when no structured tool exists yet, and always wrap input calls in `ProcessHookManager.Enable()` / `try { ... } finally { ClearAllKeyStates(); Disable(); }`.
4. **Report Before/After Verification**:
   - Always report exact before/after counts (e.g., stash stack, inventory stack, active tab, cursor clear, `ProcessHookEnabled == false`) in a concise reply.
5. **Investigate → Dry-Run → Action → Verify → Persist**:
   - When an `@poe` request has no structured tool yet, inspect live state + search `ForbiddenRitesSuite/` or reflect types via `Invoke-McpEval.ps1 -CodeFile`, dry-run first when possible, execute with `ProcessHookManager.ClearAllKeyStates()` + `Disable()` cleanup (never `LokiPoe.Input.ReleaseAllKeys()`, which does not exist in `0.4.6.16`), and offer to promote recurring actions into `DPBMcpEval/McpDirectControl.cs`.
6. **Live Safety Invariants (Crash & Aura Guards)**:
   - Never blindly call `p.GetValue(null)` across `LokiPoe.InstanceInfo` static properties (causes a hard native crash on passive `.dat` getters in `0.4.6.16`).
   - Always verify `g.IsActive == true` (for all `CanToggle` auras) and `LokiPoe.Me.Spirit` after modifying any aura/persistent skill supports, and verify both `SetQuantityIWant` and `SetQuantityIHave` before calling `CurrencyExchangeUi.LockAndPlaceOrder()`.

---
name: poe-in-game-operator
description: >-
  Execute direct, verified in-game Path of Exile 2 (PoE2) actions from Antigravity chat (triggered by @poe
  or natural-language game-control requests) via DPBMcpEval (http://localhost:5100/mcp) and Dpb2Supervisor
  (http://localhost:5150) while DPB2's autonomous bot loop is stopped. Covers stash inspection, tab switching,
  exact split-stack withdraws/deposits, inventory/UI queries, safe one-off C# actions, and ProcessHookManager
  cleanup guarantees.
---

# `@poe` — Live In-Game Operator Skill

Use this skill whenever the user invokes **`@poe`** in chat or asks Antigravity to interact directly with the running Path of Exile 2 client (e.g., `"@poe take 1 divine orb from Cur"`, `"@poe check what's in my stash"`, `"@poe put all chaos orbs back in Cur"`).

## 1. Safety Gates (MANDATORY)

1. **Check Live State First**: Query `http://localhost:5100/health` (or `Invoke-McpTool.ps1 -ToolName "get_health"`).
2. **Stop-First Invariant for Mutating Actions**:
   - Every mutating action requires `InGame == true`, `IsDead == false`, and **`BotRunning == false`**.
   - If `BotRunning == true`, **do not** inject competing inputs — ask the user to pause/stop DPB2 (or call `POST http://localhost:5150/api/control/stop` only if the user explicitly asked to stop the bot).
3. **Hook Cleanup Guarantee**:
   - Structured tools in `DPBMcpEval/McpDirectControl.cs` acquire a `SemaphoreSlim`, enable `ProcessHookManager` only when needed, roll back stranded cursor items on failure, and always execute `ClearAllKeyStates()` + `Disable()` in `finally`.
   - Any fallback Roslyn `execute` script **must** do the exact same `try { ... } finally { ClearAllKeyStates(); Disable(); }` pattern.
4. **High-Value / Irreversible Action Confirmation**:
   - Stash inspect, tab switch, withdraw, and deposit are reversible.
   - Ask for explicit confirmation before **destroying, vendoring, disenchanting, dropping, consuming high-value currency/Omens, or committing trades**.
5. **Never Co-Run External Input Drivers**:
   - Do not use Win32 `SendInput` / `EconCrafter.exe` / `ExileCore2` alongside DPB2; always drive PoE2 through `DPBMcpEval` (`SoftMagic.dll` / `ProcessHookManager`).

## 2. Structured MCP Tools (`DPBMcpEval` on `:5100/mcp`)

Use [`scripts/Invoke-McpTool.ps1`](../../../scripts/Invoke-McpTool.ps1) (preferred — zero Roslyn compile overhead):

| Tool | Type | Key Arguments | Purpose |
| :--- | :--- | :--- | :--- |
| `get_health` | Read-only | *(none)* | Zone, `BotRunning`, `ProcessHookEnabled`, `InGame`, FPS/latency, telemetry |
| `list_open_uis` | Read-only | *(none)* | Currently open PoE2 UI panels |
| `get_inventory` | Read-only | *(none)* | Main inventory items (`localId`, `name`, `itemClass`, `rarity`, `stack`, `x`, `y`) |
| `get_nearby_entities` | Read-only | `radius` (default `80`) | Nearby hostile monsters, chests, and world items |
| `get_stash_info` | Read-only | *(none)* | Stash tab list, current open tab, and items (`CurrencyTab` or `InventoryControl`) |
| `switch_stash_tab` | Action | `tabName` | Switches open stash tab via `TabControl.SwitchToTabMouse` |
| `stash_withdraw` | Action | `itemName`, `amount` (`1`), optional `tabName` | Withdraws exact count via `SplitStack` (or `FastMove` for full stack), merges into existing stack or places in free cell |
| `stash_deposit` | Action | `itemName`, `amount` (`0` = all), optional `tabName` | Deposits full stack via `FastMove` or partial count via `SplitStack` |

### Examples
```powershell
# Inspect current open stash tab and all tabs
& ".\scripts\Invoke-McpTool.ps1" -ToolName "get_stash_info"

# Switch to Cur tab and withdraw 1 Divine Orb
& ".\scripts\Invoke-McpTool.ps1" -ToolName "stash_withdraw" -Arguments @{ itemName = "Divine Orb"; amount = 1; tabName = "Cur" }

# Deposit 1 Divine Orb back into Cur tab
& ".\scripts\Invoke-McpTool.ps1" -ToolName "stash_deposit" -Arguments @{ itemName = "Divine Orb"; amount = 1; tabName = "Cur" }

# Deposit all Chaos Orbs from main inventory into current tab
& ".\scripts\Invoke-McpTool.ps1" -ToolName "stash_deposit" -Arguments @{ itemName = "Chaos Orb"; amount = 0 }
```

## 3. Fallback for Unsupported Actions (`Invoke-McpEval.ps1`)

If no structured tool exists yet for the requested action (or if the running `DreamPoeBot.exe` has not restarted since a `DPBMcpEval` update), write a scratch C# file and invoke:
```powershell
& ".\scripts\Invoke-McpEval.ps1" -CodeFile "<artifact_scratch>\action.cs"
```
- Always check `if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead) return ...;`
- Always check `if (BotManager.IsRunning) return ...;`
- Always wrap mutations in `enabledByUs` + `LokiPoe.ProcessHookManager.Enable()` / `finally { ClearAllKeyStates(); if (enabledByUs) Disable(); }`.
- Always check `item.FitsEquipRequirements` (never `item.CanUse`) for gear, and never use `FastMove` to equip gear.
- Never use `Thread.Sleep` in bot loop code; keep one-off eval waits short and always verify `CursorItemOverlay.IsOpened == false` before returning.

## 3a. Self-Discovery Protocol (When No Tool Exists Yet)

Whenever the user asks `@poe` to perform an action without an existing structured tool:
1. **Inspect live state first**: `get_health`, `list_open_uis`, `get_inventory`, or `get_stash_info`.
2. **Search proven stack code**: search `ForbiddenRitesSuite/` or use `dpb2-sdk-navigator` before inventing API calls.
3. **Reflect live if uncertain**: use `scripts/Invoke-McpEval.ps1 -CodeFile` to inspect `GetMethods()` / `GetProperties()` on the exact DPB2 wrapper type.
4. **Dry-run before mutating**: call `actually*: false` or read-only checks first whenever supported.
5. **Execute safely & verify**: wrap input calls with `enabledByUs` + `ProcessHookManager.Enable()` / `finally { ClearAllKeyStates(); if (enabledByUs) Disable(); }`, check `CursorItemOverlay.IsOpened == false`, and report before/after counts.
6. **Promote recurring actions**: if the action will be reused, add a structured tool to `DPBMcpEval/McpDirectControl.cs` + `McpHttpServer.cs`, compile `-c Release -p:SkipDeploy=true`, copy to `DPB2_Live/Plugins/McpEval/`, and update this skill.

## 3b. Verified DPB2 `0.4.6.16` Stash, Inventory & Hook Gotchas

- `LokiPoe.InGameState.StashUi.CurrencyTab` is a `static` class — iterate `typeof(LokiPoe.InGameState.StashUi.CurrencyTab).GetProperties(BindingFlags.Public | BindingFlags.Static)` where `PropertyType == typeof(InventoryControlWrapper)` and read `ctrl.CustomTabItem`.
- `TabControlWrapper` exposes `CurrentTabName` (no `CurrentTabType`).
- `Inventory.CanFitItem(sizeX, sizeY, out int fx, out int fy)` requires `out` parameters.
- `LokiPoe.Input.ReleaseAllKeys()` does **not** exist in `DreamPoeBot.dll` `0.4.6.16`; use `LokiPoe.ProcessHookManager.ClearAllKeyStates()`.
- `SplitStack(1, true)` returns `SplitStackResult.None` on success (`ProcessHookManagerNotEnabled` if hook is off) and places the split stack onto `CursorItemOverlay`.
- `PlaceCursorInto(fx, fy, false, true)` returns `PlaceCursorIntoResult.None`; `FastMove(localId, true, true)` deposits back into `CurrencyTab`.
- `DPB2_Live\Plugins\McpEval\McpEval.dll` is **unlocked** while `DreamPoeBot.exe` runs (copy succeeds), but newly deployed tools only activate after `DreamPoeBot.exe` restarts.
- **Supervisor `--autostart` Trap**: `POST http://localhost:5150/api/control/restart-dpb2` resets `_manualPause = false` and launches `DreamPoeBot.exe` with `--autostart`. Do not call `restart-dpb2` during a manual/stopped session unless the user wants DPB2 restarted and stopped again (or after adding a `restart-dpb2-paused` endpoint).
- **`Gemcutting` Namespace & Call Contract (`0.4.6.23`)**: `SkillGemcuttingUi`, `SupportGemcuttingUi`, and `SpiritGemcuttingUi` live under **`LokiPoe.InGameState.Gemcutting.*`** (not `LokiPoe.InGameState.*`). Invoke **`offer.EngraveOrUpgrade()`** directly on the `SkillUpgrade` instance (no `Select()` overload). Check `s.IsVisible && s.CanEngraveOrUpgrade` in live `SupportGemcuttingUi` to distinguish Tier 4 (`Lv 45`) vs Tier 5 (`Lv 55+`) supports (e.g., `Rapid Attacks II` & `Potent Exposure` are Tier 4; `Close Combat II`, `Ancestral Call II`, and `Charged Mark` are Tier 5).
- **World-Click & Stash Enum Contracts (`0.4.6.23`)**: Use `LokiPoe.ClientFunctions.WorldToScreen(obj.Position.MapToWorld3(), out sx, out sy)` + `MouseManager.SetMousePosition(sx, sy)` + `MouseManager.ClickLMB(sx, sy)` (no `LokiPoe.Input.SetMousePos`). Compare `FastMove(...)` and `PlaceCursorInto(...)` results via `.ToString() == "None"` rather than referencing `LokiPoe.InGameState.FastMoveResult` / `PlaceCursorIntoResult`.

## 3c. Verified Live Recipes (`Ange`, `SkillGemPanelUi`, `SupportGemcuttingUi`, `Sock`)

- **Hard Crash Guard — Never Blindly Reflect `LokiPoe.InstanceInfo`**: Calling `p.GetValue(null)` across `typeof(LokiPoe.InstanceInfo).GetProperties(BindingFlags.Public | BindingFlags.Static)` matching `"Passive"`/`"Weapon"` caused a hard native crash in `DreamPoeBot.exe` right after `ClassPassiveSkillOverrides.dat` / `PassiveSkillVariants.dat` loaded. Always invoke explicit known-safe getters only.
- **`CurrencyExchangeUi` (`Ange`) Workflow & `1:1` Trap**:
  - Click `Ange` (`WorldToScreen(ange.Position.MapToWorld3())`) → `NpcDialogUi.Converse("Currency Exchange")`.
  - Use `SelectCurrencyIWant(...)`, `SelectCurrencyIHave(...)`, `MarketRatios` (`IWant`, `IHave`, `Stock`), `Orders` (`OrderStatus`, `BuyingName`, `BuyingQuantity`, `SellingName`, `SellingQuantity`), `SetQuantityIWant(n)`, `SetQuantityIHave(n)`, `LockAndPlaceOrder()`.
  - **Always explicitly set both `SetQuantityIWant` AND `SetQuantityIHave`** — `I Have` defaults to greyed italic `1:1` and will wildly overpay if left unset.
  - Filled orders (`OrderStatus == 1, SellingQuantity == 0`) remain inside `Ange` until manually claimed.
- **`SkillGemPanelUi` Orbs & Support Socketing**:
  - Orbs (`Perfect Jeweller's Orb`, `Gemcutter's Prism`): `InventoryControl_Main.UseItem(orb.LocalId, true)` → verify `CursorItemOverlay.IsOpened` → `SkillGemPanelUi.InventoryControl.ApplyCursorTo(gem.LocalId, true)`.
  - Supports (gem-socketed skills): `entry.BringIntoView(0)` → `entry.SupportSockets[idx].CenterClickLocation()` → `invCtrl.Pickup(sup.LocalId, true)` → `MouseManager.SetMousePosition` + `ClickLMB`. If swapping displaces an old gem onto cursor, place it into `invCtrl.Inventory.CanFitItem(1, 1, out fx, out fy)`.
  - Always re-read `SkillGemPanelUi.InventoryControl.Inventory.Items` after mutating (never trust stale `entry.Item`).
  - **Weapon-granted skills** (`Sigil of Power`, `Soulrend`) are **not** in `SkillGemPanelUi.Gems`: walk up 4 levels from `Gems[0].Element.Parent`, match the row via `FindTextInElementChildrens("<Skill Name>")`, and collect visible `ControlType == 848` elements (`socks[0]` = skill icon, `socks[1..]` = support sockets).
- **`SupportGemcuttingUi` Category & Auto-Socket Gotchas**:
  - Opens filtered to the last-selected skill tab — engraving outside that filter returns `CaNotEngraveUpgrade`. Always call `cat.Select()` on the target skill category (or `"All Gems"`) and check `entry.IsVisible && entry.CanEngraveOrUpgrade`.
  - Engraving from a **specific skill category tab** (e.g., `"Blasphemy"`, `"Withering Presence"`) **auto-sockets** the cut support directly into that skill's empty socket.
  - Verify a free `1x1` inventory cell exists before calling `EngraveOrUpgrade()`.
- **Mandatory Spirit Aura Audit**: Adding supports with reservation multipliers (e.g., `Clarity II`, `Heightened Curse` on `Blasphemy`) silently disables persistent auras when `Reserved > Total`. Always check `g.IsActive == true` for every `g.CanToggle` entry and `LokiPoe.Me.Spirit` (`Available / Total / Reserved`) right after support edits.
- **`Sock` Tab & `SkillsUi` Limits (`0.4.6.16`)**:
  - `Sock` items live on `LokiPoe.InGameState.StashUi.SocketableTab` (`Runes`, `GetByName(...)`), not `StashUi.InventoryControl`. (`Gem` has no typed static wrapper in `0.4.6.16`.)
  - `LokiPoe.InGameState.SkillsUi` has **no `WeaponSet` parameter** on `ChoosePassive` / `RefundPassive` — do not use it for Weapon Set I/II passive splits.
  - Gear socket order is readable via `InventoryControl_<Slot>.Inventory.Items[0].SocketedGems[idx]` (`0`-indexed).

## 4. Reporting Format

After every action, reply concisely with:
- **Action**: what ran and which tool/tab was used
- **Before → After**: exact stack/slot counts and open tab name
- **Safety State**: `cursorClear` (`true`/`false`) and `hookAfter` (`false`)

## 5. Companion Handoffs

- **Trade searches & upgrade comparisons**: hand off to [`.agents/skills/poe2-trade-agent/SKILL.md`](../poe2-trade-agent/SKILL.md)
- **Crafting EV math & bankroll checks**: hand off to [`.agents/skills/poe2-crafting-agent/SKILL.md`](../poe2-crafting-agent/SKILL.md)
- **Live crash/stall diagnostics & screenshots**: hand off to [`.agents/skills/dpb2-live-observability/SKILL.md`](../dpb2-live-observability/SKILL.md)

---
name: poe2-pob-redux
description: >-
  Connect to and drive the local PoB Redux (Path of Building 2) MCP server
  (http://127.0.0.1:7315/mcp) to inspect builds, compute DPS/EHP/Spirit/Resist
  stats, plan passive trees, craft/optimize gear, generate weighted Trade2 links,
  and export stage-aware BuildProfile JSONs for ForbiddenRitesBot.
---

# PoB Redux MCP Workflow (`poe2-pob-redux`)

Use this skill when working with **PoB Redux** (`v0.5.13+`, PoE2 mode) via its local Streamable HTTP MCP server.

## 1. Connection & Session Setup

- **Endpoint:** `http://127.0.0.1:7315/mcp` (active only while PoB Redux is running with **Settings -> MCP server** enabled).
- **Token:** `%APPDATA%\dev.pobredux.desktop\mcp-token`
- **Global Antigravity Config:** `%USERPROFILE%\.gemini\config\mcp_config.json` under `"mcpServers.pob-redux"`.
- **Direct HTTP Fallback (if native MCP tools are not yet loaded in the current session):**
  1. `POST http://127.0.0.1:7315/mcp` with `Accept: application/json, text/event-stream`, `Authorization: Bearer <token>`, and JSON-RPC `initialize` (`protocolVersion: "2025-03-26"`).
  2. Capture `mcp-session-id` response header and send `notifications/initialized`.
  3. Call `tools/list` or `tools/call` with `mcp-session-id` header set; parse the last `data:` SSE line.

## 2. Core Tool Groups (81 Tools)

1. **Build & Loadout Inspection:**
   - `list_local_builds` (reads `Documents/Path of Building (PoE2)/Builds`), `load_build` (XML path, share code, or URL), `get_character`, `get_loadouts` / `select_loadout`, `build_summary`, `get_stats`, `list_stat_keys`, `get_sidebar`, `sanity_check`.
2. **Safe What-If Editing:**
   - Always call `checkpoint` before speculative gear/tree/gem edits and `rollback` if an edit regresses DPS, EHP, Spirit, or Resistances.
   - **Never overwrite the user's open build with `load_build` unprompted:** `load_build` replaces the active tab in PoB Redux. Before comparing against an external `poe.ninja` / Maxroll build, either:
     1. Compare the open build's `build_summary` / `get_stats` / `get_items` / `get_skills` directly against the extracted `poe.ninja` character data, **or**
     2. Only call `load_build` after taking a `checkpoint` + `export_build` AND getting explicit user confirmation to temporarily swap the active tab (then `rollback` / reload when done).
3. **Passive Tree & Pathing:**
   - `get_tree_state`, `search_tree`, `node_info`, `node_path_cost`, `path_plan`, `alloc_path`, `alloc_node`, `dealloc_node`, `tree_suggest`, `list_power_stats`, `set_attribute_choice`, `list_specs` / `select_spec`.
4. **Gear, Crafting & Trade2:**
   - `get_items`, `list_items`, `search_item_db`, `equip_from_item_db`, `equip_item_raw`, `list_bases`, `list_affixes`, `craft_rare`, `optimise_gear`, `suggest_unique_jewels`, `weighted_trade_link`.
5. **Skills, Config & Knowledge:**
   - `get_skills`, `list_gems`, `list_valid_supports`, `add_socket_group`, `add_gem`, `set_gem_levels`, `list_config_options`, `get_config`, `set_config`, `library`, `search_poedb`, `search_wiki`.

## 3. Exporting `BuildProfile` JSONs for `ForbiddenRitesBot`

- When generating or updating profiles for `ForbiddenRitesSuite/ForbiddenRitesBot/Poe2BuildProfileEngine.cs`:
  - Read `get_character`, `get_loadouts`, `get_items`, `get_skills`, `get_stats`, and `tree_suggest` / `weighted_trade_link` across each progression stage.
  - Write stage-aware `BuildProfileDocument` JSONs into `BuildProfiles/<ProfileName>.json` (never couple live bot ticks to `127.0.0.1:7315`).

## 4. Windows Troubleshooting

- **In-App Assistant (`Antigravity stopped before answering initialize`):** Do not point PoB Redux's Assistant `Program` at the desktop IDE (`Antigravity.exe`), which detaches on launch. Use the **MCP server** on port `7315` from Antigravity IDE directly, or let PoB Redux download its standalone agent / use **Ollama (Local)**.

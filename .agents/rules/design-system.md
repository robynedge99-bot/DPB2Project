---
trigger: glob
globs:
  - "Dpb2Supervisor/Dpb2Supervisor.Web/**/*"
  - "Dpb2Supervisor/Dpb2Supervisor.App/wwwroot/**/*"
description: "DPB2 Autonomous Supervisor UI Design System — Hybrid PoE2 Obsidian Console"
---

# DPB2 Autonomous Supervisor — Design System (`Hybrid PoE2 Obsidian Console`)

All frontend components in `Dpb2Supervisor/Dpb2Supervisor.Web/` MUST adhere strictly to these design tokens, typography rules, spacing grid, and layout architecture.

---

## 1. Visual Identity & Aesthetic Direction

- **Aesthetic**: **Hybrid PoE2 Obsidian Console** — combines Linear/Vercel telemetry clarity (1px hairline borders, crisp tabular numbers, zero clutter) with subtle Path of Exile 2 dark-fantasy accents (obsidian bases, antique gold/bronze highlights, corruption crimson, and arcane/spirit blues).
- **No Generic AI Templates**: No default purple gradients, no floating decorative blobs, no hardcoded hex colors inside `.tsx` components. All colors MUST reference semantic CSS custom properties or Tailwind tokens mapped to them.

---

## 2. Semantic Color Tokens (`WCAG AA+` Contrast)

Define all tokens in `src/index.css` under `:root` and map them in `tailwind.config.ts` / `@theme`:

| Token | Value | Semantic Role |
|---|---|---|
| `--bg-canvas` | `#090a0e` | Pitch obsidian page canvas |
| `--bg-surface` | `#10131b` | Primary card & sidebar surface |
| `--bg-elevated` | `#161b26` | Modals, dropdowns, hover surfaces |
| `--bg-tile` | `#0c0f16` | Recessed KPI / key-value tiles |
| `--border-subtle` | `rgba(200, 170, 110, 0.14)` | Warm bronze-tinted 1px hairline border |
| `--border-muted` | `rgba(148, 163, 184, 0.14)` | Neutral 1px divider |
| `--border-focus` | `rgba(212, 175, 55, 0.55)` | Keyboard focus ring & active border |
| `--text-primary` | `#ede9df` | Bone-white primary text (`>= 13:1` contrast) |
| `--text-secondary` | `#b8becb` | Aged-silver secondary text (`>= 8:1` contrast) |
| `--text-muted` | `#7d8799` | Muted labels & timestamps (`>= 4.6:1` contrast) |
| `--accent-gold` | `#d4af37` | Antique gold (Currency, Ex/hr, Uniques, Brand) |
| `--accent-gold-soft` | `rgba(212, 175, 55, 0.14)` | Gold badge/highlight fill |
| `--accent-crimson` | `#e11d48` | Corruption crimson (HP, Major Issues, Danger) |
| `--accent-emerald` | `#22c55e` | Healthy / Playing / Running / Armed |
| `--accent-amber` | `#f59e0b` | Warning / Break / Warming Up |
| `--accent-arcane` | `#3b82f6` | Mana / Primary action / Info |
| `--accent-spirit` | `#22d3ee` | Energy Shield / Spirit / Zone pace |

---

## 3. Typography Scale

Load Google Fonts (`Cinzel`, `Inter`, `JetBrains Mono`) with `font-display: swap`:

- **Display / Page Headers**: `'Cinzel', Georgia, serif` — used **only** for the main brand title and top-level page headers (`font-weight: 600–700`, subtle tracking `+0.02em`). Never use serif for dense data or tables.
- **UI & Body**: `'Inter', -apple-system, BlinkMacSystemFont, sans-serif` — all labels, navigation, buttons, descriptions, and modals.
- **Telemetry & Code**: `'JetBrains Mono', ui-monospace, Consolas, monospace` with `font-variant-numeric: tabular-nums` — all KPIs, vitals, timestamps, coordinates, regex strings, and log lines.

| Scale | Size / Line-Height | Font | Usage |
|---|---|---|---|
| `page-title` | `1.375rem` / `1.25` | Display (`Cinzel`) | Page header title |
| `section-title` | `0.95rem` / `1.35` | UI (`Inter` 600) | Card headers |
| `kpi-value` | `1.35rem` / `1.2` | Mono (`tabular-nums`) | Primary KPI metric |
| `body` | `0.875rem` / `1.5` | UI (`Inter` 400) | Standard text & tables |
| `label` | `0.7rem` / `1.2` | UI (`Inter` 600, uppercase, `+0.05em`) | Tile & metric labels |
| `mono-sm` | `0.775rem` / `1.45` | Mono | Log tail & regex chips |

---

## 4. 8pt Spacing Grid, Radii & Breakpoints

- **Spacing Scale**: Multiples of `4px` / `8px` (`4px`, `8px`, `12px`, `16px`, `24px`, `32px`).
  - Card padding: `20px` (`p-5`), Grid gap: `16px` (`gap-4`), Tile padding: `12px` (`p-3`).
- **Border Radii**:
  - Cards / Panels: `12px` (`rounded-xl`)
  - Nested Tiles / Inputs / Buttons: `8px` (`rounded-lg`)
  - Badges / Pills: `9999px` (`rounded-full`)
- **Responsive Breakpoints** (Tailwind standard):
  - `sm` (`640px`), `md` (`768px`), `lg` (`1024px`), `xl` (`1280px`), `2xl` (`1536px`).
  - **QA Targets**: Verified crisp with zero horizontal overflow at `1440x900` (desktop) and `390x844` (mobile).

---

## 5. Layout Shell & 9-Page Architecture

- **Shell**: Collapsible Left Sidebar (`240px` expanded / `68px` collapsed on desktop; slide-over Sheet drawer on `< lg`) + Sticky Top Command Bar (`56px` height) containing live connection status, PoE2/DPB2/Hook status pills, and grouped action buttons (`Start`, `Stop & Pause`, `Restart DPB2`, `Restart PoE2 + DPB2`, `Resume Auto-Heal`).
- **9 Grouped Pages**:
  1. **Monitor**: `Overview`, `Schedule`, `Performance`, `Incidents`, `Logs`
  2. **Economy & Build**: `Market & Build` (MarketApp + `pob-redux`), `Learning`
  3. **Tools & Control**: `Co-Pilot HUD`, `Regex Helper`, `Config Editor`

---

## 6. Micro-Interactions & Accessibility

- **Hardware-Accelerated Transitions Only**: Animate `transform` and `opacity` (`150ms–200ms cubic-bezier(0.16, 1, 0.3, 1)`). Respect `prefers-reduced-motion: reduce`.
- **Keyboard & Focus**: All interactive controls MUST have visible `:focus-visible` outlines using `--border-focus`, proper `aria-label`s, and `shadcn/ui` accessible primitives (Dialog, Sheet, Tabs, Tooltip, Select, Switch, Table).

import { useState } from "react";
import {
  CheckSquare,
  Compass,
  ExternalLink,
  Gamepad2,
  RotateCcw,
  Square,
  Swords,
} from "lucide-react";
import { Badge, Button, Card, CardHeader, StatusTile } from "@/components/ui";
import { fmtCompact, fmtDuration } from "@/lib/format";
import type { SupervisorStatus } from "@/types/supervisor";

const COMPANION_LINKS = [
  {
    name: "poe2.re",
    desc: "Regex generator for Waystones, Vendors, Tablets & Relics",
    url: "https://poe2.re/",
  },
  {
    name: "poe2db.tw",
    desc: "Mod pools, item bases, monster skills & Atlas data",
    url: "https://poe2db.tw/us/",
  },
  {
    name: "poe2wiki.net",
    desc: "PoE2 mechanics, boss guides & quest references",
    url: "https://www.poe2wiki.net/",
  },
  {
    name: "poe.ninja/poe2/builds",
    desc: "Endgame build meta, keystones & gem links",
    url: "https://poe.ninja/poe2/builds",
  },
];

const DEFAULT_CHECKLIST = [
  { id: "waystone", label: "Verify Waystone tier & mod safety before opening portal" },
  { id: "resists", label: "Confirm 75% elemental resists after area-level penalty" },
  { id: "spirit", label: "Check Spirit reservation budget & active aura toggles" },
  { id: "tablets", label: "Confirm Precursor Tablets & Tower overlaps on Atlas" },
  { id: "merchant", label: "Review Ange MerchantUI repricing & jackpot holds" },
];

export function CoPilotPage({
  status,
  onNotify,
}: {
  status: SupervisorStatus | null;
  onNotify?: (msg: string) => void;
}) {
  const [checked, setChecked] = useState<Record<string, boolean>>({});

  const snap = status?.snapshot;
  const sess = status?.session;

  const zoneKind = snap?.isMap
    ? "Endgame Map"
    : snap?.isMyHideoutArea
    ? "Hideout"
    : snap?.isTown
    ? "Town"
    : snap?.inGame
    ? "Campaign / Zone"
    : "Offline";

  const toggleItem = (id: string) => {
    setChecked((prev) => ({ ...prev, [id]: !prev[id] }));
  };

  const resetChecklist = () => {
    setChecked({});
    onNotify?.("Co-Pilot checklist reset.");
  };

  const completedCount = DEFAULT_CHECKLIST.filter((c) => checked[c.id]).length;

  return (
    <div className="space-y-5">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h1 className="font-[family-name:var(--font-display)] text-[1.375rem] font-semibold tracking-[0.02em] text-[var(--text-primary)]">
            Co-Pilot &amp; Gameplay HUD
          </h1>
          <p className="text-xs text-[var(--text-muted)]">
            Live boss &amp; combat telemetry, Atlas progression goals &amp; quick companion links
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <Badge tone={snap?.inGame ? "ok" : "ghost"}>{zoneKind}</Badge>
          {snap?.atlasPhase && <Badge tone="gold">{snap.atlasPhase}</Badge>}
        </div>
      </div>

      {/* Live Boss & Combat Telemetry */}
      <Card>
        <CardHeader
          title={
            <span className="flex items-center gap-2">
              <Swords className="h-4 w-4 text-[var(--accent-crimson)]" />
              Live Boss &amp; Combat Telemetry
            </span>
          }
          right={
            <Badge tone={(snap?.nearbyHostiles ?? 0) > 0 ? "warn" : "ok"}>
              {snap?.nearbyHostiles ?? 0} Nearby Hostiles
            </Badge>
          }
        />

        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-5">
          <StatusTile
            label="General Avg DPS"
            value={sess ? `${fmtCompact(sess.generalAverageDps)}/s` : "-"}
            tone={sess && sess.generalAverageDps > 0 ? "ok" : "neutral"}
          />
          <StatusTile
            label="Boss-Only Avg DPS"
            value={sess ? `${fmtCompact(sess.bossAverageDps)}/s` : "-"}
            tone={sess && sess.bossAverageDps > 0 ? "warn" : "neutral"}
          />
          <StatusTile
            label="Combat / Boss Time"
            value={
              sess
                ? `${fmtDuration(sess.generalCombatSeconds)} / ${fmtDuration(
                    sess.bossCombatSeconds
                  )}`
                : "-"
            }
          />
          <StatusTile
            label="Nearby Hostiles"
            value={snap?.nearbyHostiles ?? 0}
            tone={(snap?.nearbyHostiles ?? 0) > 5 ? "err" : (snap?.nearbyHostiles ?? 0) > 0 ? "warn" : "ok"}
          />
          <StatusTile
            label="Area / Phase"
            value={snap?.areaName || "Not In Game"}
            tone={snap?.inGame ? "ok" : "neutral"}
          />
        </div>
      </Card>

      {/* Interactive Atlas Strategy Goals + Checklist */}
      <div className="grid grid-cols-1 gap-4 lg:grid-cols-12">
        <Card className="lg:col-span-6">
          <CardHeader
            title={
              <span className="flex items-center gap-2">
                <Compass className="h-4 w-4 text-[var(--accent-gold)]" />
                Atlas Strategy &amp; Endgame Quests
              </span>
            }
            right={
              snap?.targetTierRange ? (
                <Badge tone="gold">Tier {snap.targetTierRange}</Badge>
              ) : null
            }
          />

          <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
            <StatusTile label="Atlas Phase" value={snap?.atlasPhase || "-"} />
            <StatusTile label="Target Tier Range" value={snap?.targetTierRange || "-"} />
          </div>

          <div className="mt-3 rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] p-3">
            <span className="mb-1 block text-[0.68rem] font-semibold uppercase tracking-wider text-[var(--text-muted)]">
              Current Atlas Goal
            </span>
            <p className="text-sm font-medium text-[var(--text-primary)]">
              {snap?.currentAtlasGoal || "No active Atlas goal reported yet."}
            </p>
          </div>

          <div className="mt-3">
            <span className="mb-2 block text-[0.68rem] font-semibold uppercase tracking-wider text-[var(--text-muted)]">
              Active Endgame Quests
            </span>
            {snap?.activeEndgameQuests && snap.activeEndgameQuests.length > 0 ? (
              <div className="flex flex-wrap gap-2">
                {snap.activeEndgameQuests.map((quest) => (
                  <Badge key={quest} tone="arcane">
                    {quest}
                  </Badge>
                ))}
              </div>
            ) : (
              <p className="text-xs text-[var(--text-muted)]">
                No active endgame quests reported in snapshot.
              </p>
            )}
          </div>
        </Card>

        <Card className="lg:col-span-6">
          <CardHeader
            title={
              <span className="flex items-center gap-2">
                <Gamepad2 className="h-4 w-4 text-[var(--accent-emerald)]" />
                Pre-Run Gameplay Checklist
              </span>
            }
            right={
              <div className="flex items-center gap-2">
                <Badge tone={completedCount === DEFAULT_CHECKLIST.length ? "ok" : "ghost"}>
                  {completedCount}/{DEFAULT_CHECKLIST.length}
                </Badge>
                <Button size="sm" tone="ghost" onClick={resetChecklist}>
                  <RotateCcw className="h-3.5 w-3.5" />
                  Reset
                </Button>
              </div>
            }
          />

          <div className="space-y-2">
            {DEFAULT_CHECKLIST.map((item) => {
              const isDone = Boolean(checked[item.id]);
              return (
                <button
                  key={item.id}
                  type="button"
                  onClick={() => toggleItem(item.id)}
                  className="flex w-full cursor-pointer items-center gap-3 rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] px-3 py-2.5 text-left transition-colors hover:bg-[var(--bg-elevated)]"
                >
                  {isDone ? (
                    <CheckSquare className="h-4 w-4 shrink-0 text-[var(--accent-emerald)]" />
                  ) : (
                    <Square className="h-4 w-4 shrink-0 text-[var(--text-muted)]" />
                  )}
                  <span
                    className={`text-xs ${
                      isDone ? "line-through text-[var(--text-muted)]" : "text-[var(--text-primary)]"
                    }`}
                  >
                    {item.label}
                  </span>
                </button>
              );
            })}
          </div>
        </Card>
      </div>

      {/* Quick External PoE2 Companion Links */}
      <Card>
        <CardHeader
          title="Quick PoE2 Companion Links"
          subtitle={<span className="text-xs text-[var(--text-muted)]">Opens in new tab</span>}
        />
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
          {COMPANION_LINKS.map((link) => (
            <a
              key={link.url}
              href={link.url}
              target="_blank"
              rel="noreferrer"
              className="group flex flex-col justify-between rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] p-3.5 transition-colors hover:border-[var(--border-focus)] hover:bg-[var(--bg-elevated)]"
            >
              <div className="flex items-center justify-between gap-2">
                <span className="text-sm font-semibold text-[var(--text-primary)] group-hover:text-[var(--accent-gold)]">
                  {link.name}
                </span>
                <ExternalLink className="h-3.5 w-3.5 text-[var(--text-muted)] group-hover:text-[var(--accent-gold)]" />
              </div>
              <p className="mt-1.5 text-xs text-[var(--text-muted)]">{link.desc}</p>
            </a>
          ))}
        </div>
      </Card>
    </div>
  );
}

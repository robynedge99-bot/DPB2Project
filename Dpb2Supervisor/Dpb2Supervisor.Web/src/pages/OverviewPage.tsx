import {
  Activity,
  AlertTriangle,
  ArrowRight,
  Brain,
  CalendarClock,
  Cpu,
  FileText,
  Flame,
  ShieldAlert,
  TrendingUp,
} from "lucide-react";
import { Badge, Button, Card, CardHeader, StatusTile } from "@/components/ui";
import { fmtCompact, fmtDuration, fmtUkTime } from "@/lib/format";
import type {
  LearnerStats,
  PageId,
  ScheduleStatus,
  SupervisorIncident,
  SupervisorStatus,
} from "@/types/supervisor";

interface OverviewPageProps {
  status: SupervisorStatus | null;
  schedule: ScheduleStatus | null;
  incidents: SupervisorIncident[];
  learner: LearnerStats | null;
  logs: string[];
  onNavigate: (page: PageId) => void;
}

function pct(cur?: number | null, max?: number | null): number {
  if (!cur || !max || max <= 0) return 0;
  return Math.max(0, Math.min(100, (cur / max) * 100));
}

function getLogLineClass(line: string): string {
  const upper = line.toUpperCase();
  if (upper.includes("FATAL") || upper.includes("ERROR") || upper.includes("[ERR]")) {
    return "text-[var(--accent-crimson)]";
  }
  if (upper.includes("WARN") || upper.includes("[WRN]")) {
    return "text-[var(--accent-amber)]";
  }
  if (upper.includes("DEBUG") || upper.includes("[DBG]")) {
    return "text-[var(--text-muted)]";
  }
  return "text-[var(--text-secondary)]";
}

function VitalBar({
  label,
  current,
  max,
  colorVar,
  softVar,
}: {
  label: string;
  current?: number | null;
  max?: number | null;
  colorVar: string;
  softVar: string;
}) {
  const percent = pct(current, max);
  return (
    <div className="rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] p-3">
      <div className="mb-1.5 flex items-center justify-between text-xs">
        <span className="font-semibold uppercase tracking-wider text-[var(--text-muted)]">
          {label}
        </span>
        <span className="font-mono font-semibold tabular-nums text-[var(--text-primary)]">
          {fmtCompact(current)} / {fmtCompact(max)}{" "}
          <span className="text-[var(--text-muted)]">({percent.toFixed(0)}%)</span>
        </span>
      </div>
      <div
        className="h-2 w-full overflow-hidden rounded-full"
        style={{ backgroundColor: softVar }}
      >
        <div
          className="h-full rounded-full transition-[width] duration-200"
          style={{
            width: `${percent}%`,
            backgroundColor: colorVar,
          }}
        />
      </div>
    </div>
  );
}

export function OverviewPage({
  status,
  schedule,
  incidents,
  learner,
  logs,
  onNavigate,
}: OverviewPageProps) {
  const snap = status?.snapshot ?? null;
  const session = status?.session ?? null;

  const majorCount = incidents.filter((i) => i.category === "MajorIssue").length;
  const autoCount = incidents.filter((i) => i.category === "AutoHandled").length;

  const autoHealLabel = status?.loopBreakerTripped
    ? "Loop Breaker"
    : status?.autoHealingPaused
    ? "Paused"
    : "Armed";
  const autoHealTone = status?.loopBreakerTripped
    ? "err"
    : status?.autoHealingPaused
    ? "warn"
    : "ok";

  const crashDeathTotal =
    (status?.recentCrashCount ?? 0) + (status?.recentDeathCount ?? 0);

  const last5Logs = logs.slice(-5);

  return (
    <div className="space-y-4">
      {/* Process & Hook Status */}
      <Card>
        <CardHeader
          title={
            <span className="flex items-center gap-2">
              <Cpu className="h-4 w-4 text-[var(--accent-gold)]" />
              Process &amp; Hook Status
            </span>
          }
          right={
            <div className="flex flex-wrap items-center gap-1.5">
              <Badge tone={snap?.isTown ? "gold" : "ghost"}>
                Town: {snap?.isTown ? "Yes" : "No"}
              </Badge>
              <Badge tone={snap?.isMyHideoutArea ? "arcane" : "ghost"}>
                Hideout: {snap?.isMyHideoutArea ? "Yes" : "No"}
              </Badge>
              <Badge tone={snap?.isMap ? "ok" : "ghost"}>
                Map: {snap?.isMap ? "Yes" : "No"}
              </Badge>
              <Badge tone={(snap?.nearbyHostiles ?? 0) > 0 ? "warn" : "ghost"}>
                <Flame className="h-3 w-3" />
                Hostiles: {snap?.nearbyHostiles ?? 0}
              </Badge>
            </div>
          }
        />

        <div className="grid grid-cols-2 gap-3 md:grid-cols-3 xl:grid-cols-6">
          <StatusTile
            label="PathOfExile.exe"
            value={status?.poeRunning ? "Running" : "Stopped"}
            tone={status?.poeRunning ? "ok" : "err"}
          />
          <StatusTile
            label="DreamPoeBot.exe"
            value={status?.dpbRunning ? "Running" : "Stopped"}
            tone={status?.dpbRunning ? "ok" : "err"}
          />
          <StatusTile
            label="PoB Redux"
            value={status?.pobReduxRunning ? "Online" : "Offline"}
            tone={status?.pobReduxRunning ? "ok" : "neutral"}
          />
          <StatusTile
            label="MarketApp"
            value={status?.marketAppRunning ? "Online" : "Offline"}
            tone={status?.marketAppRunning ? "ok" : "neutral"}
          />
          <StatusTile
            label="ProcessHook"
            value={snap?.processHookEnabled ? "Enabled" : "Disabled"}
            tone={
              snap?.processHookEnabled
                ? "ok"
                : status?.dpbRunning
                ? "warn"
                : "neutral"
            }
          />
          <StatusTile
            label="Bot Running"
            value={snap?.botRunning ? "Active" : "Idle"}
            tone={snap?.botRunning ? "ok" : "neutral"}
          />
          <StatusTile
            label="Auto-Healing"
            value={autoHealLabel}
            tone={autoHealTone}
          />
          <StatusTile
            label="Crashes / Deaths (10m)"
            value={`${status?.recentCrashCount ?? 0} / ${status?.recentDeathCount ?? 0}`}
            tone={crashDeathTotal > 0 ? "err" : "ok"}
          />
        </div>
      </Card>

      {/* Live Game Telemetry */}
      <Card>
        <CardHeader
          title={
            <span className="flex items-center gap-2">
              <Activity className="h-4 w-4 text-[var(--accent-spirit)]" />
              Live Game Telemetry
            </span>
          }
          subtitle={
            snap ? (
              <Badge tone={snap.inGame ? "ok" : "warn"}>
                {snap.inGame ? `Lvl ${snap.level} In-Game` : "Not In-Game"}
              </Badge>
            ) : (
              <Badge tone="ghost">Awaiting Snapshot</Badge>
            )
          }
        />

        <div className="mb-4 grid grid-cols-1 gap-3 md:grid-cols-3">
          <VitalBar
            label="Health"
            current={snap?.health}
            max={snap?.maxHealth}
            colorVar="var(--accent-crimson)"
            softVar="var(--accent-crimson-soft)"
          />
          <VitalBar
            label="Energy Shield"
            current={snap?.energyShield}
            max={snap?.energyShieldMax}
            colorVar="var(--accent-spirit)"
            softVar="var(--accent-spirit-soft)"
          />
          <VitalBar
            label="Mana"
            current={snap?.mana}
            max={snap?.maxMana}
            colorVar="var(--accent-arcane)"
            softVar="var(--accent-arcane-soft)"
          />
        </div>

        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-3">
          <StatusTile label="Active Bot" value={snap?.activeBot || "-"} />
          <StatusTile label="Area" value={snap?.areaName || "-"} />
          <StatusTile label="Position" value={snap?.position || "-"} />
          <StatusTile
            label="Is Dead"
            value={snap ? (snap.isDead ? "Yes" : "No") : "-"}
            tone={snap ? (snap.isDead ? "err" : "ok") : "neutral"}
          />
          <StatusTile
            label="Open UIs"
            value={
              snap?.openUIs && snap.openUIs.length > 0
                ? snap.openUIs.join(", ")
                : "None"
            }
          />
          <StatusTile
            label="Cursor Item"
            value={snap?.cursorItem && snap.cursorItem !== "None" ? snap.cursorItem : "Empty"}
            tone={snap?.cursorItem && snap.cursorItem !== "None" ? "warn" : "neutral"}
          />
          <StatusTile
            label="Atlas Phase / Tier"
            value={
              snap?.atlasPhase
                ? `${snap.atlasPhase}${
                    snap.targetTierRange ? ` (${snap.targetTierRange})` : ""
                  }`
                : "-"
            }
          />
          <StatusTile
            label="Current Atlas Goal"
            value={snap?.currentAtlasGoal || "-"}
          />
          <StatusTile
            label="Endgame Quests"
            value={
              snap?.activeEndgameQuests && snap.activeEndgameQuests.length > 0
                ? snap.activeEndgameQuests.join(", ")
                : "None"
            }
          />
          {(snap?.monstersRemaining != null && snap.monstersRemaining >= 0) && (
            <StatusTile
              label="Monsters Remaining"
              value={snap.monstersRemaining}
              tone={snap.monstersRemaining > 0 ? "warn" : "ok"}
            />
          )}
          {snap?.deliriumActive && (
            <StatusTile
              label="Delirium"
              value={snap.deliriumBossRushActive ? "Boss Rush" : "Active"}
              tone="warn"
            />
          )}
          {(snap?.mapPoiSummary && snap.mapPoiSummary !== "None") && (
            <StatusTile label="Map POIs" value={snap.mapPoiSummary} />
          )}
          {(snap?.coreAtlasPointsAllocated != null && snap.coreAtlasPointsAllocated > 0) && (
            <StatusTile
              label="Core Atlas Points"
              value={`${snap.coreAtlasPointsAllocated} / 75`}
              tone="ok"
            />
          )}
        </div>
      </Card>

      {/* 4 Clickable Quick Overview Cards */}
      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
        <button
          type="button"
          onClick={() => onNavigate("schedule")}
          className="group cursor-pointer rounded-xl border border-[var(--border-subtle)] bg-[var(--bg-surface)] p-4 text-left transition-colors duration-150 hover:border-[var(--border-focus)] hover:bg-[var(--bg-elevated)]"
        >
          <div className="mb-2 flex items-center justify-between">
            <span className="flex items-center gap-2 text-xs font-semibold uppercase tracking-wider text-[var(--text-muted)]">
              <CalendarClock className="h-4 w-4 text-[var(--accent-gold)]" />
              Schedule
            </span>
            <ArrowRight className="h-3.5 w-3.5 text-[var(--text-muted)] transition-transform duration-150 group-hover:translate-x-0.5 group-hover:text-[var(--accent-gold)]" />
          </div>
          <div className="mb-1 flex items-center gap-2">
            <span className="font-mono text-lg font-semibold text-[var(--text-primary)]">
              {schedule?.state ?? "-"}
            </span>
            {schedule?.mode && (
              <Badge tone={schedule.mode === "Auto" ? "ghost" : "gold"}>
                {schedule.mode}
              </Badge>
            )}
          </div>
          <p className="text-xs text-[var(--text-secondary)]">
            Next:{" "}
            <span className="font-mono tabular-nums">
              {schedule?.nextTransitionUk
                ? `${fmtUkTime(schedule.nextTransitionUk)} (${schedule.nextState ?? "-"})`
                : "-"}
            </span>
          </p>
        </button>

        <button
          type="button"
          onClick={() => onNavigate("performance")}
          className="group cursor-pointer rounded-xl border border-[var(--border-subtle)] bg-[var(--bg-surface)] p-4 text-left transition-colors duration-150 hover:border-[var(--border-focus)] hover:bg-[var(--bg-elevated)]"
        >
          <div className="mb-2 flex items-center justify-between">
            <span className="flex items-center gap-2 text-xs font-semibold uppercase tracking-wider text-[var(--text-muted)]">
              <TrendingUp className="h-4 w-4 text-[var(--accent-emerald)]" />
              Performance
            </span>
            <ArrowRight className="h-3.5 w-3.5 text-[var(--text-muted)] transition-transform duration-150 group-hover:translate-x-0.5 group-hover:text-[var(--accent-gold)]" />
          </div>
          <div className="mb-1 font-mono text-lg font-semibold tabular-nums text-[var(--accent-gold)]">
            {(session?.combinedProfitPerHour ?? 0).toFixed(1)} Ex/hr
          </div>
          <p className="font-mono text-xs tabular-nums text-[var(--text-secondary)]">
            {fmtCompact(session?.xpPerHour)} XP/hr ·{" "}
            {(session?.zonesPerHour ?? 0).toFixed(1)} zones/hr ·{" "}
            {fmtDuration(session?.elapsedSeconds)}
          </p>
        </button>

        <button
          type="button"
          onClick={() => onNavigate("incidents")}
          className="group cursor-pointer rounded-xl border border-[var(--border-subtle)] bg-[var(--bg-surface)] p-4 text-left transition-colors duration-150 hover:border-[var(--border-focus)] hover:bg-[var(--bg-elevated)]"
        >
          <div className="mb-2 flex items-center justify-between">
            <span className="flex items-center gap-2 text-xs font-semibold uppercase tracking-wider text-[var(--text-muted)]">
              {majorCount > 0 ? (
                <ShieldAlert className="h-4 w-4 text-[var(--accent-crimson)]" />
              ) : (
                <AlertTriangle className="h-4 w-4 text-[var(--accent-amber)]" />
              )}
              Incidents
            </span>
            <ArrowRight className="h-3.5 w-3.5 text-[var(--text-muted)] transition-transform duration-150 group-hover:translate-x-0.5 group-hover:text-[var(--accent-gold)]" />
          </div>
          <div className="mb-1 font-mono text-lg font-semibold tabular-nums text-[var(--text-primary)]">
            {incidents.length} Total
          </div>
          <p className="text-xs text-[var(--text-secondary)]">
            <span className="font-mono text-[var(--accent-crimson)]">
              {majorCount} Major
            </span>{" "}
            ·{" "}
            <span className="font-mono text-[var(--accent-emerald)]">
              {autoCount} Auto-Handled
            </span>
          </p>
        </button>

        <button
          type="button"
          onClick={() => onNavigate("learning")}
          className="group cursor-pointer rounded-xl border border-[var(--border-subtle)] bg-[var(--bg-surface)] p-4 text-left transition-colors duration-150 hover:border-[var(--border-focus)] hover:bg-[var(--bg-elevated)]"
        >
          <div className="mb-2 flex items-center justify-between">
            <span className="flex items-center gap-2 text-xs font-semibold uppercase tracking-wider text-[var(--text-muted)]">
              <Brain className="h-4 w-4 text-[var(--accent-arcane)]" />
              Learning
            </span>
            <ArrowRight className="h-3.5 w-3.5 text-[var(--text-muted)] transition-transform duration-150 group-hover:translate-x-0.5 group-hover:text-[var(--accent-gold)]" />
          </div>
          <div className="mb-1 font-mono text-lg font-semibold tabular-nums text-[var(--text-primary)]">
            {learner?.available ? "Active" : "Offline"}
          </div>
          <p className="font-mono text-xs tabular-nums text-[var(--text-secondary)]">
            {learner?.waystone?.atlasBaselineSamples ?? 0} Atlas ·{" "}
            {learner?.market?.listedItemsTracked ?? 0} Listed ·{" "}
            {learner?.waystone?.blacklistedStatsCount ?? 0} Blocked
          </p>
        </button>
      </div>

      {/* Latest Log Preview */}
      <Card>
        <CardHeader
          title={
            <span className="flex items-center gap-2">
              <FileText className="h-4 w-4 text-[var(--text-secondary)]" />
              Latest Log Preview
            </span>
          }
          right={
            <Button size="sm" tone="ghost" onClick={() => onNavigate("logs")}>
              Open Logs
              <ArrowRight className="h-3.5 w-3.5" />
            </Button>
          }
        />

        <div className="space-y-1 rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] p-3 font-mono text-[0.775rem] leading-relaxed tabular-nums">
          {last5Logs.length === 0 ? (
            <div className="text-[var(--text-muted)]">No log lines received yet.</div>
          ) : (
            last5Logs.map((line, idx) => (
              <div key={idx} className={`truncate ${getLogLineClass(line)}`} title={line}>
                {line}
              </div>
            ))
          )}
        </div>
      </Card>
    </div>
  );
}

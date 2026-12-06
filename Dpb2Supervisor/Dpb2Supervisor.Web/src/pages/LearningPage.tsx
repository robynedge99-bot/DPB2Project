import { Brain, RefreshCw, ShieldAlert, Sparkles, TrendingUp } from "lucide-react";
import { Badge, Button, Card, CardHeader, StatusTile } from "@/components/ui";
import type { LearnerStats } from "@/types/supervisor";

export function LearningPage({
  learner,
  onRefresh,
}: {
  learner: LearnerStats | null;
  onRefresh: () => void;
}) {
  const available = Boolean(learner?.available);
  const minAtlas = learner?.thresholds?.minAtlasSamples ?? 25;
  const minWaystone = learner?.thresholds?.minWaystoneSamples ?? 20;

  const atlasSamples = learner?.waystone?.atlasBaselineSamples ?? 0;
  const sixModSamples = learner?.waystone?.sixModSampleCount ?? 0;
  const deathEwma = learner?.waystone?.sixModDeathEwma ?? 0;
  const blacklistedMods = learner?.waystone?.blacklistedMapStats ?? [];
  const blacklistedCount = learner?.waystone?.blacklistedStatsCount ?? blacklistedMods.length;

  const isArmed = available && atlasSamples >= minAtlas && sixModSamples >= minWaystone;
  const statusTone = !available ? "err" : isArmed ? "ok" : "warn";
  const statusLabel = !available ? "Offline" : isArmed ? "Armed" : "Warming Up";

  const atlasPct = Math.min(100, Math.round((atlasSamples / Math.max(1, minAtlas)) * 100));
  const sixModPct = Math.min(100, Math.round((sixModSamples / Math.max(1, minWaystone)) * 100));

  const multipliers = [
    { key: "Boss", value: learner?.waystone?.atlasMultipliers?.boss ?? 1.0, color: "bg-[var(--accent-crimson)]" },
    { key: "Irradiated", value: learner?.waystone?.atlasMultipliers?.irradiated ?? 1.0, color: "bg-[var(--accent-amber)]" },
    { key: "Corrupted", value: learner?.waystone?.atlasMultipliers?.corrupted ?? 1.0, color: "bg-[var(--accent-arcane)]" },
    { key: "League", value: learner?.waystone?.atlasMultipliers?.league ?? 1.0, color: "bg-[var(--accent-gold)]" },
  ];

  const maxMult = Math.max(2.0, ...multipliers.map((m) => m.value));

  return (
    <div className="space-y-5">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h1 className="font-[family-name:var(--font-display)] text-[1.375rem] font-semibold tracking-[0.02em] text-[var(--text-primary)]">
            Autonomous Learning
          </h1>
          <p className="text-xs text-[var(--text-muted)]">
            Online Atlas EV calibration, 6-mod waystone risk EWMA &amp; market price learner
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <Badge tone={statusTone}>
            <span
              className={`h-1.5 w-1.5 rounded-full ${
                statusTone === "ok"
                  ? "bg-[var(--accent-emerald)]"
                  : statusTone === "warn"
                  ? "bg-[var(--accent-amber)]"
                  : "bg-[var(--accent-crimson)]"
              }`}
            />
            {statusLabel}
          </Badge>
          <Button size="sm" tone="ghost" onClick={onRefresh}>
            <RefreshCw className="h-3.5 w-3.5" />
            Refresh Now
          </Button>
        </div>
      </div>

      {/* 4-Column KPI Grid */}
      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
        {/* KPI 1: Atlas EV Warmup */}
        <Card className="p-4">
          <div className="flex items-center justify-between">
            <span className="text-[0.7rem] font-semibold uppercase tracking-wider text-[var(--text-muted)]">
              Atlas EV Warmup
            </span>
            <Badge tone={atlasSamples >= minAtlas ? "ok" : "warn"}>{atlasPct}%</Badge>
          </div>
          <div className="mt-2 font-mono text-[1.35rem] font-semibold tabular-nums text-[var(--text-primary)]">
            {atlasSamples} <span className="text-xs text-[var(--text-muted)]">/ {minAtlas}</span>
          </div>
          <div className="mt-3 h-2 w-full overflow-hidden rounded-full bg-white/[0.06]">
            <div
              className="h-full rounded-full bg-[var(--accent-gold)] transition-[width] duration-300"
              style={{ width: `${atlasPct}%` }}
            />
          </div>
          <p className="mt-2 text-[0.72rem] text-[var(--text-muted)]">
            Baseline node samples collected
          </p>
        </Card>

        {/* KPI 2: 6-Mod Waystone Risk */}
        <Card className="p-4">
          <div className="flex items-center justify-between">
            <span className="text-[0.7rem] font-semibold uppercase tracking-wider text-[var(--text-muted)]">
              6-Mod Waystone Risk
            </span>
            <Badge tone={deathEwma > 0.35 ? "err" : deathEwma > 0.15 ? "warn" : "ok"}>
              EWMA {deathEwma.toFixed(2)}
            </Badge>
          </div>
          <div className="mt-2 font-mono text-[1.35rem] font-semibold tabular-nums text-[var(--text-primary)]">
            {sixModSamples} <span className="text-xs text-[var(--text-muted)]">/ {minWaystone}</span>
          </div>
          <div className="mt-3 h-2 w-full overflow-hidden rounded-full bg-white/[0.06]">
            <div
              className={`h-full rounded-full transition-[width] duration-300 ${
                deathEwma > 0.35 ? "bg-[var(--accent-crimson)]" : "bg-[var(--accent-emerald)]"
              }`}
              style={{ width: `${sixModPct}%` }}
            />
          </div>
          <p className="mt-2 text-[0.72rem] text-[var(--text-muted)]">
            Death EWMA across 6-mod maps
          </p>
        </Card>

        {/* KPI 3: Auto-Blacklisted Mods */}
        <Card className="p-4">
          <div className="flex items-center justify-between">
            <span className="text-[0.7rem] font-semibold uppercase tracking-wider text-[var(--text-muted)]">
              Auto-Blacklisted Mods
            </span>
            <ShieldAlert className="h-4 w-4 text-[var(--accent-crimson)]" />
          </div>
          <div className="mt-2 font-mono text-[1.35rem] font-semibold tabular-nums text-[var(--text-primary)]">
            {blacklistedCount}
          </div>
          <p className="mt-3 text-xs leading-relaxed text-[var(--text-muted)]">
            Modifiers automatically skipped by waystone rolling due to elevated death EWMA.
          </p>
        </Card>

        {/* KPI 4: Market Learning Summary */}
        <Card className="p-4">
          <div className="flex items-center justify-between">
            <span className="text-[0.7rem] font-semibold uppercase tracking-wider text-[var(--text-muted)]">
              Market Learning
            </span>
            <Sparkles className="h-4 w-4 text-[var(--accent-spirit)]" />
          </div>
          <div className="mt-2 grid grid-cols-2 gap-2">
            <StatusTile
              label="Listed"
              value={learner?.market?.listedItemsTracked ?? 0}
              className="px-2.5 py-2"
            />
            <StatusTile
              label="Undercut"
              value={learner?.market?.undercutCategories ?? 0}
              className="px-2.5 py-2"
            />
            <StatusTile
              label="Buckets"
              value={learner?.market?.rareCalibrationBuckets ?? 0}
              className="px-2.5 py-2"
            />
            <StatusTile
              label="Faustus"
              value={learner?.market?.faustusPairs ?? 0}
              className="px-2.5 py-2"
            />
          </div>
        </Card>
      </div>

      {/* Atlas Node EV Multipliers + Blacklisted Mods */}
      <div className="grid grid-cols-1 gap-4 lg:grid-cols-12">
        <Card className="lg:col-span-6">
          <CardHeader
            title={
              <span className="flex items-center gap-2">
                <TrendingUp className="h-4 w-4 text-[var(--accent-gold)]" />
                Atlas Node EV Multipliers
              </span>
            }
            subtitle={<span className="text-xs text-[var(--text-muted)]">Relative to 1.00x baseline</span>}
          />

          <div className="space-y-4">
            {multipliers.map((item) => {
              const pct = Math.min(100, Math.max(4, Math.round((item.value / maxMult) * 100)));
              return (
                <div key={item.key} className="space-y-1.5">
                  <div className="flex items-center justify-between text-xs">
                    <span className="font-medium text-[var(--text-primary)]">{item.key}</span>
                    <span className="font-mono font-semibold tabular-nums text-[var(--accent-gold)]">
                      {item.value.toFixed(2)}x
                    </span>
                  </div>
                  <div className="h-2.5 w-full overflow-hidden rounded-full bg-white/[0.06]">
                    <div
                      className={`h-full rounded-full transition-[width] duration-300 ${item.color}`}
                      style={{ width: `${pct}%` }}
                    />
                  </div>
                </div>
              );
            })}
          </div>
        </Card>

        <Card className="lg:col-span-6">
          <CardHeader
            title={
              <span className="flex items-center gap-2">
                <Brain className="h-4 w-4 text-[var(--accent-crimson)]" />
                Auto-Blacklisted Map Mods
              </span>
            }
            right={<Badge tone={blacklistedMods.length > 0 ? "err" : "ghost"}>{blacklistedMods.length}</Badge>}
          />

          {blacklistedMods.length === 0 ? (
            <div className="rounded-lg border border-dashed border-[var(--border-muted)] bg-[var(--bg-tile)] px-4 py-8 text-center text-xs text-[var(--text-muted)]">
              {available
                ? "No map modifiers have been auto-blacklisted yet."
                : "Learner telemetry is offline; blacklisted modifier list unavailable."}
            </div>
          ) : (
            <div className="flex flex-wrap gap-2">
              {blacklistedMods.map((mod) => (
                <Badge key={mod} tone="err" className="font-mono text-[0.72rem]">
                  {mod}
                </Badge>
              ))}
            </div>
          )}
        </Card>
      </div>
    </div>
  );
}

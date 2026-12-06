import React, { useMemo, useState } from "react";
import {
  ArrowUpDown,
  Clock,
  Coins,
  Gem,
  RotateCcw,
  Swords,
  TrendingUp,
} from "lucide-react";
import { Badge, Button, Card, CardHeader } from "@/components/ui";
import { fmtCompact, fmtDuration, fmtUkTime } from "@/lib/format";
import type { LootDropInfo, SupervisorStatus } from "@/types/supervisor";

interface PerformancePageProps {
  status: SupervisorStatus | null;
  onResetSession: () => void | Promise<void>;
}

type SortKey = "timestampUtc" | "name" | "rarity" | "itemClass" | "stackCount" | "valueEx";

function rarityTone(rarity: string): "gold" | "warn" | "arcane" | "ok" | "ghost" {
  const r = rarity.toLowerCase();
  if (r.includes("unique")) return "gold";
  if (r.includes("rare")) return "warn";
  if (r.includes("currency")) return "arcane";
  if (r.includes("magic")) return "ok";
  return "ghost";
}

function KpiTile({
  label,
  value,
  sub,
  accentClass,
  children,
}: {
  label: string;
  value: string;
  sub?: string;
  accentClass?: string;
  children?: React.ReactNode;
}) {
  return (
    <div className="rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] p-3.5">
      <div className="mb-1 text-[0.68rem] font-semibold uppercase tracking-wider text-[var(--text-muted)]">
        {label}
      </div>
      <div
        className={`font-mono text-[1.35rem] font-bold leading-tight tabular-nums ${
          accentClass ?? "text-[var(--text-primary)]"
        }`}
      >
        {value}
      </div>
      {sub && (
        <div className="mt-1 font-mono text-xs tabular-nums text-[var(--text-secondary)]">
          {sub}
        </div>
      )}
      {children}
    </div>
  );
}

export function PerformancePage({
  status,
  onResetSession,
}: PerformancePageProps) {
  const session = status?.session ?? null;
  const drops = session?.recentDrops ?? [];

  const [sortKey, setSortKey] = useState<SortKey>("timestampUtc");
  const [sortAsc, setSortAsc] = useState(false);

  const sortedDrops = useMemo(() => {
    const copy = [...drops];
    copy.sort((a: LootDropInfo, b: LootDropInfo) => {
      let cmp = 0;
      if (sortKey === "valueEx" || sortKey === "stackCount") {
        cmp = (a[sortKey] ?? 0) - (b[sortKey] ?? 0);
      } else {
        cmp = String(a[sortKey] ?? "").localeCompare(String(b[sortKey] ?? ""));
      }
      return sortAsc ? cmp : -cmp;
    });
    return copy;
  }, [drops, sortKey, sortAsc]);

  const toggleSort = (key: SortKey) => {
    if (sortKey === key) setSortAsc((prev) => !prev);
    else {
      setSortKey(key);
      setSortAsc(key === "name" || key === "rarity" || key === "itemClass");
    }
  };

  const xpPct = Math.max(0, Math.min(100, session?.experiencePercent ?? 0));

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader
          title={
            <span className="flex items-center gap-2">
              <TrendingUp className="h-4 w-4 text-[var(--accent-gold)]" />
              Session Performance Telemetry
            </span>
          }
          subtitle={
            <Badge tone="gold" className="font-mono tabular-nums" >
              <Clock className="h-3 w-3" />
              <span id="session-timer">{fmtDuration(session?.elapsedSeconds)}</span>
            </Badge>
          }
          right={
            <Button size="sm" tone="ghost" onClick={onResetSession}>
              <RotateCcw className="h-3.5 w-3.5" />
              Reset Session
            </Button>
          }
        />

        {/* Balanced 4-Column KPI Grid (8 KPIs) */}
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 xl:grid-cols-4">
          <KpiTile
            label={`XP / hr (Lvl ${session?.level ?? "-"})`}
            value={fmtCompact(session?.xpPerHour)}
            sub={
              session?.estimatedSecondsToNextLevel != null
                ? `Next Lvl: ${fmtDuration(session.estimatedSecondsToNextLevel)}`
                : `${xpPct.toFixed(1)}% level progress`
            }
            accentClass="text-[var(--accent-spirit)]"
          >
            <div
              className="mt-2 h-1.5 w-full overflow-hidden rounded-full"
              style={{ backgroundColor: "var(--accent-spirit-soft)" }}
            >
              <div
                className="h-full rounded-full transition-[width] duration-200"
                style={{
                  width: `${xpPct}%`,
                  backgroundColor: "var(--accent-spirit)",
                }}
              />
            </div>
          </KpiTile>

          <KpiTile
            label="Combined Profit / hr"
            value={`${(session?.combinedProfitPerHour ?? 0).toFixed(1)} Ex/hr`}
            sub={`Total: ${(session?.combinedProfitEx ?? 0).toFixed(1)} Ex`}
            accentClass="text-[var(--accent-gold)]"
          />

          <KpiTile
            label="Farming Loot / hr"
            value={`${(session?.farmingProfitPerHour ?? 0).toFixed(1)} Ex/hr`}
            sub={`Total: ${(session?.farmingProfitEx ?? 0).toFixed(1)} Ex (${session?.lootedCount ?? 0} items)`}
            accentClass="text-[var(--accent-emerald)]"
          />

          <KpiTile
            label="Market Flipping / hr"
            value={`${(session?.marketProfitPerHour ?? 0).toFixed(1)} Ex/hr`}
            sub={`Total: ${(session?.marketProfitEx ?? 0).toFixed(1)} Ex (${session?.marketTradeCount ?? 0} trades)`}
            accentClass="text-[var(--accent-arcane)]"
          />

          <KpiTile
            label="Gold / hr"
            value={fmtCompact(session?.goldPerHour)}
            sub={`Gained: ${fmtCompact(session?.goldGained)} · Bag: ${fmtCompact(session?.currentGold)}`}
          />

          <KpiTile
            label="Zones / hr"
            value={(session?.zonesPerHour ?? 0).toFixed(1)}
            sub={`${session?.zonesVisited ?? 0} visited · Avg ${fmtDuration(session?.averageZoneSeconds)}`}
          />

          <KpiTile
            label="General Avg DPS"
            value={fmtCompact(session?.generalAverageDps)}
            sub={`Combat: ${fmtDuration(session?.generalCombatSeconds)}`}
          />

          <KpiTile
            label="Boss-Only Avg DPS"
            value={fmtCompact(session?.bossAverageDps)}
            sub={`Boss Combat: ${fmtDuration(session?.bossCombatSeconds)}`}
            accentClass="text-[var(--accent-crimson)]"
          />
        </div>
      </Card>

      {/* Recent Notable Drops */}
      <Card>
        <CardHeader
          title={
            <span className="flex items-center gap-2">
              <Gem className="h-4 w-4 text-[var(--accent-gold)]" />
              Notable Drops Log
            </span>
          }
          subtitle={
            <div className="flex items-center gap-2">
              <Badge tone="gold">
                <Coins className="h-3 w-3" />
                {session?.currencyLootedCount ?? 0} Currency
              </Badge>
              <Badge tone="warn">
                <Swords className="h-3 w-3" />
                {session?.uniqueLootedCount ?? 0} Uniques
              </Badge>
            </div>
          }
        />

        {drops.length > 0 && (
          <div className="mb-4 flex flex-wrap gap-2">
            {drops.slice(0, 8).map((d, idx) => (
              <Badge key={`pill-${idx}`} tone={rarityTone(d.rarity)}>
                {d.stackCount > 1 ? `${d.stackCount}× ` : ""}
                {d.name} ({d.valueEx.toFixed(1)} Ex)
              </Badge>
            ))}
          </div>
        )}

        <div className="overflow-x-auto">
          <table className="w-full border-collapse text-left text-sm">
            <thead>
              <tr className="border-b border-[var(--border-muted)] text-[0.7rem] font-semibold uppercase tracking-wider text-[var(--text-muted)]">
                {(
                  [
                    ["timestampUtc", "Time"],
                    ["name", "Item"],
                    ["rarity", "Rarity"],
                    ["itemClass", "Class"],
                    ["stackCount", "Stack"],
                    ["valueEx", "Value (Ex)"],
                  ] as Array<[SortKey, string]>
                ).map(([key, label]) => (
                  <th key={key} className="py-2 pr-3">
                    <button
                      type="button"
                      onClick={() => toggleSort(key)}
                      className="inline-flex cursor-pointer items-center gap-1 hover:text-[var(--text-primary)]"
                    >
                      {label}
                      <ArrowUpDown className="h-3 w-3 opacity-60" />
                    </button>
                  </th>
                ))}
              </tr>
            </thead>
            <tbody className="divide-y divide-[var(--border-muted)] text-xs">
              {sortedDrops.length === 0 ? (
                <tr>
                  <td colSpan={6} className="py-6 text-center text-[var(--text-muted)]">
                    No notable drops recorded in this session yet.
                  </td>
                </tr>
              ) : (
                sortedDrops.map((d, idx) => (
                  <tr key={`${d.timestampUtc}-${d.name}-${idx}`} className="hover:bg-[var(--bg-tile)]">
                    <td className="py-2 pr-3 font-mono tabular-nums text-[var(--text-muted)]">
                      {fmtUkTime(d.timestampUtc)}
                    </td>
                    <td className="py-2 pr-3 font-medium text-[var(--text-primary)]">
                      {d.name}
                    </td>
                    <td className="py-2 pr-3">
                      <Badge tone={rarityTone(d.rarity)}>{d.rarity}</Badge>
                    </td>
                    <td className="py-2 pr-3 text-[var(--text-secondary)]">
                      {d.itemClass}
                    </td>
                    <td className="py-2 pr-3 font-mono tabular-nums text-[var(--text-secondary)]">
                      {d.stackCount}
                    </td>
                    <td className="py-2 font-mono font-semibold tabular-nums text-[var(--accent-gold)]">
                      {d.valueEx.toFixed(1)}
                    </td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        </div>
      </Card>
    </div>
  );
}

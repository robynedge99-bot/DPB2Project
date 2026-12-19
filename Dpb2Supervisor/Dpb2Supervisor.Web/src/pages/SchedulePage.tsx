import { useMemo } from "react";
import { CalendarClock, Moon, Play, RefreshCw, Sparkles } from "lucide-react";
import { Badge, Button, Card, CardHeader, StatusTile } from "@/components/ui";
import { fmtMinutesShort, fmtUkTime } from "@/lib/format";
import type { ScheduleStatus, ScheduleWindow } from "@/types/supervisor";

interface SchedulePageProps {
  schedule: ScheduleStatus | null;
  onSetOverride: (mode: string) => void | Promise<void>;
  onReroll: () => void | Promise<void>;
}

const DAY_MS = 24 * 60 * 60 * 1000;

function getUkMinutesSinceMidnight(iso?: string | null): number | null {
  if (!iso) return null;
  const d = new Date(iso);
  if (isNaN(d.getTime())) return null;
  const ukStr = d.toLocaleTimeString("en-GB", {
    timeZone: "Europe/London",
    hour12: false,
    hour: "2-digit",
    minute: "2-digit",
  });
  const [h, m] = ukStr.split(":").map(Number);
  if (isNaN(h) || isNaN(m)) return null;
  return h * 60 + m;
}

function getWindowStatus(
  w: ScheduleWindow,
  nowMs: number
): "Active" | "Completed" | "Upcoming" {
  const start = new Date(w.startUk).getTime();
  const end = new Date(w.endUk).getTime();
  if (isNaN(start) || isNaN(end)) return "Upcoming";
  if (nowMs >= start && nowMs < end) return "Active";
  if (nowMs >= end) return "Completed";
  return "Upcoming";
}

export function SchedulePage({
  schedule,
  onSetOverride,
  onReroll,
}: SchedulePageProps) {
  const windows = schedule?.todayWindows ?? [];
  const nowMs = schedule?.ukNow ? new Date(schedule.ukNow).getTime() : Date.now();

  const { totalPlayMs, totalBreakMs } = useMemo(() => {
    let play = 0;
    let brk = 0;
    for (const w of windows) {
      const dur = Math.max(
        0,
        new Date(w.endUk).getTime() - new Date(w.startUk).getTime()
      );
      if (w.kind === "Playing") play += dur;
      else brk += dur;
    }
    return { totalPlayMs: play, totalBreakMs: brk };
  }, [windows]);

  const nowMinutes = getUkMinutesSinceMidnight(schedule?.ukNow);
  const nowPct = nowMinutes != null ? Math.max(0, Math.min(100, (nowMinutes / 1440) * 100)) : null;

  const stateTone =
    schedule?.state === "Playing"
      ? "ok"
      : schedule?.state === "Break"
      ? "warn"
      : "arcane";

  const modeTone =
    schedule?.mode === "ForcePlay"
      ? "gold"
      : schedule?.mode === "ForceSleep"
      ? "warn"
      : "ghost";

  // Anchor timeline to Europe/London (UK) midnight of the first window or ukNow
  const dayStartMs = useMemo(() => {
    const refIso = windows[0]?.startUk || schedule?.ukNow;
    if (!refIso) return null;
    const d = new Date(refIso);
    if (isNaN(d.getTime())) return null;
    const parts = new Intl.DateTimeFormat("en-GB", {
      timeZone: "Europe/London",
      hour12: false,
      hour: "2-digit",
      minute: "2-digit",
      second: "2-digit",
    }).formatToParts(d);
    const h = Number(parts.find((p) => p.type === "hour")?.value ?? 0) % 24;
    const m = Number(parts.find((p) => p.type === "minute")?.value ?? 0);
    const s = Number(parts.find((p) => p.type === "second")?.value ?? 0);
    return d.getTime() - ((h * 3600 + m * 60 + s) * 1000 + d.getMilliseconds());
  }, [windows, schedule?.ukNow]);

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader
          title={
            <span className="flex items-center gap-2">
              <CalendarClock className="h-4 w-4 text-[var(--accent-gold)]" />
              Autonomous Play &amp; Sleep Schedule
            </span>
          }
          subtitle={
            <div className="flex items-center gap-2">
              <Badge tone={stateTone}>{schedule?.state ?? "Unknown"}</Badge>
              <Badge tone={modeTone}>{schedule?.mode ?? "Auto"}</Badge>
            </div>
          }
          right={
            <div className="flex flex-wrap items-center gap-2">
              <Button
                size="sm"
                tone={schedule?.mode === "Auto" ? "primary" : "ghost"}
                onClick={() => onSetOverride("Auto")}
              >
                <Sparkles className="h-3.5 w-3.5" />
                Auto
              </Button>
              <Button
                size="sm"
                tone={schedule?.mode === "ForcePlay" ? "emerald" : "ghost"}
                onClick={() => onSetOverride("ForcePlay")}
              >
                <Play className="h-3.5 w-3.5" />
                Force Play
              </Button>
              <Button
                size="sm"
                tone={schedule?.mode === "ForceSleep" ? "amber" : "ghost"}
                onClick={() => onSetOverride("ForceSleep")}
              >
                <Moon className="h-3.5 w-3.5" />
                Force Sleep
              </Button>
              <Button size="sm" tone="gold" onClick={onReroll}>
                <RefreshCw className="h-3.5 w-3.5" />
                Reroll Today
              </Button>
            </div>
          }
        />

        {/* 4 Summary Tiles */}
        <div className="mb-5 grid grid-cols-1 gap-3 sm:grid-cols-2 xl:grid-cols-4">
          <StatusTile
            label="UK Local Time"
            value={fmtUkTime(schedule?.ukNow)}
            tone="neutral"
          />
          <StatusTile
            label="Next Transition"
            value={
              schedule?.nextTransitionUk
                ? `${fmtUkTime(schedule.nextTransitionUk)} (${schedule.nextState ?? "-"})`
                : "-"
            }
          />
          <StatusTile
            label="Day Profile"
            value={schedule?.isExtendedDay ? "Extended Day" : "Standard Day"}
            tone={schedule?.isExtendedDay ? "warn" : "ok"}
          />
          <StatusTile
            label="Planned Play / Break"
            value={`${fmtMinutesShort(totalPlayMs)} / ${fmtMinutesShort(totalBreakMs)}`}
          />
        </div>

        {/* 24h Proportional Visual Timeline */}
        <div className="rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] p-4">
          <div className="mb-2 flex items-center justify-between text-xs text-[var(--text-muted)]">
            <span className="font-semibold uppercase tracking-wider">
              24h Timeline (UK)
            </span>
            <span className="font-mono tabular-nums">
              {windows.length} window{windows.length === 1 ? "" : "s"}
            </span>
          </div>

          <div className="relative h-10 w-full overflow-hidden rounded-lg border border-[var(--border-muted)] bg-[var(--bg-canvas)]">
            {windows.map((w, idx) => {
              const sMin = getUkMinutesSinceMidnight(w.startUk);
              const eMinRaw = getUkMinutesSinceMidnight(w.endUk);
              if (sMin == null || eMinRaw == null) return null;
              const s = Math.max(0, Math.min(1440, sMin));
              const e = eMinRaw <= s && dayStartMs != null
                ? Math.min(
                    1440,
                    Math.max(
                      s + 15,
                      (new Date(w.endUk).getTime() - dayStartMs) / 60000
                    )
                  )
                : Math.max(s, Math.min(1440, eMinRaw));
              const leftPct = (s / 1440) * 100;
              const widthPct = Math.max(0.8, ((e - s) / 1440) * 100);
              const winStatus = getWindowStatus(w, nowMs);
              const isPlaying = w.kind === "Playing";
              const isActive = winStatus === "Active";

              return (
                <div
                  key={`${w.startUk}-${idx}`}
                  title={`#${idx + 1} ${w.kind}: ${fmtUkTime(w.startUk)} - ${fmtUkTime(w.endUk)}`}
                  className="absolute top-1 bottom-1 flex items-center justify-center overflow-hidden rounded border px-1 text-[0.65rem] font-mono font-semibold transition-opacity"
                  style={{
                    left: `${leftPct}%`,
                    width: `${widthPct}%`,
                    backgroundColor: isPlaying
                      ? "var(--accent-emerald-soft)"
                      : "var(--accent-amber-soft)",
                    borderColor: isActive
                      ? "var(--text-primary)"
                      : isPlaying
                      ? "var(--accent-emerald)"
                      : "var(--accent-amber)",
                    color: isPlaying
                      ? "var(--accent-emerald)"
                      : "var(--accent-amber)",
                    opacity: winStatus === "Completed" ? 0.5 : 1,
                  }}
                >
                  {widthPct > 6 ? w.kind : ""}
                </div>
              );
            })}

            {nowPct != null && (
              <div
                className="pointer-events-none absolute top-0 bottom-0 z-10 w-0.5 bg-white shadow-[0_0_8px_rgba(255,255,255,0.85)]"
                style={{ left: `${nowPct}%` }}
              >
                <span className="absolute -top-0.5 left-1 rounded bg-white px-1 text-[0.6rem] font-bold text-black">
                  Now
                </span>
              </div>
            )}
          </div>

          <div className="mt-1.5 flex justify-between font-mono text-[0.68rem] tabular-nums text-[var(--text-muted)]">
            <span>00:00</span>
            <span>06:00</span>
            <span>12:00</span>
            <span>18:00</span>
            <span>24:00</span>
          </div>

          {windows.length > 0 && (
            <div className="mt-3 flex flex-wrap gap-2">
              {windows.map((w, idx) => {
                const winStatus = getWindowStatus(w, nowMs);
                const isActive = winStatus === "Active";
                const tone =
                  w.kind === "Playing"
                    ? isActive
                      ? "ok"
                      : "ghost"
                    : isActive
                    ? "warn"
                    : "ghost";
                return (
                  <Badge
                    key={`pill-${idx}`}
                    tone={tone}
                    className={
                      isActive
                        ? "ring-1 ring-[var(--border-focus)]"
                        : undefined
                    }
                  >
                    #{idx + 1} {w.kind} · {fmtUkTime(w.startUk)}–{fmtUkTime(w.endUk)}
                  </Badge>
                );
              })}
            </div>
          )}
        </div>
      </Card>

      {/* Full Window Breakdown Table */}
      <Card>
        <CardHeader title="Window Breakdown" />
        <div className="overflow-x-auto">
          <table className="w-full border-collapse text-left text-sm">
            <thead>
              <tr className="border-b border-[var(--border-muted)] text-[0.7rem] font-semibold uppercase tracking-wider text-[var(--text-muted)]">
                <th className="py-2 pr-3">#</th>
                <th className="py-2 pr-3">Type</th>
                <th className="py-2 pr-3">Start (UK)</th>
                <th className="py-2 pr-3">End (UK)</th>
                <th className="py-2 pr-3">Duration</th>
                <th className="py-2">Status</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-[var(--border-muted)] font-mono text-xs tabular-nums">
              {windows.length === 0 ? (
                <tr>
                  <td colSpan={6} className="py-6 text-center font-sans text-[var(--text-muted)]">
                    No schedule windows loaded for today.
                  </td>
                </tr>
              ) : (
                windows.map((w, idx) => {
                  const durMs = Math.max(
                    0,
                    new Date(w.endUk).getTime() - new Date(w.startUk).getTime()
                  );
                  const winStatus = getWindowStatus(w, nowMs);
                  const statusTone =
                    winStatus === "Active"
                      ? "ok"
                      : winStatus === "Upcoming"
                      ? "arcane"
                      : "ghost";
                  return (
                    <tr
                      key={`row-${idx}`}
                      className={
                        winStatus === "Active"
                          ? "bg-[var(--bg-elevated)]"
                          : "hover:bg-[var(--bg-tile)]"
                      }
                    >
                      <td className="py-2.5 pr-3 text-[var(--text-muted)]">
                        {idx + 1}
                      </td>
                      <td className="py-2.5 pr-3">
                        <Badge tone={w.kind === "Playing" ? "ok" : "warn"}>
                          {w.kind}
                        </Badge>
                      </td>
                      <td className="py-2.5 pr-3 text-[var(--text-primary)]">
                        {fmtUkTime(w.startUk)}
                      </td>
                      <td className="py-2.5 pr-3 text-[var(--text-primary)]">
                        {fmtUkTime(w.endUk)}
                      </td>
                      <td className="py-2.5 pr-3 text-[var(--text-secondary)]">
                        {durMs <= DAY_MS ? fmtMinutesShort(durMs) : "-"}
                      </td>
                      <td className="py-2.5">
                        <Badge tone={statusTone}>{winStatus}</Badge>
                      </td>
                    </tr>
                  );
                })
              )}
            </tbody>
          </table>
        </div>
      </Card>
    </div>
  );
}

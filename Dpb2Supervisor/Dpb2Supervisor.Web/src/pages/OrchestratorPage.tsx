import { useCallback, useEffect, useState } from "react";
import {
  Bot,
  Cpu,
  KeyRound,
  Lock,
  Play,
  RefreshCw,
  RotateCcw,
  Save,
  Server,
  Settings,
  Square,
  Trash2,
  Users,
  X,
} from "lucide-react";
import { Badge, Button, Card } from "@/components/ui";
import { cn } from "@/lib/utils";

interface HostMetrics {
  totalPhysicalRamMiB: number;
  freePhysicalRamMiB: number;
  commitTotalMiB: number;
  commitLimitMiB: number;
  commitPercent: number;
  isRamPressure: boolean;
  isVramWarning: boolean;
  capturedAtUtc: string;
}

interface OrchestratorSlot {
  slotId: string;
  displayName: string;
  enabled: boolean;
  role: string;
  botOperatingMode: number;
  partyLeaderCharacterName: string;
  accountLabel: string;
  characterName: string;
  mcpEvalPort: number;
  marketBridgePort: number;
  iniPreset: string;
  cpuAffinityMask: number;
  enableEcoQoS: boolean;
  jobMemoryLimitMiB: number;
  poe2LaunchArguments: string;
  dpb2CliArguments: string;
  proxyUrl: string;
  playScheduleOffsetMinutes: number;
}

interface SlotStatus {
  slotId: string;
  poe2Pid: number | null;
  dpb2Pid: number | null;
  poe2Alive: boolean;
  dpb2Alive: boolean;
  health?: {
    inGame?: boolean;
    botRunning?: boolean;
    areaName?: string;
    level?: number;
    processHookEnabled?: boolean;
    curFps?: number;
    curLatency?: number;
  } | null;
}

const TOKEN_STORAGE_KEY = "dpb2.orchestrator.apiToken";

const KNOWN_BOTS = ["ForbiddenRitesBot"];
const KNOWN_ROUTINES = ["ForbiddenRitesRoutine", "SquirechairRoutine"];
const KNOWN_MOVERS = ["ForbiddenRitesMover"];

function parseCliFlag(args: string | undefined, flag: string): string {
  if (!args) return "";
  const match = args.match(new RegExp(`(?:^|\\s)--${flag}:([^\\s]+)`, "i"));
  return match ? match[1] : "";
}

function setCliFlag(args: string | undefined, flag: string, value: string): string {
  const tokens = (args ?? "")
    .split(/\s+/)
    .filter((t) => t.length > 0 && !t.toLowerCase().startsWith(`--${flag.toLowerCase()}:`));
  const trimmed = value.trim();
  if (trimmed) {
    tokens.push(`--${flag}:${trimmed}`);
  }
  return tokens.join(" ");
}

export function OrchestratorPage({ onNotify }: { onNotify: (msg: string) => void }) {
  const [host, setHost] = useState<HostMetrics | null>(null);
  const [slots, setSlots] = useState<OrchestratorSlot[]>([]);
  const [statuses, setStatuses] = useState<Record<string, SlotStatus>>({});
  const [token, setToken] = useState<string>(() => sessionStorage.getItem(TOKEN_STORAGE_KEY) ?? "");
  const [busyKey, setBusyKey] = useState<string | null>(null);
  const [activeFirst, setActiveFirst] = useState(true);

  const [editingSlot, setEditingSlot] = useState<OrchestratorSlot | null>(null);
  const [draft, setDraft] = useState<OrchestratorSlot | null>(null);
  const [affinityInput, setAffinityInput] = useState("0x0");
  const [passwordInput, setPasswordInput] = useState("");
  const [hasSavedPassword, setHasSavedPassword] = useState(false);

  const refresh = useCallback(async () => {
    try {
      const [hostRes, slotsRes] = await Promise.all([
        fetch("/api/v2/metrics/host"),
        fetch("/api/v2/slots"),
      ]);
      if (hostRes.ok) setHost(await hostRes.json());
      if (slotsRes.ok) {
        const list: OrchestratorSlot[] = await slotsRes.json();
        setSlots(list);
        const statusEntries = await Promise.all(
          list.map(async (s) => {
            try {
              const res = await fetch(`/api/v2/slots/${encodeURIComponent(s.slotId)}/status`);
              if (!res.ok) return null;
              return [s.slotId, (await res.json()) as SlotStatus] as const;
            } catch {
              return null;
            }
          })
        );
        const next: Record<string, SlotStatus> = {};
        for (const entry of statusEntries) {
          if (entry) next[entry[0]] = entry[1];
        }
        setStatuses(next);
      }
    } catch {
      // Transient fetch failure during startup/restart.
    }
  }, []);

  useEffect(() => {
    let cancelled = false;
    const ensureToken = async () => {
      if (token.trim()) return;
      try {
        const res = await fetch("/api/v2/auth/local-token");
        if (!res.ok) return;
        const data = await res.json();
        if (!cancelled && typeof data?.token === "string" && data.token.length >= 32) {
          setToken(data.token);
          sessionStorage.setItem(TOKEN_STORAGE_KEY, data.token);
        }
      } catch {
        // Retry on next manual refresh if backend is restarting.
      }
    };
    ensureToken();
    return () => {
      cancelled = true;
    };
  }, [token]);

  useEffect(() => {
    refresh();
    const timer = window.setInterval(refresh, 4000);
    return () => window.clearInterval(timer);
  }, [refresh]);

  const mutate = useCallback(
    async (key: string, url: string, body?: unknown, method: "POST" | "PUT" | "DELETE" = "POST") => {
      if (!token.trim()) {
        onNotify("Waiting for local api.token authorization...");
        return null;
      }
      setBusyKey(key);
      try {
        const res = await fetch(url, {
          method,
          headers: {
            Authorization: `Bearer ${token.trim()}`,
            ...(body !== undefined ? { "Content-Type": "application/json" } : {}),
          },
          body: body !== undefined ? JSON.stringify(body) : undefined,
        });
        const data = await res.json().catch(() => ({}));
        if (!res.ok) {
          onNotify(data.error || `Request failed (${res.status}).`);
          return null;
        }
        onNotify(data.message || `${key} completed.`);
        await refresh();
        return data;
      } catch (err) {
        onNotify(err instanceof Error ? err.message : "Network error.");
        return null;
      } finally {
        setBusyKey(null);
      }
    },
    [onNotify, refresh, token]
  );

  const openSettings = useCallback(async (slot: OrchestratorSlot) => {
    setEditingSlot(slot);
    setDraft({ ...slot });
    setAffinityInput(`0x${(slot.cpuAffinityMask || 0).toString(16).toUpperCase()}`);
    setPasswordInput("");
    setHasSavedPassword(false);
    try {
      const res = await fetch(`/api/v2/slots/${encodeURIComponent(slot.slotId)}/credentials/status`);
      if (res.ok) {
        const data = await res.json();
        setHasSavedPassword(Boolean(data?.hasSavedPassword));
      }
    } catch {
      // Non-fatal if credential endpoint is unavailable.
    }
  }, []);

  const saveSettings = useCallback(async () => {
    if (!editingSlot || !draft) return;
    const parsedMask = Number.parseInt(affinityInput.trim().replace(/^0x/i, ""), 16);
    const payload = {
      displayName: draft.displayName,
      role: draft.role,
      botOperatingMode: draft.botOperatingMode,
      partyLeaderCharacterName: draft.partyLeaderCharacterName,
      accountLabel: draft.accountLabel,
      characterName: draft.characterName,
      iniPreset: draft.iniPreset,
      cpuAffinityMask: Number.isFinite(parsedMask) && parsedMask >= 0 ? parsedMask : 0,
      enableEcoQoS: draft.enableEcoQoS,
      jobMemoryLimitMiB: draft.jobMemoryLimitMiB,
      poe2LaunchArguments: draft.poe2LaunchArguments,
      dpb2CliArguments: draft.dpb2CliArguments,
      proxyUrl: draft.proxyUrl,
      playScheduleOffsetMinutes: draft.playScheduleOffsetMinutes,
      mcpEvalPort: draft.mcpEvalPort,
      marketBridgePort: draft.marketBridgePort,
    };

    const ok = await mutate(
      `Save ${editingSlot.slotId}`,
      `/api/v2/slots/${encodeURIComponent(editingSlot.slotId)}`,
      payload,
      "PUT"
    );

    if (ok && passwordInput.trim()) {
      const credOk = await mutate(
        `Save Password ${editingSlot.slotId}`,
        `/api/v2/slots/${encodeURIComponent(editingSlot.slotId)}/credentials`,
        { password: passwordInput },
        "POST"
      );
      if (credOk) {
        setHasSavedPassword(true);
        setPasswordInput("");
      }
    }

    if (ok) {
      setEditingSlot(null);
      setDraft(null);
    }
  }, [affinityInput, draft, editingSlot, mutate, passwordInput]);

  const clearPassword = useCallback(async () => {
    if (!editingSlot) return;
    const ok = await mutate(
      `Clear Password ${editingSlot.slotId}`,
      `/api/v2/slots/${encodeURIComponent(editingSlot.slotId)}/credentials`,
      undefined,
      "DELETE"
    );
    if (ok) setHasSavedPassword(false);
  }, [editingSlot, mutate]);

  const usedRamGiB = host ? (host.totalPhysicalRamMiB - host.freePhysicalRamMiB) / 1024 : 0;
  const totalRamGiB = host ? host.totalPhysicalRamMiB / 1024 : 0;
  const ramPct = totalRamGiB > 0 ? Math.min(100, (usedRamGiB / totalRamGiB) * 100) : 0;
  const commitUsedGiB = host ? host.commitTotalMiB / 1024 : 0;
  const commitLimitGiB = host ? host.commitLimitMiB / 1024 : 0;

  const poeCount = slots.filter((s) => statuses[s.slotId]?.poe2Alive).length;
  const dpbCount = slots.filter((s) => statuses[s.slotId]?.dpb2Alive).length;
  const botCount = slots.filter((s) => statuses[s.slotId]?.health?.botRunning).length;

  const displaySlots = activeFirst
    ? [...slots].sort((a, b) => {
        const score = (s: OrchestratorSlot) => {
          const st = statuses[s.slotId];
          if (st?.health?.botRunning) return 3;
          if (st?.dpb2Alive) return 2;
          if (st?.poe2Alive) return 1;
          return 0;
        };
        return score(b) - score(a);
      })
    : slots;

  const inputCls =
    "w-full rounded-lg border border-[var(--border-muted)] bg-[var(--bg-canvas)] px-2.5 py-1.5 font-mono text-xs text-[var(--text-primary)] outline-none focus:border-[var(--accent-gold)]";

  return (
    <div className="space-y-5">
      {/* Host Resource Header */}
      <Card>
        <div className="flex flex-wrap items-center justify-between gap-4">
          <div className="flex items-center gap-3">
            <Server className="h-5 w-5 text-[var(--accent-gold)]" />
            <div>
              <div className="flex flex-wrap items-center gap-2">
                <h2 className="text-sm font-semibold text-[var(--text-primary)]">
                  Unified Multi-Client Orchestrator
                </h2>
                <Badge tone={poeCount > 0 ? "ok" : "err"}>PoE2: {poeCount} / {slots.length}</Badge>
                <Badge tone={dpbCount > 0 ? "ok" : "err"}>DPB2: {dpbCount} / {slots.length}</Badge>
                <Badge tone={botCount > 0 ? "ok" : "warn"}>Bots: {botCount} / {slots.length}</Badge>
              </div>
              <p className="mt-0.5 text-xs text-[var(--text-muted)]">
                Green = active &amp; running · Amber = partial/idle · Red = stopped / offline
              </p>
            </div>
          </div>

          <div className="flex flex-wrap items-center gap-2">
            <div className="flex items-center gap-1.5 rounded-lg border border-[var(--border-muted)] bg-[var(--bg-canvas)] px-2.5 py-1">
              <KeyRound
                className={cn(
                  "h-3.5 w-3.5",
                  token.trim() ? "text-[var(--accent-emerald)]" : "text-[var(--accent-crimson)]"
                )}
              />
              <input
                type="password"
                value={token}
                onChange={(e) => {
                  const val = e.target.value;
                  setToken(val);
                  sessionStorage.setItem(TOKEN_STORAGE_KEY, val);
                }}
                placeholder="api.token (Bearer)"
                className="w-28 bg-transparent font-mono text-xs text-[var(--text-primary)] outline-none placeholder:text-[var(--text-muted)]"
              />
            </div>
            <Button
              tone={activeFirst ? "emerald" : "ghost"}
              size="sm"
              onClick={() => setActiveFirst((v) => !v)}
            >
              Active First: {activeFirst ? "On" : "Off"}
            </Button>
            <Button
              tone="primary"
              size="sm"
              disabled={busyKey !== null}
              onClick={() =>
                mutate("Provision 6+1 Team", "/api/v2/team/provision", {
                  followerCount: 5,
                  includeTradeMule: true,
                })
              }
            >
              <Users className="h-3.5 w-3.5" /> Provision 6+1
            </Button>
            <Button tone="ghost" size="sm" onClick={refresh}>
              <RefreshCw className="h-3.5 w-3.5" /> Refresh
            </Button>
          </div>
        </div>

        <div className="mt-4 grid gap-4 md:grid-cols-2">
          <div>
            <div className="mb-1 flex items-center justify-between text-xs">
              <span className="text-[var(--text-secondary)]">Physical RAM</span>
              <span className="font-mono text-[var(--text-primary)]">
                {usedRamGiB.toFixed(1)} / {totalRamGiB.toFixed(1)} GiB ({ramPct.toFixed(0)}%)
              </span>
            </div>
            <div className="h-2 overflow-hidden rounded-full bg-white/10">
              <div
                className={cn(
                  "h-full transition-all",
                  host?.isRamPressure ? "bg-[var(--accent-crimson)]" : "bg-[var(--accent-emerald)]"
                )}
                style={{ width: `${ramPct}%` }}
              />
            </div>
          </div>

          <div>
            <div className="mb-1 flex items-center justify-between text-xs">
              <span className="text-[var(--text-secondary)]">Commit Charge</span>
              <span className="font-mono text-[var(--text-primary)]">
                {commitUsedGiB.toFixed(1)} / {commitLimitGiB.toFixed(1)} GiB (
                {(host?.commitPercent ?? 0).toFixed(0)}%)
              </span>
            </div>
            <div className="h-2 overflow-hidden rounded-full bg-white/10">
              <div
                className={cn(
                  "h-full transition-all",
                  (host?.commitPercent ?? 0) >= 80
                    ? "bg-[var(--accent-crimson)]"
                    : (host?.commitPercent ?? 0) >= 65
                    ? "bg-[var(--accent-amber)]"
                    : "bg-[var(--accent-emerald)]"
                )}
                style={{ width: `${Math.min(100, host?.commitPercent ?? 0)}%` }}
              />
            </div>
          </div>
        </div>
      </Card>

      {/* Slots Grid */}
      <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-3">
        {displaySlots.map((slot) => {
          const st = statuses[slot.slotId];
          const poeAlive = Boolean(st?.poe2Alive);
          const dpbAlive = Boolean(st?.dpb2Alive);
          const botRunning = Boolean(st?.health?.botRunning);
          const maskHex = slot.cpuAffinityMask
            ? `0x${slot.cpuAffinityMask.toString(16).toUpperCase()}`
            : "Auto";

          const cardStyle = botRunning
            ? "border-[rgba(34,197,94,0.55)] border-l-4 border-l-[var(--accent-emerald)] shadow-[0_0_24px_rgba(34,197,94,0.12)]"
            : dpbAlive
            ? "border-[rgba(34,197,94,0.38)] border-l-4 border-l-[var(--accent-emerald)]"
            : poeAlive
            ? "border-[rgba(245,158,11,0.45)] border-l-4 border-l-[var(--accent-amber)]"
            : "border-[rgba(225,29,72,0.25)] border-l-4 border-l-[var(--accent-crimson)] opacity-65 hover:opacity-90 transition-opacity";

          const statusLabel = botRunning
            ? "BOT RUNNING"
            : dpbAlive
            ? "DPB2 READY"
            : poeAlive
            ? "POE2 ONLY"
            : "STOPPED";

          const statusTone = dpbAlive ? "ok" : poeAlive ? "warn" : "err";

          const areaText = st?.health?.areaName
            ? st.health.level && st.health.level > 0
              ? `${st.health.areaName} (Lv ${st.health.level})`
              : st.health.areaName
            : poeAlive
            ? `PoE2 PID ${st?.poe2Pid}${dpbAlive ? ` · DPB2 PID ${st?.dpb2Pid}` : ""}`
            : "Offline / Idle";

          return (
            <Card key={slot.slotId} className={cardStyle}>
              <div className="flex items-start justify-between gap-2">
                <div>
                  <div className="flex items-center gap-2">
                    <span
                      className={cn(
                        "h-2.5 w-2.5 rounded-full",
                        botRunning
                          ? "bg-[var(--accent-emerald)] shadow-[0_0_8px_var(--accent-emerald)] animate-pulse"
                          : dpbAlive
                          ? "bg-[var(--accent-emerald)] shadow-[0_0_6px_var(--accent-emerald)]"
                          : poeAlive
                          ? "bg-[var(--accent-amber)]"
                          : "bg-[var(--accent-crimson)]"
                      )}
                    />
                    <h3 className="text-sm font-semibold text-[var(--text-primary)]">
                      {slot.displayName || slot.slotId}
                    </h3>
                    <Badge tone={slot.role === "Leader" ? "gold" : "ghost"}>{slot.role}</Badge>
                  </div>
                  <div className="mt-0.5 font-mono text-[0.7rem] text-[var(--text-muted)]">
                    {slot.slotId} · {slot.iniPreset}
                    {slot.characterName ? ` · Char: ${slot.characterName}` : ""}
                    {parseCliFlag(slot.dpb2CliArguments, "routine")
                      ? ` · ${parseCliFlag(slot.dpb2CliArguments, "routine")}`
                      : ""}
                  </div>
                </div>
                <div className="flex items-center gap-1.5">
                  <Badge tone={statusTone}>{statusLabel}</Badge>
                  <button
                    type="button"
                    onClick={() => openSettings(slot)}
                    title={`Configure ${slot.displayName || slot.slotId}`}
                    className="cursor-pointer rounded-lg border border-[var(--border-muted)] p-1.5 text-[var(--text-secondary)] hover:border-[var(--accent-gold)] hover:text-[var(--accent-gold)]"
                  >
                    <Settings className="h-3.5 w-3.5" />
                  </button>
                </div>
              </div>

              <div className="mt-3 grid grid-cols-2 gap-2 rounded-lg border border-[var(--border-muted)] bg-[var(--bg-canvas)] p-2.5 text-[0.72rem]">
                <div>
                  <div className="text-[var(--text-muted)]">Ports</div>
                  <div className="font-mono text-[var(--text-primary)]">
                    MCP :{slot.mcpEvalPort} / MB :{slot.marketBridgePort}
                  </div>
                </div>
                <div>
                  <div className="flex items-center gap-1 text-[var(--text-muted)]">
                    <Cpu className="h-3 w-3" /> Affinity
                  </div>
                  <div className="font-mono text-[var(--text-primary)]">
                    {maskHex} {slot.enableEcoQoS ? "· EcoQoS" : ""}
                  </div>
                </div>
                <div className="col-span-2 flex items-center justify-between gap-2">
                  <div>
                    <div className="text-[var(--text-muted)]">Location / State</div>
                    <div className="font-mono text-[var(--text-primary)]">{areaText}</div>
                  </div>
                  {st?.health?.curFps != null && st.health.curFps > 0 && (
                    <div className="text-right font-mono text-[0.68rem] text-[var(--text-secondary)]">
                      {st.health.curFps.toFixed(0)} FPS
                      {st.health.curLatency != null ? ` · ${st.health.curLatency}ms` : ""}
                    </div>
                  )}
                </div>
              </div>

              <div className="mt-3 grid grid-cols-3 gap-1.5">
                {poeAlive ? (
                  <Button
                    tone="crimson"
                    size="sm"
                    disabled={busyKey !== null}
                    onClick={() =>
                      mutate(`${slot.slotId} PoE2 Stop`, `/api/v2/slots/${slot.slotId}/poe2/stop`)
                    }
                  >
                    <Square className="h-3 w-3" /> Stop PoE2
                  </Button>
                ) : (
                  <Button
                    tone="emerald"
                    size="sm"
                    disabled={busyKey !== null}
                    onClick={() =>
                      mutate(`${slot.slotId} PoE2 Start`, `/api/v2/slots/${slot.slotId}/poe2/start`)
                    }
                  >
                    <Play className="h-3 w-3" /> Start PoE2
                  </Button>
                )}

                {dpbAlive ? (
                  <Button
                    tone="crimson"
                    size="sm"
                    disabled={busyKey !== null}
                    onClick={() =>
                      mutate(`${slot.slotId} DPB2 Stop`, `/api/v2/slots/${slot.slotId}/dpb/stop`)
                    }
                  >
                    <Square className="h-3 w-3" /> Stop DPB2
                  </Button>
                ) : (
                  <Button
                    tone={poeAlive ? "emerald" : "ghost"}
                    size="sm"
                    disabled={busyKey !== null || !poeAlive}
                    title={!poeAlive ? "Start PoE2 first" : "Attach DreamPoeBot2"}
                    onClick={() =>
                      mutate(`${slot.slotId} DPB2 Start`, `/api/v2/slots/${slot.slotId}/dpb/start`)
                    }
                  >
                    <Play className="h-3 w-3" /> Start DPB2
                  </Button>
                )}

                {botRunning ? (
                  <Button
                    tone="crimson"
                    size="sm"
                    disabled={busyKey !== null}
                    onClick={() =>
                      mutate(`${slot.slotId} Bot Stop`, `/api/v2/slots/${slot.slotId}/bot/stop`)
                    }
                  >
                    <Square className="h-3 w-3" /> Stop Bot
                  </Button>
                ) : (
                  <Button
                    tone={dpbAlive ? "emerald" : "ghost"}
                    size="sm"
                    disabled={busyKey !== null || !dpbAlive}
                    title={!dpbAlive ? "Start DPB2 first" : "Start Bot"}
                    onClick={() =>
                      mutate(`${slot.slotId} Bot Start`, `/api/v2/slots/${slot.slotId}/bot/start`)
                    }
                  >
                    <Bot className="h-3 w-3" /> Start Bot
                  </Button>
                )}
              </div>

              <div className="mt-2 flex gap-1.5">
                <Button
                  tone={dpbAlive && !st?.health?.inGame ? "emerald" : "ghost"}
                  size="sm"
                  className="justify-center"
                  disabled={busyKey !== null || !dpbAlive}
                  title="Log in using saved DPAPI credentials and select CharacterName"
                  onClick={() =>
                    mutate(`${slot.slotId} Log In`, `/api/v2/slots/${slot.slotId}/bot/login`)
                  }
                >
                  <KeyRound className="h-3 w-3" /> Log In
                </Button>
                <Button
                  tone={dpbAlive ? "primary" : "ghost"}
                  size="sm"
                  className="flex-1 justify-center"
                  disabled={busyKey !== null || !dpbAlive}
                  onClick={() =>
                    mutate(
                      `${slot.slotId} Hot-Reload`,
                      `/api/v2/slots/${slot.slotId}/dpb/hot-reload?codeChanged=true`
                    )
                  }
                >
                  <RotateCcw className="h-3 w-3" /> Hot-Reload DPB2
                </Button>
              </div>
            </Card>
          );
        })}
      </div>

      {/* Per-Card Settings Modal */}
      {editingSlot && draft && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/75 p-4 backdrop-blur-xs">
          <div className="max-h-[90vh] w-full max-w-2xl overflow-y-auto rounded-xl border border-[var(--border-subtle)] bg-[var(--bg-surface)] p-5 shadow-2xl">
            <div className="flex items-center justify-between border-b border-[var(--border-muted)] pb-3">
              <div>
                <h3 className="text-base font-semibold text-[var(--text-primary)]">
                  Slot Settings — {editingSlot.displayName || editingSlot.slotId}
                </h3>
                <p className="font-mono text-xs text-[var(--text-muted)]">{editingSlot.slotId}</p>
              </div>
              <button
                type="button"
                onClick={() => {
                  setEditingSlot(null);
                  setDraft(null);
                }}
                className="cursor-pointer rounded-lg p-1.5 text-[var(--text-muted)] hover:bg-white/[0.06] hover:text-[var(--text-primary)]"
              >
                <X className="h-4 w-4" />
              </button>
            </div>

            <div className="mt-4 grid gap-4 md:grid-cols-2">
              <div>
                <label className="mb-1 block text-xs text-[var(--text-secondary)]">Display Name</label>
                <input
                  className={inputCls}
                  value={draft.displayName}
                  onChange={(e) => setDraft({ ...draft, displayName: e.target.value })}
                />
              </div>

              <div>
                <label className="mb-1 block text-xs text-[var(--text-secondary)]">Role</label>
                <select
                  className={inputCls}
                  value={draft.role}
                  onChange={(e) => setDraft({ ...draft, role: e.target.value })}
                >
                  <option value="Leader">Leader</option>
                  <option value="Follower">Follower</option>
                  <option value="TradeMule">TradeMule</option>
                </select>
              </div>

              <div>
                <label className="mb-1 block text-xs text-[var(--text-secondary)]">Account Label / Email</label>
                <input
                  className={inputCls}
                  value={draft.accountLabel ?? ""}
                  onChange={(e) => setDraft({ ...draft, accountLabel: e.target.value })}
                  placeholder="e.g. main-account@example.com"
                />
              </div>

              <div>
                <label className="mb-1 block text-xs text-[var(--text-secondary)]">Character Name</label>
                <input
                  className={inputCls}
                  value={draft.characterName ?? ""}
                  onChange={(e) => setDraft({ ...draft, characterName: e.target.value })}
                  placeholder="e.g. ExcelWitchMe"
                />
              </div>

              <div>
                <label className="mb-1 block text-xs text-[var(--text-secondary)]">Bot Operating Mode</label>
                <select
                  className={inputCls}
                  value={draft.botOperatingMode}
                  onChange={(e) => setDraft({ ...draft, botOperatingMode: Number(e.target.value) })}
                >
                  <option value={0}>0 — Solo / Party Leader</option>
                  <option value={1}>1 — HideoutTradeOnly (TradeMule)</option>
                  <option value={2}>2 — PartyFollowLeader (Follower)</option>
                </select>
              </div>

              <div>
                <label className="mb-1 block text-xs text-[var(--text-secondary)]">Party Leader Character</label>
                <input
                  className={inputCls}
                  value={draft.partyLeaderCharacterName ?? ""}
                  onChange={(e) => setDraft({ ...draft, partyLeaderCharacterName: e.target.value })}
                  placeholder="e.g. ExcelSquire"
                />
              </div>

              <div className="md:col-span-2 rounded-lg border border-[var(--border-muted)] bg-[var(--bg-canvas)] p-3">
                <div className="flex items-center justify-between gap-2">
                  <label className="flex items-center gap-1.5 text-xs font-semibold text-[var(--text-primary)]">
                    <Lock className="h-3.5 w-3.5 text-[var(--accent-gold)]" />
                    Encrypted Password (Windows DPAPI)
                  </label>
                  <Badge tone={hasSavedPassword ? "ok" : "ghost"}>
                    {hasSavedPassword ? "Saved (Encrypted)" : "Not Set"}
                  </Badge>
                </div>
                <div className="mt-2 flex gap-2">
                  <input
                    type="password"
                    className={inputCls}
                    value={passwordInput}
                    onChange={(e) => setPasswordInput(e.target.value)}
                    placeholder={
                      hasSavedPassword ? "•••••••• (leave blank to keep)" : "Enter password to encrypt & save"
                    }
                  />
                  {hasSavedPassword && (
                    <Button tone="crimson" size="sm" onClick={clearPassword}>
                      <Trash2 className="h-3.5 w-3.5" /> Clear
                    </Button>
                  )}
                </div>
                <p className="mt-1 text-[0.68rem] text-[var(--text-muted)]">
                  Never stored in orchestrator.json. Encrypted per Windows user under %LOCALAPPDATA%\Dpb2Supervisor\credentials\.
                </p>
              </div>

              <div>
                <label className="mb-1 block text-xs text-[var(--text-secondary)]">INI Preset</label>
                <select
                  className={inputCls}
                  value={draft.iniPreset}
                  onChange={(e) => setDraft({ ...draft, iniPreset: e.target.value })}
                >
                  <option value="Leader720p">Leader720p (1280×720)</option>
                  <option value="Follower576p">Follower576p (1024×576)</option>
                  <option value="Follower450p">Follower450p (800×450)</option>
                  <option value="TradeMule450p">TradeMule450p (800×450 low FPS)</option>
                </select>
              </div>

              <div>
                <label className="mb-1 block text-xs text-[var(--text-secondary)]">Proxy URL (optional)</label>
                <input
                  className={inputCls}
                  value={draft.proxyUrl ?? ""}
                  onChange={(e) => setDraft({ ...draft, proxyUrl: e.target.value })}
                  placeholder="socks5://host:port"
                />
              </div>

              <div>
                <label className="mb-1 block text-xs text-[var(--text-secondary)]">MCP Eval Port</label>
                <input
                  type="number"
                  className={inputCls}
                  value={draft.mcpEvalPort}
                  onChange={(e) => setDraft({ ...draft, mcpEvalPort: Number(e.target.value) })}
                />
              </div>

              <div>
                <label className="mb-1 block text-xs text-[var(--text-secondary)]">Market Bridge Port</label>
                <input
                  type="number"
                  className={inputCls}
                  value={draft.marketBridgePort}
                  onChange={(e) => setDraft({ ...draft, marketBridgePort: Number(e.target.value) })}
                />
              </div>

              <div>
                <label className="mb-1 block text-xs text-[var(--text-secondary)]">CPU Affinity Mask (hex)</label>
                <input
                  className={inputCls}
                  value={affinityInput}
                  onChange={(e) => setAffinityInput(e.target.value)}
                  placeholder="0xFFFF (P-cores) or 0xFFFF0000 (E-cores)"
                />
              </div>

              <div className="flex items-center gap-2 pt-5">
                <input
                  id="eco-qos-toggle"
                  type="checkbox"
                  checked={draft.enableEcoQoS}
                  onChange={(e) => setDraft({ ...draft, enableEcoQoS: e.target.checked })}
                  className="h-4 w-4 accent-[var(--accent-emerald)]"
                />
                <label htmlFor="eco-qos-toggle" className="text-xs text-[var(--text-primary)]">
                  Enable Windows EcoQoS (PowerThrottling)
                </label>
              </div>

              <div className="md:col-span-2">
                <label className="mb-1 block text-xs text-[var(--text-secondary)]">PoE2 Launch Arguments</label>
                <input
                  className={inputCls}
                  value={draft.poe2LaunchArguments ?? ""}
                  onChange={(e) => setDraft({ ...draft, poe2LaunchArguments: e.target.value })}
                />
              </div>

              <div className="md:col-span-2 grid gap-3 md:grid-cols-3">
                <div>
                  <label className="mb-1 block text-xs text-[var(--text-secondary)]">DPB2 Bot</label>
                  <select
                    className={inputCls}
                    value={parseCliFlag(draft.dpb2CliArguments, "bot")}
                    onChange={(e) =>
                      setDraft({
                        ...draft,
                        dpb2CliArguments: setCliFlag(draft.dpb2CliArguments, "bot", e.target.value),
                      })
                    }
                  >
                    {Array.from(
                      new Set([
                        ...KNOWN_BOTS,
                        parseCliFlag(draft.dpb2CliArguments, "bot"),
                      ].filter(Boolean))
                    ).map((b) => (
                      <option key={b} value={b}>
                        {b}
                      </option>
                    ))}
                  </select>
                </div>

                <div>
                  <label className="mb-1 block text-xs text-[var(--text-secondary)]">DPB2 Routine</label>
                  <select
                    className={inputCls}
                    value={parseCliFlag(draft.dpb2CliArguments, "routine")}
                    onChange={(e) =>
                      setDraft({
                        ...draft,
                        dpb2CliArguments: setCliFlag(draft.dpb2CliArguments, "routine", e.target.value),
                      })
                    }
                  >
                    {Array.from(
                      new Set([
                        ...KNOWN_ROUTINES,
                        parseCliFlag(draft.dpb2CliArguments, "routine"),
                      ].filter(Boolean))
                    ).map((r) => (
                      <option key={r} value={r}>
                        {r}
                      </option>
                    ))}
                  </select>
                </div>

                <div>
                  <label className="mb-1 block text-xs text-[var(--text-secondary)]">DPB2 Mover</label>
                  <select
                    className={inputCls}
                    value={parseCliFlag(draft.dpb2CliArguments, "mover")}
                    onChange={(e) =>
                      setDraft({
                        ...draft,
                        dpb2CliArguments: setCliFlag(draft.dpb2CliArguments, "mover", e.target.value),
                      })
                    }
                  >
                    {Array.from(
                      new Set([
                        ...KNOWN_MOVERS,
                        parseCliFlag(draft.dpb2CliArguments, "mover"),
                      ].filter(Boolean))
                    ).map((m) => (
                      <option key={m} value={m}>
                        {m}
                      </option>
                    ))}
                  </select>
                </div>
              </div>

              <div className="md:col-span-2">
                <label className="mb-1 block text-xs text-[var(--text-secondary)]">DPB2 CLI Arguments (auto-synced above)</label>
                <input
                  className={inputCls}
                  value={draft.dpb2CliArguments ?? ""}
                  onChange={(e) => setDraft({ ...draft, dpb2CliArguments: e.target.value })}
                />
              </div>
            </div>

            <div className="mt-5 flex justify-end gap-2 border-t border-[var(--border-muted)] pt-3">
              <Button
                tone="ghost"
                size="sm"
                onClick={() => {
                  setEditingSlot(null);
                  setDraft(null);
                }}
              >
                Cancel
              </Button>
              <Button tone="emerald" size="sm" disabled={busyKey !== null} onClick={saveSettings}>
                <Save className="h-3.5 w-3.5" /> Save Settings
              </Button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}

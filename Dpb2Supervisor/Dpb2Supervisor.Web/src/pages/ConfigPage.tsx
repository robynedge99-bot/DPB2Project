import { useCallback, useEffect, useState } from "react";
import { RefreshCw, Save, Settings, ShieldAlert } from "lucide-react";
import { Badge, Button, Card, CardHeader } from "@/components/ui";

interface SupervisorConfigForm {
  autoStartBot: boolean;
  pauseAutoHealing: boolean;
  autoLaunchMarketApp: boolean;
  mcpEvalBaseUrl: string;
  supervisorPort: number;
  poeLaunchArgs: string;
  dpbLaunchArgs: string;
  poe2ExePath: string;
  dpb2Dir: string;
  marketAppExePath: string;
  pollIntervalSeconds: number;
  stuckThresholdSeconds: number;
  townIdleStallSeconds: number;
  combatStallSeconds: number;
  mapDeviceStallSeconds: number;
  loopBreakerWindowMinutes: number;
  maxCrashesInWindow: number;
  maxDeathsInWindow: number;
}

const DEFAULT_CONFIG: SupervisorConfigForm = {
  autoStartBot: true,
  pauseAutoHealing: false,
  autoLaunchMarketApp: false,
  mcpEvalBaseUrl: "http://localhost:5100",
  supervisorPort: 5150,
  poeLaunchArgs: "",
  dpbLaunchArgs: "--autostart --bot:ForbiddenRitesBot --routine:ForbiddenRitesRoutine --mover:ForbiddenRitesMover",
  poe2ExePath: "C:\\Program Files (x86)\\Grinding Gear Games\\Path of Exile 2\\PathOfExile.exe",
  dpb2Dir: "DPB2_Live",
  marketAppExePath: "",
  pollIntervalSeconds: 2,
  stuckThresholdSeconds: 40,
  townIdleStallSeconds: 60,
  combatStallSeconds: 90,
  mapDeviceStallSeconds: 25,
  loopBreakerWindowMinutes: 10,
  maxCrashesInWindow: 3,
  maxDeathsInWindow: 5,
};

function pickField<T>(obj: Record<string, unknown>, camel: string, pascal: string, fallback: T): T {
  if (obj[camel] !== undefined) return obj[camel] as T;
  if (obj[pascal] !== undefined) return obj[pascal] as T;
  return fallback;
}

export function ConfigPage({ onNotify }: { onNotify: (msg: string) => void }) {
  const [form, setForm] = useState<SupervisorConfigForm>(DEFAULT_CONFIG);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [endpointMissing, setEndpointMissing] = useState(false);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  const loadConfig = useCallback(async () => {
    setLoading(true);
    setErrorMsg(null);
    try {
      const res = await fetch("/api/config");
      if (res.status === 404 || res.status === 405) {
        setEndpointMissing(true);
        setLoading(false);
        return;
      }
      if (!res.ok) {
        setErrorMsg(`GET /api/config returned HTTP ${res.status}`);
        setLoading(false);
        return;
      }
      const raw = (await res.json()) as Record<string, unknown>;
      setEndpointMissing(false);
      setForm({
        autoStartBot: pickField(raw, "autoStartBot", "AutoStartBot", DEFAULT_CONFIG.autoStartBot),
        pauseAutoHealing: pickField(raw, "pauseAutoHealing", "PauseAutoHealing", DEFAULT_CONFIG.pauseAutoHealing),
        autoLaunchMarketApp: pickField(raw, "autoLaunchMarketApp", "AutoLaunchMarketApp", DEFAULT_CONFIG.autoLaunchMarketApp),
        mcpEvalBaseUrl: pickField(raw, "mcpEvalBaseUrl", "McpEvalBaseUrl", DEFAULT_CONFIG.mcpEvalBaseUrl),
        supervisorPort: Number(pickField(raw, "supervisorPort", "SupervisorPort", DEFAULT_CONFIG.supervisorPort)),
        poeLaunchArgs: pickField(raw, "poeLaunchArgs", "PoeLaunchArgs", DEFAULT_CONFIG.poeLaunchArgs),
        dpbLaunchArgs:
          pickField(raw, "dpbLaunchArgs", "DpbLaunchArgs", "") ||
          pickField(raw, "dpb2CliArguments", "Dpb2CliArguments", DEFAULT_CONFIG.dpbLaunchArgs),
        poe2ExePath: pickField(raw, "poe2ExePath", "Poe2ExePath", DEFAULT_CONFIG.poe2ExePath),
        dpb2Dir: pickField(raw, "dpb2Dir", "Dpb2Dir", DEFAULT_CONFIG.dpb2Dir),
        marketAppExePath: pickField(raw, "marketAppExePath", "MarketAppExePath", DEFAULT_CONFIG.marketAppExePath),
        pollIntervalSeconds: Number(pickField(raw, "pollIntervalSeconds", "PollIntervalSeconds", DEFAULT_CONFIG.pollIntervalSeconds)),
        stuckThresholdSeconds: Number(pickField(raw, "stuckThresholdSeconds", "StuckThresholdSeconds", DEFAULT_CONFIG.stuckThresholdSeconds)),
        townIdleStallSeconds: Number(pickField(raw, "townIdleStallSeconds", "TownIdleStallSeconds", DEFAULT_CONFIG.townIdleStallSeconds)),
        combatStallSeconds: Number(pickField(raw, "combatStallSeconds", "CombatStallSeconds", DEFAULT_CONFIG.combatStallSeconds)),
        mapDeviceStallSeconds: Number(pickField(raw, "mapDeviceStallSeconds", "MapDeviceStallSeconds", DEFAULT_CONFIG.mapDeviceStallSeconds)),
        loopBreakerWindowMinutes: Number(pickField(raw, "loopBreakerWindowMinutes", "LoopBreakerWindowMinutes", DEFAULT_CONFIG.loopBreakerWindowMinutes)),
        maxCrashesInWindow: Number(pickField(raw, "maxCrashesInWindow", "MaxCrashesInWindow", DEFAULT_CONFIG.maxCrashesInWindow)),
        maxDeathsInWindow: Number(pickField(raw, "maxDeathsInWindow", "MaxDeathsInWindow", DEFAULT_CONFIG.maxDeathsInWindow)),
      });
    } catch {
      setEndpointMissing(true);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    loadConfig();
  }, [loadConfig]);

  const validationError = (() => {
    if (!form.mcpEvalBaseUrl.trim().startsWith("http://") && !form.mcpEvalBaseUrl.trim().startsWith("https://")) {
      return "McpEvalBaseUrl must start with http:// or https://";
    }
    if (!Number.isFinite(form.supervisorPort) || form.supervisorPort < 1024 || form.supervisorPort > 65535) {
      return "SupervisorPort must be between 1024 and 65535";
    }
    if (form.pollIntervalSeconds < 1 || form.stuckThresholdSeconds < 5) {
      return "PollIntervalSeconds must be >= 1 and StuckThresholdSeconds >= 5";
    }
    return null;
  })();

  const handleSave = async () => {
    if (validationError) {
      onNotify(validationError);
      return;
    }
    setSaving(true);
    setErrorMsg(null);
    try {
      const payload = {
        ...form,
        dpb2CliArguments: form.dpbLaunchArgs,
      };
      const res = await fetch("/api/config", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(payload),
      });
      if (res.status === 404 || res.status === 405) {
        setEndpointMissing(true);
        onNotify("Running Dpb2Supervisor.App.exe does not expose POST /api/config yet.");
        return;
      }
      if (!res.ok) {
        const txt = await res.text();
        setErrorMsg(txt || `POST /api/config failed (${res.status})`);
        onNotify("Failed to save configuration.");
        return;
      }
      setEndpointMissing(false);
      onNotify("Supervisor configuration saved.");
    } catch {
      onNotify("Failed to reach /api/config.");
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="space-y-5">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h1 className="font-[family-name:var(--font-display)] text-[1.375rem] font-semibold tracking-[0.02em] text-[var(--text-primary)]">
            Supervisor Config Editor
          </h1>
          <p className="text-xs text-[var(--text-muted)]">
            Live SupervisorConfig settings via GET / POST /api/config
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <Badge tone={endpointMissing ? "warn" : loading ? "ghost" : "ok"}>
            {endpointMissing ? "Fallback Schema" : loading ? "Loading..." : "Live Config"}
          </Badge>
          <Button size="sm" tone="ghost" onClick={loadConfig} disabled={loading}>
            <RefreshCw className="h-3.5 w-3.5" />
            Reload
          </Button>
          <Button
            size="sm"
            tone="gold"
            onClick={handleSave}
            disabled={saving || Boolean(validationError)}
          >
            <Save className="h-3.5 w-3.5" />
            {saving ? "Saving..." : "Save Config"}
          </Button>
        </div>
      </div>

      {endpointMissing && (
        <Card className="border-[rgba(245,158,11,0.28)] bg-[var(--accent-amber-soft)] p-4">
          <div className="flex items-start gap-3">
            <ShieldAlert className="mt-0.5 h-5 w-5 shrink-0 text-[var(--accent-amber)]" />
            <div className="space-y-1 text-xs">
              <div className="text-sm font-semibold text-[var(--text-primary)]">
                /api/config Endpoint Not Exposed Yet
              </div>
              <p className="leading-relaxed text-[var(--text-secondary)]">
                The currently running <code className="font-mono">Dpb2Supervisor.App.exe</code> instance
                does not expose <code className="font-mono">/api/config</code> yet. Rebuild and restart
                the supervisor stack to enable live persistence; default schema values are shown below.
              </p>
            </div>
          </div>
        </Card>
      )}

      {(validationError || errorMsg) && (
        <Card className="border-[rgba(225,29,72,0.3)] bg-[var(--accent-crimson-soft)] p-3 text-xs text-[var(--accent-crimson)]">
          {validationError || errorMsg}
        </Card>
      )}

      <div className="grid grid-cols-1 gap-4 lg:grid-cols-2">
        {/* Core & Launch Settings */}
        <Card>
          <CardHeader
            title={
              <span className="flex items-center gap-2">
                <Settings className="h-4 w-4 text-[var(--accent-gold)]" />
                Runtime &amp; Launch Arguments
              </span>
            }
          />

          <div className="space-y-3.5">
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-3">
              <label className="flex cursor-pointer items-center justify-between rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] px-3 py-2.5">
                <span className="text-xs font-medium text-[var(--text-primary)]">AutoStartBot</span>
                <input
                  type="checkbox"
                  checked={form.autoStartBot}
                  onChange={(e) => setForm({ ...form, autoStartBot: e.target.checked })}
                  className="h-4 w-4 accent-[var(--accent-gold)]"
                />
              </label>
              <label className="flex cursor-pointer items-center justify-between rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] px-3 py-2.5">
                <span className="text-xs font-medium text-[var(--text-primary)]">PauseAutoHealing</span>
                <input
                  type="checkbox"
                  checked={form.pauseAutoHealing}
                  onChange={(e) => setForm({ ...form, pauseAutoHealing: e.target.checked })}
                  className="h-4 w-4 accent-[var(--accent-amber)]"
                />
              </label>
              <label
                className="flex cursor-pointer items-center justify-between rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] px-3 py-2.5"
                title="Disabled by default to preserve GGG /api/trade2 3-hour search quota"
              >
                <span className="text-xs font-medium text-[var(--text-primary)]">AutoLaunchMarketApp</span>
                <input
                  type="checkbox"
                  checked={form.autoLaunchMarketApp}
                  onChange={(e) => setForm({ ...form, autoLaunchMarketApp: e.target.checked })}
                  className="h-4 w-4 accent-[var(--accent-gold)]"
                />
              </label>
            </div>

            <div className="grid grid-cols-1 gap-3 sm:grid-cols-3">
              <div className="sm:col-span-2">
                <label className="mb-1 block text-[0.68rem] font-semibold uppercase tracking-wider text-[var(--text-muted)]">
                  McpEvalBaseUrl
                </label>
                <input
                  type="text"
                  value={form.mcpEvalBaseUrl}
                  onChange={(e) => setForm({ ...form, mcpEvalBaseUrl: e.target.value })}
                  className="w-full rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] px-3 py-1.5 font-mono text-xs text-[var(--text-primary)]"
                />
              </div>
              <div>
                <label className="mb-1 block text-[0.68rem] font-semibold uppercase tracking-wider text-[var(--text-muted)]">
                  SupervisorPort
                </label>
                <input
                  type="number"
                  value={form.supervisorPort}
                  onChange={(e) => setForm({ ...form, supervisorPort: Number(e.target.value) })}
                  className="w-full rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] px-3 py-1.5 font-mono text-xs text-[var(--text-primary)]"
                />
              </div>
            </div>

            <div>
              <label className="mb-1 block text-[0.68rem] font-semibold uppercase tracking-wider text-[var(--text-muted)]">
                PoeLaunchArgs
              </label>
              <input
                type="text"
                value={form.poeLaunchArgs}
                onChange={(e) => setForm({ ...form, poeLaunchArgs: e.target.value })}
                placeholder="Optional PathOfExile.exe launch flags"
                className="w-full rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] px-3 py-1.5 font-mono text-xs text-[var(--text-primary)] placeholder:text-[var(--text-muted)]"
              />
            </div>

            <div>
              <label className="mb-1 block text-[0.68rem] font-semibold uppercase tracking-wider text-[var(--text-muted)]">
                DpbLaunchArgs (Dpb2CliArguments)
              </label>
              <input
                type="text"
                value={form.dpbLaunchArgs}
                onChange={(e) => setForm({ ...form, dpbLaunchArgs: e.target.value })}
                className="w-full rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] px-3 py-1.5 font-mono text-xs text-[var(--text-primary)]"
              />
            </div>

            <div>
              <label className="mb-1 block text-[0.68rem] font-semibold uppercase tracking-wider text-[var(--text-muted)]">
                Poe2ExePath
              </label>
              <input
                type="text"
                value={form.poe2ExePath}
                onChange={(e) => setForm({ ...form, poe2ExePath: e.target.value })}
                className="w-full rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] px-3 py-1.5 font-mono text-xs text-[var(--text-primary)]"
              />
            </div>

            <div>
              <label className="mb-1 block text-[0.68rem] font-semibold uppercase tracking-wider text-[var(--text-muted)]">
                Dpb2Dir
              </label>
              <input
                type="text"
                value={form.dpb2Dir}
                onChange={(e) => setForm({ ...form, dpb2Dir: e.target.value })}
                className="w-full rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] px-3 py-1.5 font-mono text-xs text-[var(--text-primary)]"
              />
            </div>

            <div>
              <label className="mb-1 block text-[0.68rem] font-semibold uppercase tracking-wider text-[var(--text-muted)]">
                MarketAppExePath
              </label>
              <input
                type="text"
                value={form.marketAppExePath}
                onChange={(e) => setForm({ ...form, marketAppExePath: e.target.value })}
                placeholder="Optional ForbiddenRitesMarketApp.exe path (auto-launched)"
                className="w-full rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] px-3 py-1.5 font-mono text-xs text-[var(--text-primary)] placeholder:text-[var(--text-muted)]"
              />
            </div>
          </div>
        </Card>

        {/* Watchdog Thresholds & Loop Breaker */}
        <Card>
          <CardHeader
            title="Watchdog Thresholds &amp; Loop Breaker"
            subtitle={<span className="text-xs text-[var(--text-muted)]">Seconds / Window Limits</span>}
          />

          <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
            {(
              [
                ["PollIntervalSeconds", "pollIntervalSeconds"],
                ["StuckThresholdSeconds", "stuckThresholdSeconds"],
                ["TownIdleStallSeconds", "townIdleStallSeconds"],
                ["CombatStallSeconds", "combatStallSeconds"],
                ["MapDeviceStallSeconds", "mapDeviceStallSeconds"],
                ["LoopBreakerWindowMinutes", "loopBreakerWindowMinutes"],
                ["MaxCrashesInWindow", "maxCrashesInWindow"],
                ["MaxDeathsInWindow", "maxDeathsInWindow"],
              ] as const
            ).map(([label, key]) => (
              <div key={key}>
                <label className="mb-1 block text-[0.68rem] font-semibold uppercase tracking-wider text-[var(--text-muted)]">
                  {label}
                </label>
                <input
                  type="number"
                  value={form[key]}
                  onChange={(e) => setForm({ ...form, [key]: Number(e.target.value) })}
                  className="w-full rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] px-3 py-1.5 font-mono text-xs tabular-nums text-[var(--text-primary)]"
                />
              </div>
            ))}
          </div>
        </Card>
      </div>
    </div>
  );
}

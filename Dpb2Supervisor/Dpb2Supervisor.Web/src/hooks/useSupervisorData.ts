import { useCallback, useEffect, useRef, useState } from "react";
import * as signalR from "@microsoft/signalr";
import type {
  LearnerStats,
  MarketBridgeStatus,
  ScheduleStatus,
  SupervisorIncident,
  SupervisorStatus,
} from "@/types/supervisor";

export function useSupervisorData() {
  const [connected, setConnected] = useState<"connecting" | "live" | "disconnected">("connecting");
  const [status, setStatus] = useState<SupervisorStatus | null>(null);
  const [schedule, setSchedule] = useState<ScheduleStatus | null>(null);
  const [incidents, setIncidents] = useState<SupervisorIncident[]>([]);
  const [learner, setLearner] = useState<LearnerStats | null>(null);
  const [market, setMarket] = useState<MarketBridgeStatus | null>(null);
  const [logs, setLogs] = useState<string[]>([]);
  const [toast, setToast] = useState<string>("");
  const toastTimer = useRef<number | undefined>(undefined);

  const notify = useCallback((msg: string) => {
    setToast(msg);
    if (toastTimer.current) window.clearTimeout(toastTimer.current);
    toastTimer.current = window.setTimeout(() => setToast(""), 3800);
  }, []);

  const fetchIncidents = useCallback(async () => {
    try {
      const res = await fetch("/api/incidents");
      if (res.ok) setIncidents(await res.json());
    } catch {
      /* ignore transient fetch failure */
    }
  }, []);

  const refreshLearner = useCallback(async (manual = false) => {
    try {
      const res = await fetch("/api/learner");
      if (res.ok) {
        setLearner(await res.json());
        if (manual) notify("Refreshed learner telemetry.");
      }
    } catch {
      /* ignore */
    }
  }, [notify]);

  const refreshMarket = useCallback(async () => {
    try {
      const res = await fetch("/api/market-summary");
      if (res.ok) {
        setMarket(await res.json());
      } else {
        setMarket({ available: false });
      }
    } catch {
      setMarket({ available: false });
    }
  }, []);

  useEffect(() => {
    let active = true;

    async function bootstrap() {
      try {
        const [stRes, incRes, logRes, schedRes, lrnRes] = await Promise.all([
          fetch("/api/status"),
          fetch("/api/incidents"),
          fetch("/api/logs/tail"),
          fetch("/api/schedule"),
          fetch("/api/learner"),
        ]);

        if (!active) return;
        if (stRes.ok) setStatus(await stRes.json());
        if (incRes.ok) setIncidents(await incRes.json());
        if (logRes.ok) {
          const lines: string[] = await logRes.json();
          setLogs(lines.slice(-500));
        }
        if (schedRes.ok) setSchedule(await schedRes.json());
        if (lrnRes.ok) setLearner(await lrnRes.json());
      } catch {
        if (active) setConnected("disconnected");
      }
    }

    bootstrap();
    refreshMarket();

    const lrnInterval = window.setInterval(() => refreshLearner(false), 15000);
    const mktInterval = window.setInterval(() => refreshMarket(), 20000);

    const conn = new signalR.HubConnectionBuilder()
      .withUrl("/hub/telemetry")
      .withAutomaticReconnect()
      .build();

    conn.on("StatusUpdated", (s: SupervisorStatus) => active && setStatus(s));
    conn.on("ScheduleUpdated", (s: ScheduleStatus) => active && setSchedule(s));
    conn.on("LogsAppended", (lines: string[]) => {
      if (!active || !Array.isArray(lines) || lines.length === 0) return;
      setLogs((prev) => [...prev, ...lines].slice(-500));
    });
    conn.on("IncidentRecorded", () => {
      if (active) fetchIncidents();
    });

    conn
      .start()
      .then(() => active && setConnected("live"))
      .catch(() => active && setConnected("disconnected"));

    conn.onreconnecting(() => active && setConnected("connecting"));
    conn.onreconnected(() => active && setConnected("live"));
    conn.onclose(() => active && setConnected("disconnected"));

    return () => {
      active = false;
      window.clearInterval(lrnInterval);
      window.clearInterval(mktInterval);
      if (toastTimer.current) window.clearTimeout(toastTimer.current);
      conn.stop().catch(() => {});
    };
  }, [fetchIncidents, refreshLearner, refreshMarket]);

  const sendControl = useCallback(async (action: string) => {
    try {
      const res = await fetch(`/api/control/${action}`, { method: "POST" });
      const data = await res.json();
      notify(data.message || `Executed ${action}`);
    } catch {
      notify(`Failed to execute ${action}`);
    }
  }, [notify]);

  const resetSession = useCallback(async () => {
    try {
      const res = await fetch("/api/session/reset", { method: "POST" });
      const data = await res.json();
      notify(data.message || "Session reset.");
    } catch {
      notify("Failed to reset session.");
    }
  }, [notify]);

  const setScheduleOverride = useCallback(async (mode: string) => {
    try {
      const res = await fetch("/api/schedule/override", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ mode }),
      });
      if (res.ok) {
        setSchedule(await res.json());
        notify(`Schedule mode: ${mode}`);
      }
    } catch {
      notify("Failed to update schedule mode.");
    }
  }, [notify]);

  const rerollSchedule = useCallback(async () => {
    try {
      const res = await fetch("/api/schedule/reroll", { method: "POST" });
      if (res.ok) {
        setSchedule(await res.json());
        notify("Schedule rerolled for today.");
      }
    } catch {
      notify("Failed to reroll schedule.");
    }
  }, [notify]);

  const clearIncidents = useCallback(async (category: string) => {
    try {
      const res = await fetch(`/api/incidents/clear?category=${encodeURIComponent(category)}`, { method: "POST" });
      if (!res.ok) {
        notify(`Failed to clear incidents (HTTP ${res.status}).`);
        return;
      }
      await fetchIncidents();
      notify(category === "all" ? "Cleared all incidents." : "Cleared auto-handled incidents.");
    } catch {
      notify("Failed to clear incidents.");
    }
  }, [fetchIncidents, notify]);

  const dismissIncident = useCallback(async (id: string) => {
    try {
      const res = await fetch(`/api/incidents/${encodeURIComponent(id)}`, { method: "DELETE" });
      if (!res.ok) {
        notify(`Failed to dismiss incident (HTTP ${res.status}).`);
        return;
      }
      await fetchIncidents();
    } catch {
      notify("Failed to dismiss incident.");
    }
  }, [fetchIncidents, notify]);

  const copyIncidentPrompt = useCallback(async (id: string) => {
    try {
      const res = await fetch(`/api/incidents/${encodeURIComponent(id)}/prompt`);
      if (!res.ok) {
        notify(`Failed to load incident prompt (HTTP ${res.status}).`);
        return;
      }
      const text = await res.text();
      await navigator.clipboard.writeText(text);
      notify("Copied incident report for Antigravity!");
    } catch {
      notify("Failed to copy incident prompt.");
    }
  }, [notify]);

  const clearLogs = useCallback(() => setLogs([]), []);

  return {
    connected,
    status,
    schedule,
    incidents,
    learner,
    market,
    logs,
    toast,
    notify,
    sendControl,
    resetSession,
    setScheduleOverride,
    rerollSchedule,
    clearIncidents,
    dismissIncident,
    copyIncidentPrompt,
    refreshLearner,
    refreshMarket,
    clearLogs,
  };
}

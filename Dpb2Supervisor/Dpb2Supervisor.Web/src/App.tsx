import { Component, useCallback, useEffect, useState, type ErrorInfo, type ReactNode } from "react";
import { LayoutShell } from "@/components/LayoutShell";
import { useSupervisorData } from "@/hooks/useSupervisorData";
import { CoPilotPage } from "@/pages/CoPilotPage";
import { ConfigPage } from "@/pages/ConfigPage";
import { IncidentsPage } from "@/pages/IncidentsPage";
import { LearningPage } from "@/pages/LearningPage";
import { LiveRadarPage } from "@/pages/LiveRadarPage";
import { LogsPage } from "@/pages/LogsPage";
import { MarketBuildPage } from "@/pages/MarketBuildPage";
import { OrchestratorPage } from "@/pages/OrchestratorPage";
import { OverviewPage } from "@/pages/OverviewPage";
import { PerformancePage } from "@/pages/PerformancePage";
import { RegexPage } from "@/pages/RegexPage";
import { SchedulePage } from "@/pages/SchedulePage";
import type { PageId } from "@/types/supervisor";

const VALID_PAGES: PageId[] = [
  "overview",
  "orchestrator",
  "radar",
  "schedule",
  "performance",
  "incidents",
  "logs",
  "market",
  "learning",
  "copilot",
  "regex",
  "config",
];

class PageErrorBoundary extends Component<
  { children: ReactNode },
  { hasError: boolean; message: string }
> {
  state = { hasError: false, message: "" };

  static getDerivedStateFromError(error: Error) {
    return { hasError: true, message: error?.message || "Unexpected rendering error." };
  }

  componentDidCatch(error: Error, info: ErrorInfo) {
    console.error("Dashboard render error:", error, info);
  }

  render() {
    if (this.state.hasError) {
      return (
        <div className="rounded-xl border border-[rgba(239,68,68,0.35)] bg-[var(--accent-crimson-soft)] p-6 text-center">
          <h2 className="text-base font-semibold text-[var(--text-primary)]">
            Something went wrong rendering this view
          </h2>
          <p className="mt-2 font-mono text-xs text-[var(--text-secondary)]">
            {this.state.message}
          </p>
          <button
            type="button"
            onClick={() => window.location.reload()}
            className="mt-4 cursor-pointer rounded-lg border border-[rgba(212,175,55,0.45)] bg-[var(--bg-elevated)] px-4 py-1.5 text-xs font-semibold text-[var(--accent-gold)]"
          >
            Reload Dashboard
          </button>
        </div>
      );
    }
    return this.props.children;
  }
}

function parseHash(): PageId {
  const raw = window.location.hash.replace(/^#/, "").toLowerCase() as PageId;
  return VALID_PAGES.includes(raw) ? raw : "overview";
}

export function App() {
  const [page, setPage] = useState<PageId>(parseHash);
  const data = useSupervisorData();

  useEffect(() => {
    const onHash = () => setPage(parseHash());
    window.addEventListener("hashchange", onHash);
    return () => window.removeEventListener("hashchange", onHash);
  }, []);

  const navigate = useCallback((next: PageId) => {
    if (window.location.hash !== `#${next}`) {
      window.location.hash = `#${next}`;
    } else {
      setPage(next);
    }
  }, []);

  return (
    <LayoutShell
      activePage={page}
      onNavigate={navigate}
      connected={data.connected}
      status={data.status}
      schedule={data.schedule}
      incidents={data.incidents}
      toast={data.toast}
      onControl={data.sendControl}
    >
      <PageErrorBoundary key={page}>
      {page === "overview" && (
        <OverviewPage
          status={data.status}
          schedule={data.schedule}
          incidents={data.incidents}
          learner={data.learner}
          logs={data.logs}
          onNavigate={navigate}
        />
      )}
      {page === "orchestrator" && <OrchestratorPage onNotify={data.notify} />}
      {page === "radar" && <LiveRadarPage active={page === "radar"} />}
      {page === "schedule" && (
        <SchedulePage
          schedule={data.schedule}
          onSetOverride={data.setScheduleOverride}
          onReroll={data.rerollSchedule}
        />
      )}
      {page === "performance" && (
        <PerformancePage status={data.status} onResetSession={data.resetSession} />
      )}
      {page === "incidents" && (
        <IncidentsPage
          incidents={data.incidents}
          onClearIncidents={data.clearIncidents}
          onDismissIncident={data.dismissIncident}
          onCopyPrompt={data.copyIncidentPrompt}
        />
      )}
      {page === "logs" && <LogsPage logs={data.logs} onClearLogs={data.clearLogs} />}
      {page === "market" && (
        <MarketBuildPage
          status={data.status}
          market={data.market}
          onRefreshMarket={data.refreshMarket}
        />
      )}
      {page === "learning" && (
        <LearningPage learner={data.learner} onRefresh={data.refreshLearner} />
      )}
      {page === "copilot" && <CoPilotPage status={data.status} onNotify={data.notify} />}
      {page === "regex" && <RegexPage onNotify={data.notify} />}
      {page === "config" && <ConfigPage onNotify={data.notify} />}
      </PageErrorBoundary>
    </LayoutShell>
  );
}

export default App;

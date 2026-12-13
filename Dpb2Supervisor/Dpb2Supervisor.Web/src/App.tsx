import { useCallback, useEffect, useState } from "react";
import { LayoutShell } from "@/components/LayoutShell";
import { useSupervisorData } from "@/hooks/useSupervisorData";
import { CoPilotPage } from "@/pages/CoPilotPage";
import { ConfigPage } from "@/pages/ConfigPage";
import { IncidentsPage } from "@/pages/IncidentsPage";
import { LearningPage } from "@/pages/LearningPage";
import { LiveRadarPage } from "@/pages/LiveRadarPage";
import { LogsPage } from "@/pages/LogsPage";
import { MarketBuildPage } from "@/pages/MarketBuildPage";
import { OverviewPage } from "@/pages/OverviewPage";
import { PerformancePage } from "@/pages/PerformancePage";
import { RegexPage } from "@/pages/RegexPage";
import { SchedulePage } from "@/pages/SchedulePage";
import type { PageId } from "@/types/supervisor";

const VALID_PAGES: PageId[] = [
  "overview",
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
    </LayoutShell>
  );
}

export default App;

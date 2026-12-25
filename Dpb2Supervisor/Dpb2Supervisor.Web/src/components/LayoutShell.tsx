import React, { useState } from "react";
import {
  Activity,
  AlertTriangle,
  Brain,
  CalendarClock,
  ChevronLeft,
  ChevronRight,
  Coins,
  Filter,
  Gamepad2,
  Menu,
  Play,
  Radar,
  RotateCcw,
  ScrollText,
  Server,
  Settings,
  ShieldCheck,
  Square,
  TrendingUp,
  X,
} from "lucide-react";
import { Badge, Button } from "@/components/ui";
import { cn } from "@/lib/utils";
import type { PageId, ScheduleStatus, SupervisorIncident, SupervisorStatus } from "@/types/supervisor";

interface NavGroup {
  label: string;
  items: Array<{
    id: PageId;
    label: string;
    icon: React.ComponentType<{ className?: string }>;
  }>;
}

const NAV_GROUPS: NavGroup[] = [
  {
    label: "Monitor",
    items: [
      { id: "overview", label: "Overview", icon: Activity },
      { id: "orchestrator", label: "Orchestrator", icon: Server },
      { id: "radar", label: "Live Radar", icon: Radar },
      { id: "schedule", label: "Schedule", icon: CalendarClock },
      { id: "performance", label: "Performance", icon: TrendingUp },
      { id: "incidents", label: "Incidents", icon: AlertTriangle },
      { id: "logs", label: "Live Logs", icon: ScrollText },
    ],
  },
  {
    label: "Economy & Build",
    items: [
      { id: "market", label: "Market & Build", icon: Coins },
      { id: "learning", label: "Learning", icon: Brain },
    ],
  },
  {
    label: "Tools & Control",
    items: [
      { id: "copilot", label: "Co-Pilot HUD", icon: Gamepad2 },
      { id: "regex", label: "Regex Helper", icon: Filter },
      { id: "config", label: "Config Editor", icon: Settings },
    ],
  },
];

export function LayoutShell({
  activePage,
  onNavigate,
  connected,
  status,
  schedule,
  incidents,
  toast,
  onControl,
  children,
}: {
  activePage: PageId;
  onNavigate: (page: PageId) => void;
  connected: "connecting" | "live" | "disconnected";
  status: SupervisorStatus | null;
  schedule: ScheduleStatus | null;
  incidents: SupervisorIncident[];
  toast: string;
  onControl: (action: string) => void;
  children: React.ReactNode;
}) {
  const [collapsed, setCollapsed] = useState(false);
  const [mobileOpen, setMobileOpen] = useState(false);

  const majorCount = incidents.filter((i) => i.category === "MajorIssue").length;
  const pageTitle =
    NAV_GROUPS.flatMap((g) => g.items).find((i) => i.id === activePage)?.label ?? "Overview";

  const connBadge =
    connected === "live" ? (
      <Badge tone="ok">
        <span className="h-1.5 w-1.5 rounded-full bg-[var(--accent-emerald)] shadow-[0_0_6px_var(--accent-emerald)]" />
        Live
      </Badge>
    ) : connected === "connecting" ? (
      <Badge tone="warn">Connecting...</Badge>
    ) : (
      <Badge tone="err">Disconnected</Badge>
    );

  const SidebarContent = ({ isMobile = false }: { isMobile?: boolean }) => (
    <div className="flex h-full flex-col">
      <div className="flex h-14 items-center justify-between border-b border-[var(--border-muted)] px-3.5">
        <div className="flex items-center gap-2.5 overflow-hidden">
          <img
            src="/logo.png"
            alt="DPB2 Supervisor"
            className="h-8 w-8 shrink-0 rounded-lg border border-[rgba(212,175,55,0.45)] object-cover shadow-[0_0_16px_rgba(212,175,55,0.18)]"
          />
          {(!collapsed || isMobile) && (
            <div className="min-w-0">
              <div
                className="truncate text-sm font-bold tracking-wider text-[var(--text-primary)]"
                style={{ fontFamily: "var(--font-display)" }}
              >
                DPB2
              </div>
              <div className="truncate text-[0.65rem] uppercase tracking-widest text-[var(--accent-gold)]">
                Supervisor
              </div>
            </div>
          )}
        </div>
        {isMobile ? (
          <button
            onClick={() => setMobileOpen(false)}
            className="rounded-lg p-1.5 text-[var(--text-muted)] hover:bg-white/[0.06] hover:text-[var(--text-primary)]"
            aria-label="Close navigation menu"
          >
            <X className="h-4 w-4" />
          </button>
        ) : (
          <button
            onClick={() => setCollapsed((c) => !c)}
            className="rounded-lg p-1.5 text-[var(--text-muted)] hover:bg-white/[0.06] hover:text-[var(--text-primary)]"
            aria-label={collapsed ? "Expand sidebar" : "Collapse sidebar"}
          >
            {collapsed ? <ChevronRight className="h-4 w-4" /> : <ChevronLeft className="h-4 w-4" />}
          </button>
        )}
      </div>

      <nav className="flex-1 space-y-5 overflow-y-auto px-2.5 py-4" aria-label="Main navigation">
        {NAV_GROUPS.map((group) => (
          <div key={group.label}>
            {(!collapsed || isMobile) && (
              <div className="mb-1.5 px-2.5 text-[0.65rem] font-semibold uppercase tracking-widest text-[var(--text-muted)]">
                {group.label}
              </div>
            )}
            <div className="space-y-1">
              {group.items.map((item) => {
                const Icon = item.icon;
                const active = activePage === item.id;
                return (
                  <button
                    key={item.id}
                    onClick={() => {
                      onNavigate(item.id);
                      if (isMobile) setMobileOpen(false);
                    }}
                    title={collapsed && !isMobile ? item.label : undefined}
                    className={cn(
                      "flex w-full cursor-pointer items-center gap-2.5 rounded-lg px-2.5 py-2 text-left text-[0.82rem] font-medium transition-[background-color,color,border-color] duration-150",
                      active
                        ? "border border-[rgba(212,175,55,0.35)] bg-[var(--accent-gold-soft)] text-[var(--text-primary)]"
                        : "border border-transparent text-[var(--text-secondary)] hover:bg-white/[0.05] hover:text-[var(--text-primary)]",
                      collapsed && !isMobile && "justify-center px-0"
                    )}
                  >
                    <Icon
                      className={cn(
                        "h-4 w-4 shrink-0",
                        active ? "text-[var(--accent-gold)]" : "text-[var(--text-muted)]"
                      )}
                    />
                    {(!collapsed || isMobile) && (
                      <span className="flex-1 truncate">{item.label}</span>
                    )}
                    {(!collapsed || isMobile) && item.id === "incidents" && incidents.length > 0 && (
                      <span
                        className={cn(
                          "rounded-full px-1.5 py-0.5 font-mono text-[0.68rem] font-semibold",
                          majorCount > 0
                            ? "bg-[var(--accent-crimson-soft)] text-[var(--accent-crimson)]"
                            : "bg-white/10 text-[var(--text-secondary)]"
                        )}
                      >
                        {incidents.length}
                      </span>
                    )}
                    {(!collapsed || isMobile) && item.id === "schedule" && schedule && (
                      <span
                        className={cn(
                          "h-2 w-2 rounded-full",
                          schedule.state === "Playing"
                            ? "bg-[var(--accent-emerald)] shadow-[0_0_6px_var(--accent-emerald)]"
                            : schedule.state === "Break"
                            ? "bg-[var(--accent-amber)]"
                            : "bg-[var(--accent-crimson)]"
                        )}
                      />
                    )}
                  </button>
                );
              })}
            </div>
          </div>
        ))}
      </nav>

      {(!collapsed || isMobile) && (
        <div className="border-t border-[var(--border-muted)] p-3 text-[0.72rem] text-[var(--text-muted)]">
          <div className="flex items-center justify-between">
            <span>PoE2</span>
            <span className={status?.poeRunning ? "text-[var(--accent-emerald)]" : "text-[var(--accent-crimson)]"}>
              {status?.poeRunning ? "Running" : "Stopped"}
            </span>
          </div>
          <div className="mt-1 flex items-center justify-between">
            <span>DPB2</span>
            <span className={status?.dpbRunning ? "text-[var(--accent-emerald)]" : "text-[var(--accent-crimson)]"}>
              {status?.dpbRunning ? "Running" : "Stopped"}
            </span>
          </div>
        </div>
      )}
    </div>
  );

  return (
    <div className="flex min-h-screen bg-[var(--bg-canvas)] text-[var(--text-primary)]">
      {/* Desktop Sidebar */}
      <aside
        className={cn(
          "hidden shrink-0 border-r border-[var(--border-subtle)] bg-[var(--bg-surface)] transition-[width] duration-200 lg:block",
          collapsed ? "w-[68px]" : "w-[236px]"
        )}
      >
        <div className="sticky top-0 h-screen">
          <SidebarContent />
        </div>
      </aside>

      {/* Mobile Drawer */}
      {mobileOpen && (
        <div className="fixed inset-0 z-50 flex lg:hidden">
          <div
            className="fixed inset-0 bg-black/70 backdrop-blur-xs"
            onClick={() => setMobileOpen(false)}
          />
          <aside className="relative z-10 h-full w-[250px] border-r border-[var(--border-subtle)] bg-[var(--bg-surface)]">
            <SidebarContent isMobile />
          </aside>
        </div>
      )}

      {/* Main Content Area */}
      <div className="flex min-w-0 flex-1 flex-col">
        <header className="sticky top-0 z-30 flex min-h-14 flex-wrap items-center justify-between gap-3 border-b border-[var(--border-subtle)] bg-[rgba(16,19,27,0.88)] px-4 py-2 backdrop-blur-md lg:px-6">
          <div className="flex items-center gap-3">
            <button
              onClick={() => setMobileOpen(true)}
              className="rounded-lg border border-[var(--border-muted)] p-1.5 text-[var(--text-secondary)] hover:bg-white/[0.06] lg:hidden"
              aria-label="Open navigation menu"
            >
              <Menu className="h-4 w-4" />
            </button>
            <h1
              className="text-base font-bold tracking-wide text-[var(--text-primary)] sm:text-lg"
              style={{ fontFamily: "var(--font-display)" }}
            >
              {pageTitle}
            </h1>
            {connBadge}
          </div>

          <div className="flex flex-wrap items-center gap-2">
            <div className="flex items-center gap-1.5 sm:border-r sm:border-[var(--border-muted)] sm:pr-2">
              <Button tone="emerald" size="sm" onClick={() => onControl("start")}>
                <Play className="h-3.5 w-3.5" /> Start Bot
              </Button>
              <Button tone="amber" size="sm" onClick={() => onControl("stop")}>
                <Square className="h-3.5 w-3.5" /> Stop
              </Button>
            </div>
            <div className="flex items-center gap-1.5">
              <Button tone="primary" size="sm" onClick={() => onControl("restart-dpb2")}>
                <RotateCcw className="h-3.5 w-3.5" /> Restart DPB2
              </Button>
              <Button
                tone="crimson"
                size="sm"
                onClick={() => {
                  if (window.confirm("Restart both PathOfExile.exe and DreamPoeBot.exe?")) {
                    onControl("restart-all");
                  }
                }}
              >
                Restart All
              </Button>
              <Button
                tone={status?.autoHealingPaused ? "amber" : "ghost"}
                size="sm"
                onClick={() => onControl(status?.autoHealingPaused ? "resume" : "pause")}
              >
                <ShieldCheck className="h-3.5 w-3.5" />
                {status?.autoHealingPaused ? "Resume Heal" : "Pause Heal"}
              </Button>
            </div>
          </div>
        </header>

        <main className="mx-auto w-full max-w-[1600px] flex-1 p-4 lg:p-6">{children}</main>
      </div>

      {/* Floating Toast */}
      {toast && (
        <div
          role="status"
          aria-live="polite"
          className="fixed right-5 bottom-5 z-50 rounded-lg border border-[rgba(212,175,55,0.45)] bg-[var(--bg-elevated)] px-4 py-2.5 text-xs font-semibold text-[var(--accent-gold)] shadow-[0_12px_32px_rgba(0,0,0,0.6)]"
        >
          {toast}
        </div>
      )}
    </div>
  );
}

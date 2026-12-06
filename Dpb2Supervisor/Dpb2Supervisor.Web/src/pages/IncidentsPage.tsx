import { useMemo, useState } from "react";
import {
  CheckCircle2,
  ChevronDown,
  ChevronUp,
  Copy,
  Search,
  ShieldAlert,
  Trash2,
  Wrench,
  X,
} from "lucide-react";
import { Badge, Button, Card, CardHeader } from "@/components/ui";
import { fmtUkTime } from "@/lib/format";
import type { SupervisorIncident } from "@/types/supervisor";

interface IncidentsPageProps {
  incidents: SupervisorIncident[];
  onClearIncidents: (category: string) => void | Promise<void>;
  onDismissIncident: (id: string) => void | Promise<void>;
  onCopyPrompt: (id: string) => void | Promise<void>;
}

type FilterTab = "all" | "MajorIssue" | "Improvement" | "AutoHandled";

function categoryMeta(category: string) {
  if (category === "MajorIssue") {
    return {
      label: "Major Issue",
      tone: "err" as const,
      borderVar: "var(--accent-crimson)",
    };
  }
  if (category === "Improvement") {
    return {
      label: "Improvement",
      tone: "warn" as const,
      borderVar: "var(--accent-amber)",
    };
  }
  return {
    label: "Auto-Handled",
    tone: "ok" as const,
    borderVar: "var(--accent-emerald)",
  };
}

export function IncidentsPage({
  incidents,
  onClearIncidents,
  onDismissIncident,
  onCopyPrompt,
}: IncidentsPageProps) {
  const [tab, setTab] = useState<FilterTab>("all");
  const [query, setQuery] = useState("");
  const [expanded, setExpanded] = useState<Record<string, boolean>>({});

  const counts = useMemo(() => {
    let major = 0;
    let improvement = 0;
    let auto = 0;
    for (const inc of incidents) {
      if (inc.category === "MajorIssue") major++;
      else if (inc.category === "Improvement") improvement++;
      else if (inc.category === "AutoHandled") auto++;
    }
    return { all: incidents.length, major, improvement, auto };
  }, [incidents]);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    return incidents.filter((inc) => {
      if (tab !== "all" && inc.category !== tab) return false;
      if (!q) return true;
      const haystack = [
        inc.summary,
        inc.kind,
        inc.actionTaken,
        inc.whatFound,
        inc.whatSupervisorDid,
        inc.whatNeedsToBeDone,
      ]
        .filter(Boolean)
        .join(" ")
        .toLowerCase();
      return haystack.includes(q);
    });
  }, [incidents, tab, query]);

  const toggleDetails = (id: string) => {
    setExpanded((prev) => ({ ...prev, [id]: !prev[id] }));
  };

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader
          title={
            <span className="flex items-center gap-2">
              <ShieldAlert className="h-4 w-4 text-[var(--accent-crimson)]" />
              Supervisor Incidents &amp; Diagnostics
            </span>
          }
          right={
            <div className="flex flex-wrap items-center gap-2">
              <Button
                size="sm"
                tone="ghost"
                disabled={counts.auto === 0}
                onClick={() => onClearIncidents("AutoHandled")}
              >
                <CheckCircle2 className="h-3.5 w-3.5" />
                Clear Auto-Handled
              </Button>
              <Button
                size="sm"
                tone="crimson"
                disabled={incidents.length === 0}
                onClick={() => onClearIncidents("all")}
              >
                <Trash2 className="h-3.5 w-3.5" />
                Clear All
              </Button>
            </div>
          }
        />

        {/* Search & Filter Tabs */}
        <div className="flex flex-col gap-3 md:flex-row md:items-center md:justify-between">
          <div className="flex flex-wrap gap-1.5">
            {(
              [
                ["all", `All (${counts.all})`],
                ["MajorIssue", `Major Issues (${counts.major})`],
                ["Improvement", `Improvements (${counts.improvement})`],
                ["AutoHandled", `Auto-Handled (${counts.auto})`],
              ] as Array<[FilterTab, string]>
            ).map(([key, label]) => (
              <Button
                key={key}
                size="sm"
                tone={tab === key ? "primary" : "ghost"}
                onClick={() => setTab(key)}
              >
                {label}
              </Button>
            ))}
          </div>

          <div className="relative w-full md:w-72">
            <Search className="pointer-events-none absolute top-1/2 left-2.5 h-3.5 w-3.5 -translate-y-1/2 text-[var(--text-muted)]" />
            <input
              type="text"
              value={query}
              onChange={(e) => setQuery(e.target.value)}
              placeholder="Search incidents..."
              aria-label="Search incidents"
              className="w-full rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] py-1.5 pr-3 pl-8 text-xs text-[var(--text-primary)] placeholder:text-[var(--text-muted)]"
            />
          </div>
        </div>
      </Card>

      {/* Incident Cards */}
      {filtered.length === 0 ? (
        <Card>
          <div className="py-8 text-center text-sm text-[var(--text-muted)]">
            {incidents.length === 0
              ? "No incidents recorded. Everything is running smoothly."
              : "No incidents match the current filter."}
          </div>
        </Card>
      ) : (
        <div className="space-y-3">
          {filtered.map((inc) => {
            const meta = categoryMeta(inc.category);
            const isOpen = !!expanded[inc.id];
            return (
              <div
                key={inc.id}
                className="rounded-xl border border-[var(--border-subtle)] border-l-4 bg-[var(--bg-surface)] p-4 shadow-[0_6px_24px_rgba(0,0,0,0.28)]"
                style={{ borderLeftColor: meta.borderVar }}
              >
                <div className="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
                  <div className="min-w-0 space-y-1.5">
                    <div className="flex flex-wrap items-center gap-2">
                      <Badge tone={meta.tone}>{meta.label}</Badge>
                      <Badge tone="ghost" className="font-mono">
                        {inc.kind}
                      </Badge>
                      <span className="font-mono text-xs tabular-nums text-[var(--text-muted)]">
                        {fmtUkTime(inc.timestampUtc)}
                      </span>
                    </div>
                    <h3 className="text-sm font-semibold text-[var(--text-primary)]">
                      {inc.summary}
                    </h3>
                    {inc.actionTaken && (
                      <p className="flex items-center gap-1.5 text-xs text-[var(--text-secondary)]">
                        <Wrench className="h-3.5 w-3.5 shrink-0 text-[var(--accent-gold)]" />
                        <span>{inc.actionTaken}</span>
                      </p>
                    )}
                  </div>

                  <div className="flex shrink-0 flex-wrap items-center gap-2">
                    <Button
                      size="sm"
                      tone="ghost"
                      onClick={() => toggleDetails(inc.id)}
                    >
                      {isOpen ? (
                        <ChevronUp className="h-3.5 w-3.5" />
                      ) : (
                        <ChevronDown className="h-3.5 w-3.5" />
                      )}
                      Details
                    </Button>
                    <Button
                      size="sm"
                      tone="gold"
                      onClick={() => onCopyPrompt(inc.id)}
                    >
                      <Copy className="h-3.5 w-3.5" />
                      Copy for Antigravity
                    </Button>
                    <Button
                      size="sm"
                      tone="ghost"
                      onClick={() => onDismissIncident(inc.id)}
                      aria-label="Dismiss incident"
                    >
                      <X className="h-3.5 w-3.5" />
                      Dismiss
                    </Button>
                  </div>
                </div>

                {isOpen && (
                  <div className="mt-4 space-y-3 border-t border-[var(--border-muted)] pt-3 text-xs">
                    {inc.whatFound && (
                      <div>
                        <div className="mb-1 font-semibold uppercase tracking-wider text-[var(--text-muted)]">
                          What Was Found
                        </div>
                        <p className="text-[var(--text-secondary)]">{inc.whatFound}</p>
                      </div>
                    )}
                    {inc.whatSupervisorDid && (
                      <div>
                        <div className="mb-1 font-semibold uppercase tracking-wider text-[var(--text-muted)]">
                          What Supervisor Did
                        </div>
                        <p className="text-[var(--text-secondary)]">
                          {inc.whatSupervisorDid}
                        </p>
                      </div>
                    )}
                    {inc.whatNeedsToBeDone && (
                      <div>
                        <div className="mb-1 font-semibold uppercase tracking-wider text-[var(--accent-amber)]">
                          Recommended Action
                        </div>
                        <p className="text-[var(--text-primary)]">
                          {inc.whatNeedsToBeDone}
                        </p>
                      </div>
                    )}
                    {inc.recentLogLines && inc.recentLogLines.length > 0 && (
                      <div>
                        <div className="mb-1 font-semibold uppercase tracking-wider text-[var(--text-muted)]">
                          Recent Log Context
                        </div>
                        <pre className="max-h-48 overflow-auto rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] p-2.5 font-mono text-[0.72rem] leading-relaxed text-[var(--text-secondary)]">
                          {inc.recentLogLines.join("\n")}
                        </pre>
                      </div>
                    )}
                  </div>
                )}
              </div>
            );
          })}
        </div>
      )}
    </div>
  );
}

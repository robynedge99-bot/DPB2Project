import { useEffect, useMemo, useRef, useState } from "react";
import { ArrowDownToLine, Download, FileText, Search, Trash2 } from "lucide-react";
import { Badge, Button, Card, CardHeader } from "@/components/ui";

interface LogsPageProps {
  logs: string[];
  onClearLogs: () => void;
}

type LogLevelFilter = "ALL" | "INFO" | "WARN" | "ERROR";

function detectSeverity(line: string): "ERROR" | "WARN" | "DEBUG" | "INFO" {
  const upper = line.toUpperCase();
  if (upper.includes("FATAL") || upper.includes("ERROR") || upper.includes("[ERR]")) {
    return "ERROR";
  }
  if (upper.includes("WARN") || upper.includes("[WRN]")) {
    return "WARN";
  }
  if (upper.includes("DEBUG") || upper.includes("[DBG]")) {
    return "DEBUG";
  }
  return "INFO";
}

function renderFormattedLine(line: string) {
  const sev = detectSeverity(line);
  const textClass =
    sev === "ERROR"
      ? "text-[var(--accent-crimson)]"
      : sev === "WARN"
      ? "text-[var(--accent-amber)]"
      : sev === "DEBUG"
      ? "text-[var(--text-muted)]"
      : "text-[var(--text-secondary)]";

  // Highlight leading timestamp and [Source] if present
  const match = line.match(
    /^(\d{4}-\d{2}-\d{2}[T\s]\d{2}:\d{2}:\d{2}(?:\.\d+)?Z?|\d{2}:\d{2}:\d{2}(?:\.\d+)?)\s+(\[[^\]]+\])?(.*)$/
  );
  if (!match) {
    return <span className={textClass}>{line}</span>;
  }

  const [, ts, src, rest] = match;
  return (
    <span>
      <span className="text-[var(--text-muted)]">{ts}</span>{" "}
      {src && <span className="text-[var(--accent-arcane)]">{src}</span>}
      <span className={textClass}>{rest}</span>
    </span>
  );
}

export function LogsPage({ logs, onClearLogs }: LogsPageProps) {
  const [query, setQuery] = useState("");
  const [level, setLevel] = useState<LogLevelFilter>("ALL");
  const [autoScroll, setAutoScroll] = useState(true);
  const containerRef = useRef<HTMLDivElement | null>(null);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    return logs.filter((line) => {
      const sev = detectSeverity(line);
      if (level === "ERROR" && sev !== "ERROR") return false;
      if (level === "WARN" && sev !== "ERROR" && sev !== "WARN") return false;
      if (level === "INFO" && sev === "DEBUG") return false;
      if (q && !line.toLowerCase().includes(q)) return false;
      return true;
    });
  }, [logs, query, level]);

  useEffect(() => {
    if (autoScroll && containerRef.current) {
      containerRef.current.scrollTop = containerRef.current.scrollHeight;
    }
  }, [filtered, autoScroll]);

  const handleDownload = () => {
    const blob = new Blob([filtered.join("\n")], { type: "text/plain;charset=utf-8" });
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url;
    a.download = `dpb2-supervisor-${new Date().toISOString().slice(0, 19).replace(/:/g, "-")}.log`;
    a.click();
    URL.revokeObjectURL(url);
  };

  return (
    <Card className="flex h-[calc(100vh-8.5rem)] flex-col">
      <CardHeader
        title={
          <span className="flex items-center gap-2">
            <FileText className="h-4 w-4 text-[var(--accent-arcane)]" />
            Live Supervisor &amp; Bot Logs
          </span>
        }
        subtitle={
          <Badge tone="ghost" className="font-mono tabular-nums">
            {filtered.length} / {logs.length} lines
          </Badge>
        }
        right={
          <div className="flex flex-wrap items-center gap-2">
            <Button
              size="sm"
              tone={autoScroll ? "emerald" : "ghost"}
              onClick={() => setAutoScroll((prev) => !prev)}
            >
              <ArrowDownToLine className="h-3.5 w-3.5" />
              Auto-Scroll: {autoScroll ? "On" : "Off"}
            </Button>
            <Button
              size="sm"
              tone="ghost"
              disabled={filtered.length === 0}
              onClick={handleDownload}
            >
              <Download className="h-3.5 w-3.5" />
              Download .log
            </Button>
            <Button
              size="sm"
              tone="crimson"
              disabled={logs.length === 0}
              onClick={onClearLogs}
            >
              <Trash2 className="h-3.5 w-3.5" />
              Clear
            </Button>
          </div>
        }
      />

      {/* Search & Level Filter Pills */}
      <div className="mb-3 flex flex-col gap-2.5 sm:flex-row sm:items-center sm:justify-between">
        <div className="flex flex-wrap gap-1.5">
          {(
            [
              ["ALL", "All"],
              ["INFO", "INFO+"],
              ["WARN", "WARN+"],
              ["ERROR", "ERROR"],
            ] as Array<[LogLevelFilter, string]>
          ).map(([key, label]) => (
            <Button
              key={key}
              size="sm"
              tone={
                level === key
                  ? key === "ERROR"
                    ? "crimson"
                    : key === "WARN"
                    ? "amber"
                    : "primary"
                  : "ghost"
              }
              onClick={() => setLevel(key)}
            >
              {label}
            </Button>
          ))}
        </div>

        <div className="relative w-full sm:w-72">
          <Search className="pointer-events-none absolute top-1/2 left-2.5 h-3.5 w-3.5 -translate-y-1/2 text-[var(--text-muted)]" />
          <input
            type="text"
            value={query}
            onChange={(e) => setQuery(e.target.value)}
            placeholder="Filter log text..."
            aria-label="Filter log text"
            className="w-full rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] py-1.5 pr-3 pl-8 text-xs text-[var(--text-primary)] placeholder:text-[var(--text-muted)]"
          />
        </div>
      </div>

      {/* Full-Height Log Viewer */}
      <div
        ref={containerRef}
        className="min-h-0 flex-1 overflow-auto rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] p-3 font-mono text-[0.775rem] leading-relaxed tabular-nums"
      >
        {filtered.length === 0 ? (
          <div className="py-8 text-center font-sans text-xs text-[var(--text-muted)]">
            {logs.length === 0
              ? "Waiting for log stream..."
              : "No log lines match the current filter."}
          </div>
        ) : (
          filtered.map((line, idx) => (
            <div key={idx} className="whitespace-pre-wrap break-words py-0.5">
              {renderFormattedLine(line)}
            </div>
          ))
        )}
      </div>
    </Card>
  );
}

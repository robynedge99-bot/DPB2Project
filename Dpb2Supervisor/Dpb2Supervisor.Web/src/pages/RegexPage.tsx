import { useMemo, useState } from "react";
import { BookOpen, Copy, ExternalLink, Filter, RotateCcw } from "lucide-react";
import { Badge, Button, Card, CardHeader } from "@/components/ui";

type PresetId = "waystones" | "mybuild" | "vendor" | "tablets" | "relics";
type RuleMode = "show" | "any" | "hide";

interface RegexToken {
  id: string;
  label: string;
  pattern: string;
  defaultMode?: RuleMode;
}

const PRESETS: Record<PresetId, { label: string; tokens: RegexToken[] }> = {
  waystones: {
    label: "Waystones",
    tokens: [
      { id: "ws-pack", label: "Pack Size", pattern: "pack size", defaultMode: "any" },
      { id: "ws-rare", label: "Rare Monsters", pattern: "rare mon", defaultMode: "any" },
      { id: "ws-quant", label: "Item Quantity", pattern: "item quant", defaultMode: "any" },
      { id: "ws-rarity", label: "Item Rarity", pattern: "item rar", defaultMode: "any" },
      { id: "ws-gold", label: "Gold Found", pattern: "gold", defaultMode: "any" },
      { id: "ws-temp", label: "Temporal Chains", pattern: "temporal", defaultMode: "hide" },
      { id: "ws-regen", label: "No Regen", pattern: "cannot regen", defaultMode: "hide" },
      { id: "ws-elepen", label: "Ele Pen", pattern: "penetrates", defaultMode: "hide" },
      { id: "ws-crit", label: "Extra Crit", pattern: "critical", defaultMode: "hide" },
      { id: "ws-patch", label: "Burning/Chilled Ground", pattern: "ground", defaultMode: "hide" },
    ],
  },
  mybuild: {
    label: "My Build",
    tokens: [
      { id: "mb-ms", label: "Movement Speed", pattern: "\\d+% i.+mov", defaultMode: "any" },
      { id: "mb-skills", label: "+Level of Skills", pattern: "^\\+.*ills$", defaultMode: "any" },
      { id: "mb-life", label: "Maximum Life", pattern: "\\d.+m life", defaultMode: "any" },
      { id: "mb-rarity", label: "Magic / Rare Only", pattern: "y: (m|r)" },
      { id: "mb-quiver", label: "Quivers", pattern: "quiver" },
    ],
  },
  vendor: {
    label: "Vendor / Leveling",
    tokens: [
      { id: "vn-ms", label: "Movement Speed", pattern: "movement", defaultMode: "show" },
      { id: "vn-spirit", label: "Spirit", pattern: "spirit", defaultMode: "any" },
      { id: "vn-skill", label: "+Skill Levels", pattern: "level of all", defaultMode: "any" },
      { id: "vn-life", label: "Maximum Life", pattern: "maximum life", defaultMode: "any" },
      { id: "vn-res", label: "Elemental Res", pattern: "resistance", defaultMode: "any" },
      { id: "vn-rarity", label: "Rarity of Items", pattern: "rarity of", defaultMode: "any" },
      { id: "vn-sockets", label: "Sockets", pattern: "sockets", defaultMode: "any" },
    ],
  },
  tablets: {
    label: "Tablets",
    tokens: [
      { id: "tb-breach", label: "Breach", pattern: "breach", defaultMode: "any" },
      { id: "tb-delirium", label: "Delirium", pattern: "delirium", defaultMode: "any" },
      { id: "tb-ritual", label: "Ritual", pattern: "ritual", defaultMode: "any" },
      { id: "tb-exped", label: "Expedition", pattern: "expedition", defaultMode: "any" },
      { id: "tb-boss", label: "Map Bosses", pattern: "boss", defaultMode: "any" },
      { id: "tb-quant", label: "Quantity", pattern: "quantity", defaultMode: "show" },
    ],
  },
  relics: {
    label: "Relics",
    tokens: [
      { id: "rl-honour", label: "Max Honour", pattern: "maximum honour", defaultMode: "any" },
      { id: "rl-hres", label: "Honour Resistance", pattern: "honour res", defaultMode: "show" },
      { id: "rl-boss", label: "Boss Damage", pattern: "bosses", defaultMode: "any" },
      { id: "rl-water", label: "Sacred Water", pattern: "sacred water", defaultMode: "any" },
      { id: "rl-merch", label: "Merchant Choices", pattern: "merchant", defaultMode: "any" },
      { id: "rl-quant", label: "Relic Quantity", pattern: "relics dropped", defaultMode: "any" },
    ],
  },
};

const MAX_REGEX_LEN = 250;

export function RegexPage({ onNotify }: { onNotify: (msg: string) => void }) {
  const [preset, setPreset] = useState<PresetId>("waystones");
  const [modes, setModes] = useState<Record<string, RuleMode>>({});
  const [customInclude, setCustomInclude] = useState("");
  const [customExclude, setCustomExclude] = useState("");

  const activeTokens = PRESETS[preset].tokens;

  const setTokenMode = (id: string, next: RuleMode) => {
    setModes((prev) => {
      if (prev[id] === next) {
        const copy = { ...prev };
        delete copy[id];
        return copy;
      }
      return { ...prev, [id]: next };
    });
  };

  const regex = useMemo(() => {
    const showTerms: string[] = [];
    const anyTerms: string[] = [];
    const hideTerms: string[] = [];

    for (const token of activeTokens) {
      const m = modes[token.id];
      if (!m) continue;
      if (m === "show") showTerms.push(token.pattern);
      else if (m === "any") anyTerms.push(token.pattern);
      else if (m === "hide") hideTerms.push(token.pattern);
    }

    if (customInclude.trim()) showTerms.push(customInclude.trim());
    if (customExclude.trim()) hideTerms.push(customExclude.trim());

    const parts: string[] = [];
    for (const s of showTerms) {
      parts.push(s.includes(" ") ? `"${s}"` : s);
    }
    if (anyTerms.length === 1) {
      const t = anyTerms[0];
      parts.push(t.includes(" ") ? `"${t}"` : t);
    } else if (anyTerms.length > 1) {
      parts.push(`"(${anyTerms.join("|")})"`);
    }
    if (hideTerms.length === 1) {
      const t = hideTerms[0];
      parts.push(t.includes(" ") ? `"!${t}"` : `!${t}`);
    } else if (hideTerms.length > 1) {
      parts.push(`"!(${hideTerms.join("|")})"`);
    }

    return parts.join(" ");
  }, [activeTokens, modes, customInclude, customExclude]);

  const len = regex.length;
  const pct = Math.min(100, Math.round((len / MAX_REGEX_LEN) * 100));
  const overLimit = len > MAX_REGEX_LEN;
  const nearLimit = len > 210 && !overLimit;

  const copyRegex = async () => {
    if (!regex) {
      onNotify("Select at least one filter toggle first.");
      return;
    }
    try {
      await navigator.clipboard.writeText(regex);
      onNotify(`Copied ${len}-char PoE 2 regex to clipboard.`);
    } catch {
      onNotify("Clipboard permission denied.");
    }
  };

  const resetAll = () => {
    setModes({});
    setCustomInclude("");
    setCustomExclude("");
  };

  return (
    <div className="space-y-5">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h1 className="font-[family-name:var(--font-display)] text-[1.375rem] font-semibold tracking-[0.02em] text-[var(--text-primary)]">
            PoE 2 Regex Helper
          </h1>
          <p className="text-xs text-[var(--text-muted)]">
            250-character stash, vendor, waystone, tablet &amp; relic search builder
          </p>
        </div>

        <a
          href="https://poe2.re/"
          target="_blank"
          rel="noreferrer"
          className="inline-flex items-center gap-1.5 rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] px-3 py-1.5 text-xs font-semibold text-[var(--accent-gold)] transition-colors hover:border-[var(--border-focus)] hover:bg-[var(--bg-elevated)]"
        >
          poe2.re
          <ExternalLink className="h-3.5 w-3.5" />
        </a>
      </div>

      {/* Presets & Output */}
      <Card>
        <CardHeader
          title={
            <span className="flex items-center gap-2">
              <Filter className="h-4 w-4 text-[var(--accent-gold)]" />
              Regex Builder
            </span>
          }
          right={
            <div className="flex flex-wrap items-center gap-2">
              {(Object.keys(PRESETS) as PresetId[]).map((id) => (
                <Button
                  key={id}
                  size="sm"
                  tone={preset === id ? "gold" : "ghost"}
                  onClick={() => {
                    setPreset(id);
                    if (id === "mybuild") {
                      const defaults: Record<string, RuleMode> = {};
                      for (const t of PRESETS[id].tokens) {
                        if (t.defaultMode) defaults[t.id] = t.defaultMode;
                      }
                      setModes(defaults);
                    } else {
                      setModes({});
                    }
                  }}
                >
                  {PRESETS[id].label}
                </Button>
              ))}
            </div>
          }
        />

        {/* Output Box + 250-char meter */}
        <div className="space-y-3 rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] p-3.5">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <span className="text-[0.68rem] font-semibold uppercase tracking-wider text-[var(--text-muted)]">
              Generated Search String
            </span>
            <div className="flex items-center gap-2">
              <Badge tone={overLimit ? "err" : nearLimit ? "warn" : "ok"}>
                {len} / {MAX_REGEX_LEN} chars
              </Badge>
              <Button size="sm" tone="ghost" onClick={resetAll}>
                <RotateCcw className="h-3.5 w-3.5" />
                Clear
              </Button>
              <Button size="sm" tone="gold" onClick={copyRegex} disabled={!regex || overLimit}>
                <Copy className="h-3.5 w-3.5" />
                Copy Regex
              </Button>
            </div>
          </div>

          <div className="min-h-[2.5rem] break-all rounded-md border border-[var(--border-muted)] bg-[var(--bg-canvas)] px-3 py-2 font-mono text-xs text-[var(--text-primary)]">
            {regex || (
              <span className="text-[var(--text-muted)]">
                Toggle modifiers below to build your PoE 2 regex...
              </span>
            )}
          </div>

          <div className="h-1.5 w-full overflow-hidden rounded-full bg-white/[0.06]">
            <div
              className={`h-full rounded-full transition-[width] duration-200 ${
                overLimit
                  ? "bg-[var(--accent-crimson)]"
                  : nearLimit
                  ? "bg-[var(--accent-amber)]"
                  : "bg-[var(--accent-emerald)]"
              }`}
              style={{ width: `${pct}%` }}
            />
          </div>
        </div>

        {/* Toggle Rows */}
        <div className="mt-4 grid grid-cols-1 gap-2.5 md:grid-cols-2">
          {activeTokens.map((token) => {
            const activeMode = modes[token.id];
            return (
              <div
                key={token.id}
                className="flex flex-wrap items-center justify-between gap-2 rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] px-3 py-2"
              >
                <div className="min-w-0">
                  <div className="truncate text-xs font-semibold text-[var(--text-primary)]">
                    {token.label}
                  </div>
                  <div className="font-mono text-[0.68rem] text-[var(--text-muted)]">
                    {token.pattern}
                  </div>
                </div>

                <div className="flex items-center gap-1">
                  <button
                    type="button"
                    onClick={() => setTokenMode(token.id, "show")}
                    className={`cursor-pointer rounded-full border px-2 py-0.5 text-[0.68rem] font-semibold transition-colors ${
                      activeMode === "show"
                        ? "border-[var(--accent-emerald)] bg-[var(--accent-emerald-soft)] text-[var(--accent-emerald)]"
                        : "border-[var(--border-muted)] text-[var(--text-muted)] hover:text-[var(--text-primary)]"
                    }`}
                  >
                    Show Only
                  </button>
                  <button
                    type="button"
                    onClick={() => setTokenMode(token.id, "any")}
                    className={`cursor-pointer rounded-full border px-2 py-0.5 text-[0.68rem] font-semibold transition-colors ${
                      activeMode === "any"
                        ? "border-[var(--accent-arcane)] bg-[var(--accent-arcane-soft)] text-[var(--accent-arcane)]"
                        : "border-[var(--border-muted)] text-[var(--text-muted)] hover:text-[var(--text-primary)]"
                    }`}
                  >
                    Match Any
                  </button>
                  <button
                    type="button"
                    onClick={() => setTokenMode(token.id, "hide")}
                    className={`cursor-pointer rounded-full border px-2 py-0.5 text-[0.68rem] font-semibold transition-colors ${
                      activeMode === "hide"
                        ? "border-[var(--accent-crimson)] bg-[var(--accent-crimson-soft)] text-[var(--accent-crimson)]"
                        : "border-[var(--border-muted)] text-[var(--text-muted)] hover:text-[var(--text-primary)]"
                    }`}
                  >
                    Hide / Exclude
                  </button>
                </div>
              </div>
            );
          })}
        </div>

        {/* Custom Freeform Terms */}
        <div className="mt-4 grid grid-cols-1 gap-3 sm:grid-cols-2">
          <div>
            <label className="mb-1 block text-[0.68rem] font-semibold uppercase tracking-wider text-[var(--text-muted)]">
              Custom Required Term (Show Only)
            </label>
            <input
              type="text"
              value={customInclude}
              onChange={(e) => setCustomInclude(e.target.value)}
              placeholder="e.g. +2 to level"
              className="w-full rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] px-3 py-1.5 font-mono text-xs text-[var(--text-primary)] placeholder:text-[var(--text-muted)]"
            />
          </div>
          <div>
            <label className="mb-1 block text-[0.68rem] font-semibold uppercase tracking-wider text-[var(--text-muted)]">
              Custom Excluded Term (Hide / Exclude)
            </label>
            <input
              type="text"
              value={customExclude}
              onChange={(e) => setCustomExclude(e.target.value)}
              placeholder="e.g. reflect"
              className="w-full rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] px-3 py-1.5 font-mono text-xs text-[var(--text-primary)] placeholder:text-[var(--text-muted)]"
            />
          </div>
        </div>
      </Card>

      {/* Syntax Quick Reference */}
      <Card>
        <CardHeader
          title={
            <span className="flex items-center gap-2">
              <BookOpen className="h-4 w-4 text-[var(--accent-spirit)]" />
              PoE 2 Regex Syntax Quick Reference
            </span>
          }
        />
        <div className="grid grid-cols-1 gap-3 text-xs sm:grid-cols-2 lg:grid-cols-4">
          <div className="rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] p-3">
            <code className="font-mono font-semibold text-[var(--accent-gold)]">&quot;pack size&quot;</code>
            <p className="mt-1 text-[var(--text-muted)]">
              Quotes match phrases containing spaces. Multiple space-separated terms act as AND.
            </p>
          </div>
          <div className="rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] p-3">
            <code className="font-mono font-semibold text-[var(--accent-arcane)]">&quot;(breach|ritual)&quot;</code>
            <p className="mt-1 text-[var(--text-muted)]">
              Pipe operator matches any one of the listed modifiers (OR group).
            </p>
          </div>
          <div className="rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] p-3">
            <code className="font-mono font-semibold text-[var(--accent-crimson)]">&quot;!(temporal|regen)&quot;</code>
            <p className="mt-1 text-[var(--text-muted)]">
              Leading exclamation mark hides items matching any modifier in the group.
            </p>
          </div>
          <div className="rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] p-3">
            <code className="font-mono font-semibold text-[var(--accent-emerald)]">\d+</code>
            <p className="mt-1 text-[var(--text-muted)]">
              Matches any number; keep total expression strictly under 250 characters.
            </p>
          </div>
        </div>
      </Card>
    </div>
  );
}

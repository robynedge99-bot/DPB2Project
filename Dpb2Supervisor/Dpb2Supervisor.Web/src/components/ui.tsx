import React from "react";
import { cn } from "@/lib/utils";

export function Card({
  className,
  children,
  ...props
}: React.HTMLAttributes<HTMLDivElement>) {
  return (
    <section
      className={cn(
        "rounded-xl border border-[var(--border-subtle)] bg-[var(--bg-surface)] p-5 shadow-[0_6px_24px_rgba(0,0,0,0.32)]",
        className
      )}
      {...props}
    >
      {children}
    </section>
  );
}

export function CardHeader({
  title,
  subtitle,
  right,
  className,
}: {
  title: React.ReactNode;
  subtitle?: React.ReactNode;
  right?: React.ReactNode;
  className?: string;
}) {
  return (
    <div
      className={cn(
        "mb-4 flex flex-wrap items-center justify-between gap-3 border-b border-[var(--border-muted)] pb-3",
        className
      )}
    >
      <div className="flex flex-wrap items-center gap-2.5">
        <h2 className="text-[0.95rem] font-semibold tracking-wide text-[var(--text-primary)]">
          {title}
        </h2>
        {subtitle}
      </div>
      {right && <div className="flex flex-wrap items-center gap-2">{right}</div>}
    </div>
  );
}

type BadgeTone = "ok" | "warn" | "err" | "gold" | "arcane" | "ghost";

const BADGE_STYLES: Record<BadgeTone, string> = {
  ok: "bg-[var(--accent-emerald-soft)] text-[var(--accent-emerald)] border-[rgba(34,197,94,0.28)]",
  warn: "bg-[var(--accent-amber-soft)] text-[var(--accent-amber)] border-[rgba(245,158,11,0.28)]",
  err: "bg-[var(--accent-crimson-soft)] text-[var(--accent-crimson)] border-[rgba(225,29,72,0.3)]",
  gold: "bg-[var(--accent-gold-soft)] text-[var(--accent-gold)] border-[rgba(212,175,55,0.32)]",
  arcane: "bg-[var(--accent-arcane-soft)] text-[var(--accent-arcane)] border-[rgba(59,130,246,0.3)]",
  ghost: "bg-white/[0.06] text-[var(--text-secondary)] border-white/10",
};

export function Badge({
  tone = "ghost",
  className,
  children,
}: {
  tone?: BadgeTone;
  className?: string;
  children: React.ReactNode;
}) {
  return (
    <span
      className={cn(
        "inline-flex items-center gap-1.5 rounded-full border px-2.5 py-0.5 text-[0.72rem] font-semibold tracking-wide",
        BADGE_STYLES[tone],
        className
      )}
    >
      {children}
    </span>
  );
}

type ButtonTone = "primary" | "emerald" | "amber" | "crimson" | "gold" | "ghost";

const BUTTON_STYLES: Record<ButtonTone, string> = {
  primary: "bg-[var(--accent-arcane)] text-white hover:brightness-110",
  emerald: "bg-[#15803d] text-white hover:brightness-110",
  amber: "bg-[#b45309] text-white hover:brightness-110",
  crimson: "bg-[#be123c] text-white hover:brightness-110",
  gold: "bg-[#926c15] text-[#fef3c7] border border-[rgba(212,175,55,0.45)] hover:brightness-110",
  ghost:
    "bg-white/[0.03] border border-[var(--border-muted)] text-[var(--text-secondary)] hover:bg-white/[0.08] hover:text-[var(--text-primary)]",
};

export function Button({
  tone = "ghost",
  size = "md",
  className,
  children,
  ...props
}: React.ButtonHTMLAttributes<HTMLButtonElement> & {
  tone?: ButtonTone;
  size?: "sm" | "md";
}) {
  return (
    <button
      className={cn(
        "inline-flex cursor-pointer items-center justify-center gap-1.5 rounded-lg font-semibold transition-[filter,transform,background-color] duration-150 active:translate-y-px disabled:cursor-not-allowed disabled:opacity-50",
        size === "sm" ? "px-2.5 py-1 text-xs" : "px-3 py-1.5 text-[0.8rem]",
        BUTTON_STYLES[tone],
        className
      )}
      {...props}
    >
      {children}
    </button>
  );
}

export function StatusTile({
  label,
  value,
  tone,
  className,
}: {
  label: string;
  value: React.ReactNode;
  tone?: "ok" | "warn" | "err" | "neutral";
  className?: string;
}) {
  const dotCls =
    tone === "ok"
      ? "bg-[var(--accent-emerald)] shadow-[0_0_8px_var(--accent-emerald)]"
      : tone === "warn"
      ? "bg-[var(--accent-amber)] shadow-[0_0_8px_var(--accent-amber)]"
      : tone === "err"
      ? "bg-[var(--accent-crimson)] shadow-[0_0_8px_var(--accent-crimson)]"
      : "bg-[var(--text-muted)]";

  const txtCls =
    tone === "ok"
      ? "text-[var(--accent-emerald)]"
      : tone === "warn"
      ? "text-[var(--accent-amber)]"
      : tone === "err"
      ? "text-[var(--accent-crimson)]"
      : "text-[var(--text-primary)]";

  return (
    <div
      className={cn(
        "min-w-0 rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] px-3 py-2.5",
        className
      )}
    >
      <span className="mb-1 block text-[0.68rem] font-semibold uppercase tracking-wider text-[var(--text-muted)]">
        {label}
      </span>
      <div className="flex items-center gap-2">
        {tone && <span className={cn("h-2 w-2 shrink-0 rounded-full", dotCls)} />}
        <span className={cn("truncate font-mono text-[0.84rem] font-semibold", txtCls)}>
          {value}
        </span>
      </div>
    </div>
  );
}

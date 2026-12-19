import {
  ArrowUpRight,
  Coins,
  ExternalLink,
  RefreshCw,
  ShieldAlert,
  Sparkles,
  TrendingUp,
  User,
} from "lucide-react";
import { Badge, Button, Card, CardHeader, StatusTile } from "@/components/ui";
import { fmtCompact } from "@/lib/format";
import type { MarketBridgeStatus, SupervisorStatus } from "@/types/supervisor";

const QUICK_LINKS = [
  {
    name: "poe.ninja PoE2 Builds",
    desc: "Meta ascendancies, skill setups & passive heatmaps",
    url: "https://poe.ninja/poe2/builds",
    tag: "Meta",
  },
  {
    name: "poe2db.tw",
    desc: "Datamined mods, base types, skills & spawn weights",
    url: "https://poe2db.tw/us/",
    tag: "Database",
  },
  {
    name: "poe2wiki.net",
    desc: "Community mechanics, quest steps & endgame guides",
    url: "https://www.poe2wiki.net/",
    tag: "Wiki",
  },
  {
    name: "Path of Exile 2 Trade",
    desc: "Official Trade2 instant buyout & currency exchange",
    url: "https://www.pathofexile.com/trade2",
    tag: "Trade2",
  },
];

export function MarketBuildPage({
  status,
  market,
  onRefreshMarket,
}: {
  status: SupervisorStatus | null;
  market: MarketBridgeStatus | null;
  onRefreshMarket?: () => void;
}) {
  const snap = status?.snapshot;
  const sess = status?.session;

  const bridgeOnline = Boolean(market?.available && market?.appRunning !== false);
  const orders = market?.orders ?? [];
  const ratios = market?.ratios ?? [];

  const level = snap?.level ?? sess?.level ?? 0;
  const xpPct = snap?.experiencePercent ?? sess?.experiencePercent ?? 0;
  const xpLeft = snap?.experienceLeftThisLevel ?? sess?.experienceLeftThisLevel ?? 0;
  const currentGold = snap?.gold ?? sess?.currentGold ?? 0;

  return (
    <div className="space-y-5">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h1 className="font-[family-name:var(--font-display)] text-[1.375rem] font-semibold tracking-[0.02em] text-[var(--text-primary)]">
            Market &amp; Build
          </h1>
          <p className="text-xs text-[var(--text-muted)]">
            ForbiddenRitesMarketApp arbitrage bridge, live character telemetry &amp; PoB2 references
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <Badge tone={bridgeOnline ? "ok" : market?.available ? "warn" : "err"}>
            <span
              className={`h-1.5 w-1.5 rounded-full ${
                bridgeOnline
                  ? "bg-[var(--accent-emerald)]"
                  : market?.available
                  ? "bg-[var(--accent-amber)]"
                  : "bg-[var(--accent-crimson)]"
              }`}
            />
            {bridgeOnline
              ? "MarketApp Online"
              : market?.available
              ? "MarketApp Standby"
              : "MarketApp Offline"}
          </Badge>
          {onRefreshMarket && (
            <Button size="sm" tone="ghost" onClick={onRefreshMarket}>
              <RefreshCw className="h-3.5 w-3.5" />
              Refresh Bridge
            </Button>
          )}
        </div>
      </div>

      {/* Market KPIs */}
      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
        <StatusTile
          label="Realized Profit"
          value={`${(market?.realizedProfitEx ?? sess?.marketProfitEx ?? 0).toFixed(1)} ex`}
          tone="ok"
        />
        <StatusTile
          label="Expected Profit"
          value={`${(market?.expectedProfitEx ?? 0).toFixed(1)} ex`}
          tone={bridgeOnline ? "ok" : "neutral"}
        />
        <StatusTile
          label="Active Arbitrage Orders"
          value={market?.arbitrageCount ?? orders.length}
          tone={orders.length > 0 ? "ok" : "neutral"}
        />
        <StatusTile
          label="Tracked Exchange Pairs"
          value={market?.ratiosCount ?? ratios.length}
          tone={ratios.length > 0 ? "ok" : "neutral"}
        />
      </div>

      {/* Graceful Offline Notice */}
      {!bridgeOnline && (
        <Card className="border-[rgba(245,158,11,0.28)] bg-[var(--accent-amber-soft)] p-4">
          <div className="flex items-start gap-3">
            <ShieldAlert className="mt-0.5 h-5 w-5 shrink-0 text-[var(--accent-amber)]" />
            <div className="space-y-1 text-sm">
              <div className="font-semibold text-[var(--text-primary)]">
                ForbiddenRitesMarketApp Bridge Not Connected
              </div>
              <p className="text-xs leading-relaxed text-[var(--text-secondary)]">
                {market?.available
                  ? "The supervisor bridge is reachable, but ForbiddenRitesMarketApp is not actively streaming orders or Faustus ratios right now."
                  : "Could not reach /api/market-summary or ForbiddenRitesMarketApp is not running. Launch the supervisor stack via PoE2 + DPB2 Supervisor.lnk or start ForbiddenRitesMarketApp to stream live arbitrage."}
              </p>
            </div>
          </div>
        </Card>
      )}

      {/* Character Telemetry + Quick Links */}
      <div className="grid grid-cols-1 gap-4 lg:grid-cols-12">
        <Card className="lg:col-span-5">
          <CardHeader
            title={
              <span className="flex items-center gap-2">
                <User className="h-4 w-4 text-[var(--accent-gold)]" />
                Live Character State
              </span>
            }
            right={
              <Badge tone={snap?.inGame ? "ok" : "ghost"}>
                {snap?.inGame ? `Lv ${level}` : "Not In Game"}
              </Badge>
            }
          />

          <div className="grid grid-cols-2 gap-3">
            <StatusTile label="Character Level" value={level > 0 ? `Level ${level}` : "-"} />
            <StatusTile
              label="XP Progress"
              value={`${xpPct.toFixed(1)}%`}
              tone={xpPct > 0 ? "ok" : "neutral"}
            />
            <StatusTile label="XP To Next Level" value={fmtCompact(xpLeft)} />
            <StatusTile
              label="Current Gold"
              value={fmtCompact(currentGold)}
              tone={currentGold > 0 ? "ok" : "neutral"}
            />
            <StatusTile
              label="Gold / Hour"
              value={sess ? `${fmtCompact(sess.goldPerHour)}/hr` : "-"}
            />
            <StatusTile
              label="Market Trades"
              value={market?.tradeCount ?? sess?.marketTradeCount ?? 0}
            />
          </div>

          <div className="mt-4 rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] p-3">
            <div className="mb-1.5 flex items-center justify-between text-[0.7rem] font-semibold uppercase tracking-wider text-[var(--text-muted)]">
              <span>Level Experience Progress</span>
              <span className="font-mono tabular-nums text-[var(--accent-gold)]">
                {xpPct.toFixed(2)}%
              </span>
            </div>
            <div className="h-2 w-full overflow-hidden rounded-full bg-white/[0.06]">
              <div
                className="h-full rounded-full bg-[var(--accent-gold)] transition-[width] duration-300"
                style={{ width: `${Math.min(100, Math.max(0, xpPct))}%` }}
              />
            </div>
          </div>
        </Card>

        <Card className="lg:col-span-7">
          <CardHeader
            title={
              <span className="flex items-center gap-2">
                <Sparkles className="h-4 w-4 text-[var(--accent-spirit)]" />
                Character &amp; PoB2 Quick Links
              </span>
            }
            subtitle={<span className="text-xs text-[var(--text-muted)]">PoE2 Companion Resources</span>}
          />

          <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
            {QUICK_LINKS.map((link) => (
              <a
                key={link.url}
                href={link.url}
                target="_blank"
                rel="noreferrer"
                className="group flex flex-col justify-between rounded-lg border border-[var(--border-muted)] bg-[var(--bg-tile)] p-3.5 transition-colors hover:border-[var(--border-focus)] hover:bg-[var(--bg-elevated)]"
              >
                <div className="flex items-start justify-between gap-2">
                  <span className="text-sm font-semibold text-[var(--text-primary)] group-hover:text-[var(--accent-gold)]">
                    {link.name}
                  </span>
                  <div className="flex items-center gap-1.5">
                    <Badge tone="gold">{link.tag}</Badge>
                    <ExternalLink className="h-3.5 w-3.5 text-[var(--text-muted)] group-hover:text-[var(--accent-gold)]" />
                  </div>
                </div>
                <p className="mt-1.5 text-xs text-[var(--text-muted)]">{link.desc}</p>
              </a>
            ))}
          </div>
        </Card>
      </div>

      {/* Active Arbitrage Orders & Live Currency Exchange Ratios */}
      <div className="grid grid-cols-1 gap-4 xl:grid-cols-2">
        <Card>
          <CardHeader
            title={
              <span className="flex items-center gap-2">
                <TrendingUp className="h-4 w-4 text-[var(--accent-emerald)]" />
                Active Arbitrage Orders
              </span>
            }
            right={<Badge tone="arcane">{orders.length} active</Badge>}
          />

          {orders.length === 0 ? (
            <div className="rounded-lg border border-dashed border-[var(--border-muted)] bg-[var(--bg-tile)] px-4 py-8 text-center text-xs text-[var(--text-muted)]">
              {bridgeOnline
                ? "No active arbitrage orders queued at the moment."
                : "Arbitrage order feed unavailable while MarketApp is offline."}
            </div>
          ) : (
            <div className="overflow-x-auto">
              <table className="w-full min-w-[460px] text-left text-xs">
                <thead>
                  <tr className="border-b border-[var(--border-muted)] text-[0.68rem] uppercase tracking-wider text-[var(--text-muted)]">
                    <th className="pb-2 font-semibold">Pair</th>
                    <th className="pb-2 font-semibold">Side</th>
                    <th className="pb-2 text-right font-semibold">Amount</th>
                    <th className="pb-2 text-right font-semibold">Price</th>
                    <th className="pb-2 text-right font-semibold">Exp. Profit</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-[var(--border-muted)] font-mono tabular-nums">
                  {orders.map((order, idx) => (
                    <tr key={`${order.pair ?? "pair"}-${idx}`} className="hover:bg-white/[0.02]">
                      <td className="py-2.5 font-sans font-medium text-[var(--text-primary)]">
                        {order.pair || "Unknown"}
                      </td>
                      <td className="py-2.5">
                        <Badge tone={(order.side ?? "Arb").toLowerCase() === "buy" ? "ok" : "gold"}>
                          {order.side ?? "Arb"}
                        </Badge>
                      </td>
                      <td className="py-2.5 text-right text-[var(--text-secondary)]">
                        {Number(order.amount ?? 0).toLocaleString()}
                      </td>
                      <td className="py-2.5 text-right text-[var(--text-secondary)]">
                        {Number(order.price ?? 0).toFixed(3)}
                      </td>
                      <td className="py-2.5 text-right font-semibold text-[var(--accent-emerald)]">
                        +{Number(order.expectedProfitEx ?? 0).toFixed(2)} ex
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </Card>

        <Card>
          <CardHeader
            title={
              <span className="flex items-center gap-2">
                <Coins className="h-4 w-4 text-[var(--accent-gold)]" />
                Live Currency Exchange Ratios
              </span>
            }
            right={
              <span className="inline-flex items-center gap-1 text-xs text-[var(--text-muted)]">
                Faustus Spread <ArrowUpRight className="h-3.5 w-3.5" />
              </span>
            }
          />

          {ratios.length === 0 ? (
            <div className="rounded-lg border border-dashed border-[var(--border-muted)] bg-[var(--bg-tile)] px-4 py-8 text-center text-xs text-[var(--text-muted)]">
              {bridgeOnline
                ? "Waiting for Faustus currency exchange ratio snapshots."
                : "Exchange ratio table unavailable while MarketApp is offline."}
            </div>
          ) : (
            <div className="overflow-x-auto">
              <table className="w-full min-w-[420px] text-left text-xs">
                <thead>
                  <tr className="border-b border-[var(--border-muted)] text-[0.68rem] uppercase tracking-wider text-[var(--text-muted)]">
                    <th className="pb-2 font-semibold">Currency Pair</th>
                    <th className="pb-2 text-right font-semibold">Bid</th>
                    <th className="pb-2 text-right font-semibold">Ask</th>
                    <th className="pb-2 text-right font-semibold">Spread</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-[var(--border-muted)] font-mono tabular-nums">
                  {ratios.map((row, idx) => (
                    <tr key={`${row.pair ?? "pair"}-${idx}`} className="hover:bg-white/[0.02]">
                      <td className="py-2.5 font-sans font-medium text-[var(--text-primary)]">
                        {row.pair || "Unknown"}
                      </td>
                      <td className="py-2.5 text-right text-[var(--accent-emerald)]">
                        {Number(row.bid ?? 0).toFixed(3)}
                      </td>
                      <td className="py-2.5 text-right text-[var(--accent-amber)]">
                        {Number(row.ask ?? 0).toFixed(3)}
                      </td>
                      <td className="py-2.5 text-right text-[var(--text-secondary)]">
                        {row.spreadPct != null && Number.isFinite(Number(row.spreadPct))
                          ? `${Number(row.spreadPct).toFixed(1)}%`
                          : "-"}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </Card>
      </div>
    </div>
  );
}

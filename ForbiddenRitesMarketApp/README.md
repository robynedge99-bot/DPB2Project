# ForbiddenRitesMarketApp

WPF companion application for **Path of Exile 2 (PoE2)** Trade2 Instant Buyout searching, flip scanning, Faustus currency exchange rate syncing, and **PoB Redux** (`pob-redux`) upgrade evaluation.

## UI Tabs

1. **Character & Weakest Slots** — Live character snapshot (`Lv`, `Str`/`Dex`/`Int`, `Spirit`, active `BuildProfile`) and per-slot upgrade priority.
2. **Trade2 Upgrade Finder (Cost vs Improvement)** — Queries Trade2 for slot upgrades scored against your build profile and PoB Redux DPS/EHP.
3. **Trade2 Browser (Login & Sync)** — Embedded WebView2 browser to sign in to `pathofexile.com/trade2` and sync your `POESESSID` for the current session (never committed to git).
4. **Bot Buy Queue & History** — Tracks queued and completed Trade2 purchases bridged to `ForbiddenRitesBot`.
5. **Flip & Arbitrage** — Sub-tabs for **Live Flip Deal Feed**, **Faustus Currency Arbitrage**, and **Profit Ledger**.

## Key Services

| File | Purpose |
| :--- | :--- |
| [`Services/Trade2Client.cs`](Services/Trade2Client.cs) & [`Services/Trade2RateLimiter.cs`](Services/Trade2RateLimiter.cs) | GGG `/api/trade2` client with 5-window sliding rate-limit compliance. |
| [`Services/Trade2LiveSniper.cs`](Services/Trade2LiveSniper.cs) | Live Trade2 WebSocket listener (uses user-supplied `POESESSID` entered at runtime). |
| [`Services/FlipScannerService.cs`](Services/FlipScannerService.cs) & [`Services/EconomyRateService.cs`](Services/EconomyRateService.cs) | Identifies underpriced listings and syncs currency exchange ratios. |
| [`Services/PobReduxMcpClient.cs`](Services/PobReduxMcpClient.cs) & [`Services/UpgradeEvaluator.cs`](Services/UpgradeEvaluator.cs) | Connects to local PoB Redux (`http://127.0.0.1:7315/mcp`) to evaluate gear upgrades. |
| [`Services/BotBridgeClient.cs`](Services/BotBridgeClient.cs) & [`Services/LocalTradeProxyServer.cs`](Services/LocalTradeProxyServer.cs) | Local HTTP bridge between `ForbiddenRitesBot` and the MarketApp. |

## Build

```powershell
dotnet build ForbiddenRitesMarketApp.csproj -c Release
```

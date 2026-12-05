# PoE 2 Currency Marketplaces & Live Price-Check Playbook

Reference guide for checking live real-money currency prices (Divine Orbs, Exalted Orbs, Chaos Orbs, Mirrors of Kalandra) across Path of Exile 2 leagues.

---

## 1. Where to Check (Ordered by Typical Price Competitiveness)

### Tier 1 — Peer-to-Peer (P2P) Marketplaces (Cheapest)
1. **FunPay** — `https://funpay.com/en/chips/209/`
   - *Why check:* Consistently lowest raw unit prices due to pure P2P competition and low platform overhead.
   - *Scraping tip:* The page lists all leagues and orb types in one large table (`>500 KB`). Use `firecrawl_scrape` with `formats: ["query"]` and a targeted `queryOptions.prompt` filtering for the active league name (e.g., `"0.5.5 Event League"` / `"Forbidden Rites"` / current 1.0+ league) and `"Divine orbs"`.
2. **G2G** — `https://www.g2g.com/categories/path-of-exile-2-currency`
   - *Direct Forbidden Rites SC Divine Orb URL:* `https://www.g2g.com/categories/path-of-exile-2-currency/offer/group?fa=lgc_27013_platform%3Algc_27013_platform_63992%7Clgc_27013_tier%3Algc_27013_tier_54399`
   - *Why check:* Cheapest mainstream Western P2P platform for mid/bulk orders; strong GamerProtect escrow.
   - *Scraping tip:* G2G is a JS SPA that returns only a cookie banner under `proxy: "basic"`. Always pass `proxy: "enhanced"` and `waitFor: 4000` to `firecrawl_scrape`.
3. **Eldorado.gg** — `https://www.eldorado.gg/poe-2-currency/g/220`
   - *Why check:* Best balance of low P2P pricing, clean UI, TradeShield escrow, and small minimum-order quantities (10–300 orbs).
   - *Scraping tip:* `firecrawl_scrape` with `proxy: "basic"` works directly on `/poe-2-currency/g/220` (avoid `/path-of-exile-2-currency/a/path-of-exile-2-currency`, which 404s).
4. **PlayerAuctions** — `https://www.playerauctions.com/path-of-exile-2-currency/divine-orb/` (and `/path-of-exile-2-currency/`)
   - *Why check:* Reliable historical escrow marketplace; good for large-volume discounts and Hardcore (`HC`) stock.
   - *Watchout:* The category header `"From $X each"` often reflects **Early Access - Standard**, not the active challenge league. Always read the individual offer cards tagged with the active league (e.g., `Forbidden Rites Standard` / `Forbidden Rites Hardcore`).
5. **Odealo** — `https://odealo.com/games/path-of-exile-2/divine-orb`
   - *Why check:* Secondary P2P option with Softcore/Hardcore filters; usually more expensive than FunPay/G2G/Eldorado, though promoted offers occasionally match.
6. **ZeusX** — `https://zeusx.com/` (search via `site:zeusx.com "Path of Exile 2" "Divine Orb"`)
   - *Why check:* Occasional bundle listings, generally pricier than top P2P sites.

### Tier 2 — Direct Retail Storefronts (Convenience / No Seller Hunting)
1. **U4GM** — `https://www.u4gm.com/path-of-exile-2/currency`
   - *Why check:* Typically the cheapest direct retail storefront, especially on `100+5` or `1000+50` bundle packs.
   - *Note:* Scrape `/path-of-exile-2/currency`, not `/path-of-exile-2` (which is an overview page).
2. **IGGM & POECurrency.com** — `https://www.iggm.com/poe-2-currency` and `https://www.poecurrency.com/poe-2-currency`
   - *Note:* Sister/white-label storefronts with nearly identical bundle pricing and shared league discount codes (e.g., `FR8` for 8% off during Forbidden Rites).
3. **Overgear** — `https://overgear.com/games/poe-2/divine-orb`
   - *Note:* Fast delivery, ~2x–3.5x P2P pricing.
4. **LootBar** — `https://lootbar.gg/game-items/poe-2-currency`
   - *Note:* Redirects to `lootbar.com`; league labels can lag behind current patch.
5. **MmoGah** — `https://www.mmogah.com/poe-2-currency`
   - *Note:* Consistently among the highest markups on individual Divine Orbs.

### Trackers
- **LootSeller** — `https://www.lootseller.io/path-of-exile-2/` (polls Eldorado.gg every 15m; check status as deployment may occasionally pause).

---

## 2. Verification Checklist When Running a Price Check

1. **Confirm the active league first** via `search_web` (`"Path of Exile 2 current league <year>"`), since sites use different labels (`0.5.5 Event League`, `Forbidden Rites Standard`, `Conquerors of Wraeclast`, etc.).
2. **Separate Softcore vs. Hardcore vs. Standard** — never compare an `Early Access Standard` unit price against an active challenge league price.
3. **Account for checkout fees & minimums** — P2P sites add ~3–10% payment processing fees at checkout and often enforce 250–1,000 orb minimums; retail sites often have 5–10% coupon codes.
4. **Baseline Snapshot (`2026-11-14`, `0.5.5 Forbidden Rites` Late-League SC):**
   - FunPay: `$0.0029 – $0.0034` / Div
   - G2G: `$0.00316 – $0.0035` / Div (Mirror from `$19.00`)
   - Eldorado: `$0.00359 – $0.0050` / Div
   - PlayerAuctions: `$0.00364 – $0.00418` / Div (HC: `$0.043 – $0.049`)
   - U4GM: `$0.00571` / Div (bundles)
   - IGGM / POECurrency: `$0.00638` / Div (`~$0.00587` w/ `FR8`)
   - Overgear: `$0.012` / Div | Odealo: `$0.010 – $0.049` / Div | MmoGah: `$0.679` / Div

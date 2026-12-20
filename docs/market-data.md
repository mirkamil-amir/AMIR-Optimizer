# Market data

How stock universes, quotes and daily history get into the app, from which providers, with which limits. Verified
against the live providers on 2026-10-14 (smoke tests: `PO_LIVE_SMOKE=1 dotnet test --filter LiveProviderSmokeTests`).

## Supported markets and universes

| Market | Universe(s) | Members | Venue (MIC) | Currency | Canonical symbol | Benchmark |
|---|---|---|---|---|---|---|
| United States | S&P 500 | 503 | NYSE / NASDAQ / Cboe | USD | `AAPL`, share classes `BRK-B` | SPY (ETF) |
| Germany | DAX 40 (current, since 2021-09-20) | 40 | XETRA (XETR) | EUR | `SAP.DE` | ^GDAXI |
| Germany | DAX 30 (historical, as of 2021-09-06) | 30 | XETRA (XETR) | EUR | `SAP.DE` | ^GDAXI |
| France | CAC 40 | 40 (39 Paris + ArcelorMittal on Euronext Amsterdam `MT.AS`) | XPAR / XAMS | EUR | `MC.PA` | ^FCHI |
| United Kingdom | FTSE 100 | 100 (Compass and IHG trade in USD, Metlen in EUR: `CPG.L`, `IHG.L`, `MTLN.L`) | LSE (XLON) | GBP | `TSCO.L`, `BT-A.L` | ^FTSE |
| Japan | Nikkei 225 | 224 (the source lists NTT twice) | TSE (XTKS) | JPY | `7203.T` | ^N225 |
| Switzerland | SMI | 20 | SIX Swiss Exchange (XSWX) | CHF | `NOVN.SW` | ^SSMI |
| Spain | IBEX 35 | 35 | Bolsa de Madrid (XMAD) | EUR | `ITX.MC` | ^IBEX |
| Italy | FTSE MIB | 40 | Borsa Italiana (XMIL) | EUR | `RACE.MI` | FTSEMIB.MI |
| Sweden | OMX Stockholm 30 | 30 | Nasdaq Stockholm (XSTO) | SEK | `ATCO-A.ST` | ^OMX |
| Denmark | OMX Copenhagen 25 | 25 | Nasdaq Copenhagen (XCSE) | DKK | `MAERSK-A.CO`, `NDA-DK.CO` | ^OMXC25 |
| Canada | S&P/TSX 60 | 60 | Toronto Stock Exchange (XTSE) | CAD | `RY.TO`, `RCI-B.TO`, `BIP-UN.TO` | ^GSPTSE (Composite) |
| Australia | S&P/ASX 50 | 48 (the source lists 49 rows incl. the fund VAS, removed) | ASX (XASX) | AUD | `BHP.AX` | ^AXJO (ASX 200) |
| Hong Kong | Hang Seng Index | 85 | HKEX (XHKG) | HKD | `0005.HK` (four digits) | ^HSI |
| India | NIFTY 50 | 50 | NSE (XNSE) | INR | `RELIANCE.NS`, `M&M.NS` | ^NSEI |
| Singapore | Straits Times Index | 30 (three trade in USD: `D01.SI`, `H78.SI`, `J36.SI`) | SGX (XSES) | SGD | `D05.SI` | ^STI |
| Norway | OBX | 24 | Oslo Børs (XOSL) | NOK | `EQNR.OL` | OSEBX.OL (Oslo Børs Benchmark) |
| Finland | OMX Helsinki 25 | 25 | Nasdaq Helsinki (XHEL) | EUR | `NOKIA.HE`, `NDA-FI.HE` | ^OMXH25 |
| Belgium | BEL 20 | 20 (19 Brussels + Aperam on Euronext Amsterdam `APAM.AS`) | Euronext Brussels (XBRU) | EUR | `ABI.BR` | ^BFX |
| Portugal | PSI | 17 | Euronext Lisbon (XLIS) | EUR | `GALP.LS` | PSI20.LS |
| Ireland | ISEQ 20 | 20 (Hammerson's Dublin line trades in GBP: `HMSO.IR`) | Euronext Dublin (XDUB) | EUR | `RYA.IR` | ^ISEQ (ISEQ All Share) |
| Austria | ATX | 20 | Wiener Börse (XWBO) | EUR | `EBS.VI` | ^ATX |
| Poland | WIG20 | 20 | Warsaw Stock Exchange (XWAR) | PLN | `PKO.WA` | ETFBW20TR.WA (ETF – no index history at the provider) |
| Hungary | BUX | 17 (Graphisoft Park trades in EUR: `GSPARK.BD`) | Budapest Stock Exchange (XBUD) | HUF | `OTP.BD` | none (no index history at the provider) |
| Greece | FTSE/Athex Large Cap | 24 | Athens Stock Exchange (ASEX) | EUR | `ALPHA.AT` | GD.AT (Athex Composite) |
| Iceland | OMX Iceland 15 | 15 | Nasdaq Iceland (XICE) | ISK | `ARION.IC` | none (no index history at the provider) |
| Israel | TA-35 | 35 | Tel Aviv Stock Exchange (XTAE) | ILS (provider quotes agorot, ÷100) | `TEVA.TA` | TA35.TA |
| South Korea | KOSPI 200 | 200 | Korea Exchange (XKRX) | KRW | `005930.KS` (six digits) | ^KS11 (KOSPI Composite) |
| China | SSE 50 | 50 | Shanghai Stock Exchange (XSHG) | CNY | `600519.SS` | 000001.SS (SSE Composite) |
| Malaysia | FTSE Bursa Malaysia KLCI | 30 | Bursa Malaysia (XKLS) | MYR | `1155.KL` (four digits) | ^KLSE |
| Thailand | SET50 | 51 | Stock Exchange of Thailand (XBKK) | THB | `PTT.BK` | TDEX.BK (ETF – no index history at the provider) |
| Brazil | Ibovespa | 57 (share classes separately: `PETR3.SA`, `PETR4.SA`) | B3 (BVMF) | BRL | `VALE3.SA`, `BPAC11.SA` | ^BVSP |
| Indonesia | LQ45 | 44 | Indonesia Stock Exchange (XIDX) | IDR | `BBCA.JK` | ^JKLQ45 |
| Mexico | S&P/BMV IPC | 33 | Bolsa Mexicana de Valores (XMEX) | MXN | `WALMEX.MX`, `GFNORTEO.MX`, `PE&OLES.MX` | ^MXX |
| South Africa | FTSE/JSE Top 40 | 39 | Johannesburg Stock Exchange (XJSE) | ZAR (provider quotes cents, ÷100) | `NPN.JO` | ^J200.JO |
| New Zealand | S&P/NZX 50 | 50 | New Zealand Exchange (XNZE) | NZD | `FPH.NZ` | ^NZ50 (gross) |
| Türkiye (2026-11-03) | BIST 100 | 96 (members as of August 2025) | Borsa İstanbul (XIST) | TRY | `THYAO.IS`, `ASELS.IS` | XU100.IS; XU030.IS (BIST 30) as an extra benchmark |

**Twenty markets added 2026-10-25.** Every member and benchmark symbol was checked against the price provider that day
(the instrument exists, trades in the recorded currency and has at least a year of daily prices); a sample download of a
year of prices per market and of every benchmark succeeded, with agorot and cents converted to ILS and ZAR. Wikipedia
tables lag corporate events, so the builder records what changed since the pinned revision:
renamed or re-listed members point to today's symbol (`TICKER_CHANGES`: Ryanair `RYA.IR`, Immofinanz → CPI Europe
`CPI.VI`, Santander Bank Polska → Erste Bank Polska `EBP.WA`, CCC → Modivo `MDV.WA`, Mytilineos → Metlen `MTLN.AT`,
OPAP → Allwyn `ALWN.AT`, Kojamo → Lumo Kodit `LUMO.HE`, Alfa → Sigma Foods `SIGMAFA.MX`, CCR → Motiva `MOTV3.SA`,
Eletrobras → Axia `AXIA3.SA`, Embraer `EMBJ3.SA`, Natura `NATU3.SA`, Marfrig/BRF → MBRF `MBRF3.SA`) and members no longer
listed are left out with the reason printed by the build (Golden Ocean, Sonae Capital, Terna Energy, Grupo Elektra,
MultiChoice, BRF, JBS, Eletrobras PNB, Azul PN, Gol, Cielo, Carrefour Brasil). The ATX, WIG20 and FTSE/JSE Top 40 tables
name no tickers, and the ISEQ 20, SSE 50 and LQ45 tables no sectors: those are assigned in the script (company →
ticker/sector, approximate sectors), each ticker checked with the provider. The **Philippines** (PSEi) was evaluated
and left out: the provider has no data for the Philippine Stock Exchange. The Czech Republic and Romania have no usable
Wikipedia constituent table; Taiwan, Saudi Arabia and others have no ECB reference rate.

**Türkiye (added 2026-11-03, D-50).** English Wikipedia lists only the BIST 100's ten largest members; the Turkish list of
Borsa İstanbul companies has the full table ("Bist-100 Bileşenleri": ticker, name, Borsa İstanbul sector and sub-sector),
pinned at revision 38227855. That section was last changed on 2025-08-21 and the index is rebalanced quarterly, so the
file shows the members of August 2025, not today's – the index description says so. 96 rows (not 100); all 96 checked
with the provider on 2026-11-03 (TRY, daily history, current prices). Four needed `TICKER_CHANGES`: Koza Altın → Türk
Altın İşletmeleri `TRALT.IS`, Koza Anadolu Metal → TR Anadolu Metal Madencilik `TRMET.IS`, İpek Doğal Enerji `TRENJ.IS`
(each carries the old listing's full history at the provider) and `IZMDC.IS` (İzmir Demir Çelik; the source has the
typo "IZDMC"). Sectors map Borsa İstanbul's sub-sectors (`BIST_SUBSECTOR`; holdings → Industrials as conglomerates) with
named exceptions (`BIST_OVERRIDES`: Tüpraş refining, the carmakers and appliance makers, Mavi, Şişecam, Astor, and the
gold miner the source lists under coal). The **BIST 30** has no member list under a free licence anywhere, so it is a
benchmark only (`XU030.IS` in `UniverseSeeder.Benchmarks`), not a stock filter. Session 10:00–18:00 Istanbul time;
Türkiye is in the Europe region of the stock chooser.

**Index ETFs.** Twenty markets also have a small universe "<Country> index ETFs" (`ETFCH` … `ETFSG`, checked
2026-10-24; `ETFKR`, `ETFCN`, `ETFBR`, `ETFMX`, `ETFZA`, `ETFNZ`, `ETFPL`, `ETFTH`, `ETFMY`, `ETFID`, checked 2026-10-25;
1–2 funds each, `AssetType.Etf`): exchange-traded funds on the local index, e.g. `CSSMI.SW`, `XIU.TO`, `STW.AX`,
`2800.HK`, `NIFTYBEES.NS`, `ES3.SI`, `069500.KS`, `BOVA11.SA`, `NAFTRACISHRS.MX`, `STX40.JO`. They are a curated list in
`build_universes.py` (not Wikipedia, not index constituents); symbol, name and currency were checked against the price
provider (which labels some of them as equities). The other new markets have no local index ETF with prices at the provider. `SPIC25KL.CO` is a Danish
listed index fund (investeringsforening) rather than a UCITS ETF. Constituent files may carry an optional `type` column
(`Equity` default, `Etf`).

**Benchmark ETFs and indexes (2026-12-06, owner).** Five more curated lists, checked against the price provider that day:
`ETFUS` (26 US-listed funds, each with its own venue in `US_ETF_VENUES` – broad market `DIA`, `QQQ`, `IWM`, `VTI`; the
eleven S&P 500 sector SPDRs `XLK` … `XLC` and `VGT`; semiconductors `SOXX`, `SMH`; thematic AI/robotics `BOTZ`, `AIQ`,
`ROBO`; world/regional `URTH`, `ACWI`, `EFA`, `EEM`, `VT`), `ETFDE` (`EXS1.DE` DAX, `SXRT.DE` and `EXW1.DE` EURO STOXX 50),
`ETFFR` (`CW8.PA` MSCI World), `ETFGB` (`ISF.L` FTSE 100) and `ETFJP` (`1321.T` Nikkei 225, `1306.T` TOPIX). What a fund
tracks is in its industry text ("Exchange-traded index fund (S&P 500 Communication Services sector)"), an index's too
("Stock index (DAX – the 40 largest companies …)", from `UniverseSeeder.BenchmarkTracks`, rewritten on every start);
Atlas shows it in the Tracks column of both tabs – the index and a few words on what it holds. `UniverseSeeder.Benchmarks` adds the indexes `^GSPC`, `^DJI`, `^NDX`, `^IXIC`, `^RUT`,
`^SOX`, `^STOXX50E` and `^N100` (the two euro-area indexes are placed on Frankfurt and Paris in `Markets.IndexVenues`).
`IRBO` was checked and is no longer listed; no MSCI World index level is used (the provider gives it no currency).

All currencies of the newer markets (CHF, SEK, DKK, CAD, AUD, HKD, INR, SGD, NOK, PLN, HUF, ISK, ILS, KRW, CNY, MYR, THB,
BRL, IDR, MXN, ZAR, NZD) have ECB reference rates, so prices,
analyses, portfolio values and backtests convert exactly like the earlier markets (`FxService`, dated rates).

The DAX 30 list is a fixed historical composition (the 30 members before the expansion to 40), shown as
"DAX 30 (historical)" and never mixed up with the current DAX 40. Renamed tickers point to today's listing
(Daimler → `MBG.DE`, Deutsche Post → `DHL.DE`); members that no longer trade (Covestro `1COV.DE`, Hino `7205.T`) stay
in the list and show "No price available".

### Exchanges added at run time (AMIR-80, D-90)

Besides the built-in venues, an administrator can add an exchange through Matrix Pilot's download card: Pilot names a
listing's Yahoo-style symbol (e.g. `2330.TW`) and the exchange's country; Matrix asks the price provider to describe the listing
(`IMarketDataProvider.DescribeListingAsync` – Yahoo chart meta: exchange name, currency, IANA time zone, today's regular
session, a price), checks the country against `Countries` and that exchange rates exist for the currency
(`FxService.NewCurrencyProblemAsync`), and shows "New exchange …" on the card. Confirming stores it in `AddedMarketVenues`
(unique suffix) and registers it in `Markets` (`Markets.Register`, loaded on start by `AddedVenueLoader`), then adds the
listings and starts the download. An added exchange has no index or benchmark, uses the provider's session (no holidays, no
history of session changes), is not covered by Alpha Vantage, is listed in Atlas's markets once it has instruments and is not
drawn on the background map. Its currency is converted with ECB rates when the ECB publishes it, else with daily Yahoo
market closes (`docs/currency.md`). Built-in venues are never replaced; an exchange is removed only in the database.

### Exchanges ready in advance and second exchanges (D-91)

Twelve exchanges are defined in code without a constituent list (`Markets.ReadyVenues`, checked against Yahoo on 2026-12-20
with one listing each): KOSDAQ `.KQ`, Shenzhen `.SZ`, BSE `.BO`, Taiwan Stock Exchange `.TW`, Taipei Exchange `.TWO`, Saudi
Exchange `.SR`, Qatar `.QA`, Dubai Financial Market `.AE`, Boursa Kuwait `.KW` (quotes in fils, stored in dinars), Santiago
`.SN`, Bolsas y Mercados Argentinos `.BA` and Prague `.PR`. A stock there can be added like any listing (Pilot's card, an
upload); its trading hours are defined with it, it has no index or benchmark and is listed in Atlas once it has
instruments. Four countries have two exchanges: when a new listing has no price under the suffix typed, Pilot's download check
tries the same code on the other one (`Markets.SiblingSymbols`: 8299.TW → 8299.TWO) and says so on the card.

### Constituent sources and licence

All constituent lists come from pinned Wikipedia revisions (CC BY-SA 4.0), recorded per index in `indices.csv`
(source, URL with `oldid`, revision, licence, verification date) and per stock (`MetadataSource`):

| Index | Page | Revision |
|---|---|---|
| S&P 500 | en: "List of S&P 500 companies" | 1379247819 |
| DAX 40 | en: "DAX" | 1373844817 |
| DAX 30 (historical) | en: "DAX" | 1042710912 (2021-09-06) |
| CAC 40 | en: "CAC 40" | 1379195393 |
| FTSE 100 | en: "FTSE 100 Index" | 1377721311 |
| Nikkei 225 | de: "Nikkei 225" (the English article has no constituent table) | 271092994 |
| SMI | en: "Swiss Market Index" | 1380694390 |
| IBEX 35 | en: "IBEX 35" | 1369000118 |
| FTSE MIB | en: "FTSE MIB" | 1381720123 |
| OMX Stockholm 30 | en: "OMX Stockholm 30" | 1356511453 |
| OMX Copenhagen 25 | en: "OMX Copenhagen 25" | 1381674834 |
| S&P/TSX 60 | en: "S&P/TSX 60" | 1363917062 |
| S&P/ASX 50 | en: "S&P/ASX 50" | 1368805713 |
| Hang Seng Index | en: "Hang Seng Index" | 1377881667 |
| NIFTY 50 | en: "NIFTY 50" | 1379683379 |
| Straits Times Index | en: "Straits Times Index" | 1373209403 |
| OBX | en: "OBX Index" | 1356511451 |
| OMX Helsinki 25 | en: "OMX Helsinki 25" | 1356511455 |
| BEL 20 | en: "BEL 20" | 1380911122 |
| PSI | en: "PSI-20" | 1381076092 |
| ISEQ 20 | en: "ISEQ 20" | 1362357822 |
| ATX | en: "Austrian Traded Index" | 1356511363 |
| WIG20 | de: "WIG20" (the English article has no constituent table) | 270643862 |
| BUX | en: "BUX" | 1356511092 |
| FTSE/Athex Large Cap | en: "FTSE/Athex Large Cap" | 1366728259 |
| OMX Iceland 15 | en: "OMX Iceland 15" | 1337461510 |
| TA-35 | en: "TA-35 Index" | 1362844669 |
| KOSPI 200 | en: "KOSPI 200" | 1379902632 |
| SSE 50 | en: "SSE 50 Index" | 1356509131 |
| FTSE Bursa Malaysia KLCI | en: "FTSE Bursa Malaysia KLCI" | 1356927985 |
| SET50 | en: "SET50 Index and SET100 Index" | 1358079040 |
| Ibovespa | pt: "Lista de companhias citadas no Ibovespa" | 70162555 |
| LQ45 | en: "LQ45" | 1370624740 |
| S&P/BMV IPC | en: "Indice de Precios y Cotizaciones" | 1364117964 |
| FTSE/JSE Top 40 | en: "FTSE/JSE Top 40 Index" | 1343081092 |
| S&P/NZX 50 | en: "S&P/NZX 50" | 1381776750 |

Only the FTSE MIB table lists ISINs (kept); for all other indices the ISIN column is empty (never derived). Index providers' official lists are licensed
data; Wikipedia was chosen because its licence allows redistribution with attribution.

### Sectors

`sector` is an approximate GICS-style sector (11 groups) so that one sector filter works across markets; `industry`
keeps each source's own classification (GICS sub-industry for S&P 500 and CAC 40, Prime Standard sector for DAX, ICB
sector for FTSE, Nikkei industry translated from German). The mappings live in `tools/universe-builder/build_universes.py`
and are approximate where schemes differ (e.g. ICB "Household goods" spans two GICS sectors; company-level overrides
are listed in the script). Two sources have no usable sector: the Straits Times Index table lists none, and the Hang
Seng sub-index "Commerce & Industry" spans every non-financial sector – for those members the sector is assigned in the
script from each company's main business (approximate; the Hang Seng sub-index is kept as `industry`).

### Updating constituents (no code change)

Three ways, from most to least routine:

1. **Admin UI** – Admin settings → Instrument catalogue → *Update index constituents*: upload a CSV
   (`symbol,name,country,exchange,mic,currency,sector,industry,isin`, canonical symbols) with its source. The index's
   membership is replaced; former members stay in the catalogue with their prices. Audited. API:
   `POST /api/v1/admin/catalogue/universes/{code}`.
2. **Override directory** – set `Universes__Directory` to a folder with `indices.csv` and `<CODE>.csv` files (same
   format as the bundled ones); they take precedence over the bundled files on the next start.
3. **Rebuild the bundled files** – `python3 tools/universe-builder/build_universes.py --latest` fetches the current
   Wikipedia revisions, maps sectors and validates symbols; review the diff, commit, redeploy. The API re-imports an
   index whenever its file content changes (SHA-256 stored in `MarketIndex.ContentHash`).

After any update, run a quote refresh (Admin overview → *Refresh prices now*) and check the coverage table.

## Providers

| Provider | Role | Markets | Key | Limits (verified 2026-10-14) | Price kind |
|---|---|---|---|---|---|
| **Yahoo Finance** (unofficial chart + spark endpoints) | default for quotes and history | all 36 venues, index levels (not the Philippines; no BUX, OMX Iceland 15, WIG20 or SET history) | none | unpublished; client starts at most one request per 125 ms with ≤ 8 in flight (≤ 8/s, `MarketData:Yahoo`); spark accepts ≤ 20 symbols | delayed quotes during trading (typically 15+ min), session closes otherwise |
| **Alpha Vantage** | optional alternative (Admin settings → provider) | US, Xetra `.DEX`, Paris `.PAR`, Amsterdam `.AMS`, London `.LON`; **no Tokyo, no index levels** | `ALPHAVANTAGE_API_KEY` (server only) | free key: **25 requests/day**, ~1 request/s; adjusted daily series is premium | end of day (`GLOBAL_QUOTE` gives the last trading day only) |
| **Mock** | offline demos and all automated tests | every symbol | none | none | **SIMULATED**, flagged everywhere |

Stooq was evaluated earlier and is blocked by a bot challenge; it is not supported (and must not be bypassed).

**Who sees provider names.** Only administrators: the admin overview and settings, the provider cards, active source
and job sources on the Market data page, the sidebar data status and the news-source table. Regular users see neutral
labels ("Stored prices", "Historical estimate", "reference rates", "Market data") and every backend message they can
receive (quote descriptions, refresh results, sync logs, optimizer/ML diagnostics, FX notes and errors) is worded
without a provider name. Simulated data is still labelled **SIMULATED** everywhere. The JSON fields (`priceSource`,
`fxSource`, `source`) are kept for reproducibility of stored runs; they are just not rendered for users. Article
publishers and Wikipedia attribution stay visible (licence requirement).

**Alpha Vantage key.** Configured in `.env` (`ALPHAVANTAGE_API_KEY`) and passed to the API container as
`MarketData__AlphaVantage__ApiKey`; locally use user-secrets. It never reaches the browser: the admin overview only
shows "Key configured" and the remaining daily requests; provider error messages redact the key. A free key cannot
keep 900+ quotes current (25 requests/day), so Yahoo stays the default and Alpha Vantage is limited by the client to
its daily quota (`MarketData__AlphaVantage__DailyRequestLimit`, default 25); sign-in cycles then refresh only tracked
instruments within half of the remaining budget.

## Symbol mapping

Canonical symbols follow Yahoo conventions (table above); `SymbolMapper` (`Application/MarketData/Markets.cs`)
translates per provider:

| Canonical | Yahoo | Alpha Vantage |
|---|---|---|
| `AAPL`, `BRK-B` | unchanged (`BRK.B` → `BRK-B`) | unchanged |
| `SAP.DE` | unchanged | `SAP.DEX` |
| `MC.PA` / `MT.AS` | unchanged | `MC.PAR` / `MT.AMS` |
| `TSCO.L`, `BT-A.L` | unchanged | `TSCO.LON`, `BT-A.LON` |
| `7203.T` | unchanged | not covered |
| `RCI-B.TO` | unchanged | `RCI-B.TRT` |
| `NOVN.SW`, `ITX.MC`, `RACE.MI`, `ATCO-A.ST`, `MAERSK-A.CO`, `BHP.AX`, `0005.HK`, `M&M.NS`, `D05.SI` | unchanged | not covered |
| `^GDAXI` etc. | unchanged | not covered |

**Currency units.** London prices are quoted in pence (Yahoo `GBp`, Alpha Vantage pence); `CurrencyUnits` converts
them to pounds before storage (Johannesburg cents, Tel Aviv agorot and Kuwaiti fils likewise), so every stored price is in its ISO currency. The quote refresh also rejects a price
that differs from the last known one by more than a factor of 20 (unit errors) and any quote whose currency differs
from the listing currency.

## Quotes: automatic loading, cache, refresh

```
sign-in (approved user) ──► QuoteRefreshService.RequestCycleAsync ──► background job (one at a time, de-duplicated)
                                     │                                   ├─ quotes for all catalogue instruments, stale first,
                                     │                                   │  Yahoo spark batches of 20 (≈ 45 requests, ~30 s)
                                     │                                   └─ daily history of tracked instruments behind the last
                                     │                                      completed weekday? → incremental download (no full re-download)
stock page ──► cached quotes immediately ──► POST /stocks/quotes/refresh for visible rows that are missing or cached
row button ──► POST /stocks/{symbol}/quote/refresh (force, 30 s cooldown)
admin ──► POST /admin/catalogue/quote-refresh;  scheduler (every 12 h) ──► same cycle
```

* **De-duplication:** a sign-in starts a cycle only if none is running and the last one was requested more than
  `MarketData:Quotes:CycleMinIntervalMinutes` (15) ago; otherwise it reuses that cycle.
* **Cache window:** quotes retrieved within `FreshForMinutes` (15) are reused; the UI marks older ones "cached".
* **How far back:** a download without an explicit start (sync default, the scheduled refresh with
  `MarketData:DefaultHistoryYears`, a stock added to the watchlist) begins at today − 5 years − 1 month
  (`PriceHistory.DefaultDownloadStart`), so the 5-year chart always has its starting price; exactly five years was a
  day or two short on every fresh download. Histories stored before are completed by the next sync (the gap before the
  first stored day is fetched).
* **History downloads (sync jobs):** the stored date range of every symbol of a job is read in one query, the provider
  downloads run ahead in parallel (`IMarketDataProvider.HistoryParallelism`: Yahoo 8, Alpha Vantage 1) while the
  database work stays sequential and in job order, and the latest quotes are fetched afterwards in batches (20 per spark
  request) instead of one request per symbol. A period with no trading day (before a recent listing: Yahoo answers HTTP
  400 "Data doesn't exist") is stored as "no prices in this period", not as a failure. Measured on the development stack
  (2026-10-25, 100 stocks without stored prices, five years each): 1.4 s per symbol before, 0.36 s with 4 requests/s,
  0.18 s with 8/s once stored prices are released from the DbContext after each symbol (the time per symbol had grown
  from 0.14 to 0.31 s during a job). History cannot be downloaded 20 symbols per request: Yahoo's multi-symbol endpoint
  (spark) returns plain closes only – no adjusted closes (dividends), no open/high/low/volume and no currency.
* **Rate limits:** page and single refreshes share a per-user limit (60/min); ≤ 200 symbols per page refresh (a full page of the stock list; it was 100, so 200-row pages could not refresh – fixed 2026-11-02); the
  provider throttles itself. A rejected Yahoo batch is retried once, then fetched symbol by symbol.
* **States shown to users:** *Delayed quote* (last trade within 30 minutes), *Last close* (session finished or stored
  daily close), *cached*, *stale* (older than `StalePriceDays` business days), *SIMULATED*, *No price available*.
  Each price shows when it applies (exchange time) and when it was retrieved. Nothing is called live or real-time.
* Quotes are stored per provider (`LatestQuotes`); analyses use only the active provider's data (no mixing).

## Market Data pages

`/market-data` (Stocks), `/market-data/etfs`, `/market-data/indexes` and `/market-data/currencies` list the **whole
catalogue**, not only tracked instruments: an instrument nobody has downloaded yet is "Not tracked" with a Download button
(a download makes it tracked). The first column is the name, the ticker under it (D-81). ETFs show what each tracks
(**Tracks**) and indexes and ETFs what each is **used for** – the market lists it is the benchmark of, the default
benchmark, the user's own portfolios that use it (`GET /api/v1/benchmarks`, D-86). Each page has the same list – search,
rows per page, first/previous/next/last (`RangePager`, shared with the stock chooser) inside a box that scrolls under a
fixed header – and its own sync for administrators: tracked stocks, ETFs or indexes (`SyncRequest.AssetTypes`), or every exchange rate of the FX source paired with the active price source
(`POST /api/v1/fx/sync`, gaps only). Latest prices show each instrument's own trading currency, never converted; the
"Original price currency" column names it (code and name; Yahoo's pence/cent/agorot quotes for London, Johannesburg and
Tel Aviv are stored in pounds, rand and shekels – `CurrencyUnits`). "Last download" is when the newest stored prices
arrived, or the reason when the latest download attempt failed (the latest attempt per instrument, `GetStatusAsync`;
it once read only the newest 500 log rows overall, so most rows showed "—"). History length: 1, 3, 5, 10 years or
**All available** (start 1900-01-01, so the provider's first trading day decides – Yahoo returns e.g. Altria from 1962; for stored instruments only the older
part is added). **Download all** (administrators, owner 2026-12-06) is each page's main button: one job with every stock,
ETF or index of the page up to the latest price – tracked ones refreshed, not-tracked ones without prices fetched for the
chosen history (`SyncRequest.IncludeNotTracked`); instruments an administrator switched off stay off. One instrument
alone: the Download/Refresh button in its row. On Currencies it downloads every missing exchange rate. A name opens the instrument's page with
its price history (`/stocks/:symbol`, "Back to Atlas" returns to the tab; D-87).
Counts are split by type and tracking (`lib/instrument-counts.ts`): a tab badge shows the tracked and not tracked instruments ("1,888
tracked · 270 not tracked"), a note above the list says why instruments are not tracked (`describeNotTracked`: never
downloaded – listed from an index's members; a download was tried but brought no prices; or switched off by an
administrator, prices kept), the line above the list each type's tracked and not tracked instruments, the catalogue total and how many have
prices ("Stocks: 1,863 tracked · 262 not tracked · ETFs: 25 tracked · 8 not tracked · 2,158 in the catalogue, 1,888 with
prices"). Downloads show the Matrix loader with progress and the job's types ("… of 1,918 tracked instruments (1,863
stocks, 25 ETFs, 30 indexes)" – the scheduled refresh takes every tracked instrument, indexes included, so its total is
not the Stocks & ETFs count), the last symbol and how many downloads wait (downloads run one at a time,
so a manual download can wait behind the scheduled refresh; backtests, comparisons and ML runs have lanes of their own and do not wait); exchange-rate downloads use the same panel
(`MarketDataStatusDto.FxDownloadRunning`). The stock chooser's market counts are distinct instruments
(`MarketDto.Instruments`), so "All markets" equals "All sectors"; the navigation's stale badge counts tracked
instruments only.

## Daily history

Unchanged from earlier versions: incremental downloads with a 7-day overlap, normalization (`PriceNormalizer`),
adjusted closes when the provider supplies them (Yahoo yes, Alpha Vantage free tier no), full re-download when
adjustments change (the adjustment factor, adjusted close ÷ close, of an overlapping date moves by more than 0.05 %,
`MarketDataService.AdjustmentChanged`; a moved close alone – a bar stored during the session and re-downloaded after the
close – is not an adjustment and once re-downloaded the full history of 354 stocks in one job, 2026-11-02 – a new dividend or split back-adjusts all earlier adjusted
closes; the refresh keeps the series consistent). This is routine: the Market data table shows such a sync as "OK" with
the note "History refreshed … after a dividend or split adjustment" in its tooltip. Users fetch history for up to 50 selected stocks at once; ML experiments and comparisons queue
missing history (e.g. an index benchmark) automatically before they run.

What is stored per instrument (bars, first/last date, latest retrieval, adjusted or not) is kept in `PriceCoverage`: each
upsert rewrites the instrument's row from its bars, and the API rebuilds all rows on start, so prices changed outside the
application (SQL, restore, import) are reflected after the next start. The market-data status reads it instead of every
price; its recent jobs leave out the per-instrument logs (`GET /market-data/jobs/{id}` has them; Atlas loads them when a job
is opened).

**Asking before an analysis (missing-data dialog).** The ML experiment, backtest and optimization forms first call
`POST /market-data/check` with the stocks, benchmark, period (ML: the history years; backtest/optimization: the start minus
the lookback, as the backtest loads it) and analysis currency (`DataReadinessService`). It lists, per stock, prices that start
later than needed (more than 7 days) or end more than the stale threshold before the end, and per currency the exchange-rate
ranges not stored (`FxService.MissingRatesAsync`). When something can be downloaded the dialog asks: **Download and continue**
(`POST /market-data/download-missing` queues price jobs of ≤ 50 stocks – the incremental sync adds older history before the
stored range – and starts the background FX download; the dialog polls the check and starts the analysis once complete),
**Continue without** (the analysis excludes or shortens as it explains), or **Cancel**. Older prices already requested from
the source without result are marked as unavailable (younger listing) and not offered again. Any approved user may use both
endpoints (the same 50-symbol rule as manual syncs; data-provider names are not exposed).

## Analyses and currencies

Stocks of different currencies can be combined: prices are converted into the analysis currency with the dated ECB rate
(`FxService`, rules in [currency.md](currency.md)). In a single-market analysis in that market's own currency a foreign
benchmark is replaced by the market's index (SPY → ^GDAXI for DAX stocks in EUR) with a note.

## Known limitations

* Yahoo is unofficial (personal, non-commercial use) and may change or throttle without notice.
* No real-time data, no FX conversion, no corporate-action processing in paper holdings, no exchange holiday
  calendar (staleness counts weekdays).
* Constituent lists are snapshots: no point-in-time membership → survivorship bias in every backtest.
* Alpha Vantage free tier: 25 requests/day, no Tokyo, no index levels, no adjusted closes.

## Price history ranges and news

Chart ranges and period changes are described in [watchlist.md](watchlist.md); news providers, their terms and the event comparison in [financial-news.md](financial-news.md). Neither adds a new price source: both read the stored prices of the active provider.

## Company descriptions

Shown in the stock-detail panel and on `/stocks/{symbol}` (`CompanyOverview`), served by
`GET /api/v1/stocks/{symbol}/profile` (`CompanyProfileService`).

* **Source:** the lead section of the company's Wikipedia article via the Wikimedia REST API
  (`/api/rest_v1/page/summary/{title}`), text licensed **CC BY-SA 4.0** and always shown with source link, licence and
  retrieval date. The article is the one linked in the pinned constituent table the catalogue was built from
  (`wiki` column, stored as `Asset.ReferenceArticle`, e.g. `en:Apple Inc.`), so no name search and no ticker guessing is
  involved. References into another language edition (Nikkei 225 comes from German Wikipedia) are resolved to the English
  article through the interlanguage link when one exists. Coverage of the seed files: S&P 500 502/503, DAX 40/30, CAC 40
  and FTSE 100 all members, Nikkei 225 196/224.
* **Listings without an article (AMIR-62, D-71, owner 2026-12-02):** about 330 of 2,221 companies (e.g. 4IG.BD; many
  in Budapest, Istanbul, Seoul, Kuala Lumpur, Jakarta, Tel Aviv, Iceland). They get the business summary of their Yahoo
  Finance profile (`quoteSummary` module `assetProfile`, `YahooProfileProvider`), requested by the listing's own ticker
  (reference `yahoo:<SYMBOL>` in `CompanyProfiles.Reference`) – never a name search. Shown as published with "Yahoo
  Finance company profile" linked, "© Yahoo, personal non-commercial use" and the retrieval date. It shares the analyst
  data's session (cookie and crumb under Matrix's own User-Agent) and throttle; if Yahoo starts blocking, the overview
  reports the error – it is never worked around. Wikipedia stays the source wherever the catalogue links an article.
* **Not usable (verified 2026-10-15):** Alpha Vantage `OVERVIEW` answers "premium endpoint" for the configured key.
  Yahoo `assetProfile` answered HTTP 429 then; it works since 2026-12-02 (see above and D-71).
* **Cache:** table `CompanyProfiles` (one row per listing, separate from quotes). A description is reused for 30 days, a
  "not found" for 7 days, an error is retried after 15 minutes; one fetch per listing at a time; a failed refresh keeps
  the earlier text and marks it stale. A changed catalogue reference or a different source (e.g. simulated → Wikipedia)
  invalidates the entry.
* **Statuses:** `Available`, `NotFound` (missing page, disambiguation page, extract shorter than 40 characters),
  `NoReference` (an index or ETF), `Error` (source unreachable, HTTP error, rate limit,
  malformed JSON, timeout 20 s), `NotConfigured`. The UI shows "Company description is currently unavailable." with the
  reason; it never shows invented text or the ticker as a description.
* **Configuration:** `MarketData:Profiles:Wikipedia:Enabled` (default true; compose `PROFILES_WIKIPEDIA_ENABLED`),
  `MarketData:Profiles:Yahoo:Enabled` (default true; compose `PROFILES_YAHOO_ENABLED`; off in tests and e2e),
  `MarketData:Profiles:Mock:Enabled` (simulated text for tests/e2e only; compose `PROFILES_MOCK_ENABLED`). Requests send a
  descriptive User-Agent as Wikimedia asks and are throttled to one per 200 ms.
* `Asset.Description` is a legacy column that was never populated; it is no longer exposed.

## Company figures (fundamentals)

Columns **Revenue**, **Revenue growth**, **CAP**, **EBIT/EBITDA** (one column, "$56M/$50M"), **ROIC**, **PE** and **FCF** of the stock list (Choose stocks / New portfolio, inline as width
allows and always in Full screen), served by `GET /api/v1/stocks/fundamentals?symbols=…` (≤ 200, one page;
`FundamentalsService`). Formulas: F-FUN-001..006 in [formula-reference.md](quant/formula-reference.md).

* **Source:** Yahoo Finance fundamentals time series (`/ws/fundamentals-timeseries/v1/finance/timeseries/{symbol}`,
  `YahooFundamentalsProvider`), no key and no session crumb – unofficial like the chart API (personal, non-commercial use
  only). Since 2026-11-25 (AMIR-41) every concept the source knows (`YahooFundamentalsConcepts`: 105 income-statement,
  145 balance-sheet, 123 cash-flow) for fiscal years (`FY`), fiscal quarters (`Q`) and trailing twelve months (`TTM`),
  plus dated trailing valuation values (market cap, EV, P/E, P/B, P/S, EV/EBITDA). Four requests per listing (one per
  statement, one for valuation), one at a time, 250 ms apart – about 1 listing per second, ≈ 37 minutes for the
  catalogue. Probe of 2026-11-25 (AAPL, JPM, 7203.T, SAP.DE, 005930.KS, 25 years requested): 138–194 concepts reported
  per company, **at most 4 fiscal years and 5 quarters** (the source keeps no more), about 1,650 values per company
  (≈ 12× the 25 concepts fetched before). Figures the stock list does not use are stored for later cards and ML.
* **Not used (verified 2026-11-23):** Alpha Vantage `OVERVIEW` is premium-only for the configured key; SEC EDGAR XBRL
  `companyfacts` works (US filers only, with filing dates) but is not wired in yet.
* **Fetching:** reads never wait for the source. `ScheduledFundamentalsRefresh` queues every company whose figures are
  missing or due one minute after start and then every 6 hours (the first run covers the whole catalogue, about 2,200
  companies ≈ 37 minutes at four requests each; later runs only figures older than a day). Missing or due listings of a page someone is looking
  at go to a second queue that `FundamentalsRefreshWorker` always serves first (a listing waiting in the full run is moved
  ahead, never fetched twice); they are reported as `Pending`, the UI shows "…" (also while a new page loads) and asks
  again every 2 s. Config `MarketData:Fundamentals:ScheduledRefresh:Enabled` (default true; compose
  `FUNDAMENTALS_SCHEDULED_ENABLED`, off in tests and e2e), `InitialDelaySeconds` (60), `IntervalHours` (6).
  Valuation figures are refreshed after 1 day (one request), statements after 7 days (`StatementsTtl`, all four requests;
  AMIR-49: ~3,100 instead of ~8,900 requests a day), "not found" after 7 days, errors after 15 minutes. An empty
  valuation answer is followed by a full fetch before a listing counts as "not found". A failed refresh keeps the earlier
  figures (served with a note).
* **History is kept (AMIR-41):** a fetch never deletes figures (`FundamentalsHistory.Merge`). Only changes are written (AMIR-53):
  an unchanged value is not touched, a changed value or currency (a restatement) closes the stored row
  (`SupersededAtUtc`) and adds a new current one, and a period the source no longer returns stays current and is marked
  once with `MissingSinceUtc` (cleared if it comes back). Only the fetched part is compared – a daily valuation-only fetch
  never marks statements missing (`IFundamentalsProvider.ValuationConcepts`) – and a weekly statements answer identical
  to the last one (`FundamentalsFetchStates.StatementsFingerprint`, SHA-256 of the rounded figures) is not compared at
  all. "Last confirmed" stays exact without per-row rewrites: a row's `RetrievedAtUtc` gets its last confirmation (the
  previous fetch of its part) when it is superseded or marked missing; for an open row it is its part's retrieval in the
  fetch state (`StatementsRetrievedAtUtc` or `RetrievedAtUtc`, `FundamentalsHistory.LastConfirmed`). Before 2026-12-01
  every refresh rewrote `RetrievedAtUtc` on every row (~3.3 million updates a run, the table grew 727 → 919 MB). Because the source keeps only about four years
  and five quarters, this is the only way older periods accumulate. `FirstSeenAtUtc` records when a value was first
  retrieved here (rows from before 2026-11-25: their last retrieval) – a point in time for later analyses, not the
  publication date. "Not found" after earlier figures keeps them, served with a note. The stock list reads only current
  values of the 15 concepts it computes from (`FundamentalMetrics.Concepts.All`, years and trailing values).
* **Gaps the source leaves (2026-12-20, Taiwan listings):** revenue reported only as operating revenue is used as revenue,
  the basis saying so (F-FUN-003/005); a missing market cap is estimated by Matrix as last stored close × shares
  outstanding at the latest fiscal year end, marked ≈ and "estimated by Matrix" on hover, also used for the Size label
  (F-FUN-019). The accounting card still reads total revenue only.
* **Currencies:** the API returns amounts in the currency the source reports – the trading currency for CAP, the
  reporting currency for statement figures (Bank of Georgia: GEL, listed in GBP). The stock list shows CAP, EBIT/EBITDA,
  FCF and Revenue in its price currency with the latest ECB reference rate (the same `GET /fx/board` rates as the
  converted price column; a comparison only, not the fiscal-year rate); without a rate (e.g. GEL) the amount stays in its
  own currency and the hover says why. London pence are normalized to pounds.
* **Financials:** banks, insurers and exchanges (sector Financials) report no EBIT/EBITDA and ROIC is not meaningful for
  them, so their row shows **EBT/PPOP** (pre-tax income / operating revenue − non-interest expense) and **ROE**, labelled
  in the cell (F-FUN-007/008). Bank figures (operating revenue, non-interest expense, net interest income, tangible book
  value, credit-loss provisions) were added on 2026-11-23; `IFundamentalsProvider.ConceptsChangedAtUtc` makes the scheduled
  run fetch every listing fetched before that once more.
* **Accounting card (AMIR-41):** the stock-detail panel and the stock page opened from Radar (`/stocks/:symbol`, AMIR-42)
  show **Accounting** as the second tab of the stock card (Price history · Accounting · Analyst data, AMIR-59), served by `GET /api/v1/stocks/{symbol}/financials` (`GetFinancialsAsync`,
  `FinancialStatements`; unknown symbol → 404). Years or quarters (newest first) × Income / Balance sheet / Cash flow /
  Ratios. The latest valuation figures (market cap, EV, P/E, forward P/E – analyst estimates –, P/B, P/S, EV/EBITDA)
  come with the same response but are shown as their own line right under the price (stock page price card, stock-detail panel
  header), values in bold (`ValuationFacts`, AMIR-60, owner 2026-12-02; until then at the bottom of the Accounting panel), each dated on hover. Amounts stay in the company's reporting currency (no conversion: rates of different years
  would mix); a figure reported in another currency than its row is shown as "—" with the reason. Reported rows are as
  published; rows never reported are left out; ratios (F-FUN-009..018, per-year ROE/ROIC) are null with the reason on
  hover. Financials get bank lines (net interest income, non-interest expense, credit-loss provisions; insurers:
  policyholder benefits and claims, total expenses) and their own ratios instead of gross/EBIT/FCF margins, ROIC, debt/equity
  and the current ratio (AMIR-56): ROE, ROTE, ROA, pre-tax and net margin, equity/assets, payout and shareholder return
  (fiscal years only); banks also cost/income and net interest share; insurers – recognised by reporting policyholder
  claims – claims/revenue and expenses/revenue, approximations because the source has no earned premiums (no loss or
  combined ratio, no CET1 or Solvency II ratio). One "Revenue growth" row: against the year before in
  the Years view, against the previous quarter in the Quarters view (seasonal swings included). ROE and ROIC
  in the Quarters view are the quarter's own return, not annualised (F-FUN-014). Period columns empty in the chosen statement are hidden. Pending figures are asked for again every 2 s.
* **Stock card (AMIR-59, owner 2026-12-02):** price history, accounting and analyst data are one card with a tab bar on
  top (`StockDataCard`; arrow keys, Home and End move between tabs; each tab's explanation is its tooltip). Only the
  chosen panel is rendered, and the choice stays while stepping through stocks. Until then price history and accounting
  sat side by side with a draggable edge (`SplitRow`, removed).
* **Statuses:** `Available`, `Pending`, `NotFound`, `Error`, `NotApplicable` (ETFs, indices), `NotConfigured`. A metric
  without inputs is `null` with the reason (e.g. ROIC of banks and insurers, which report no EBIT) – shown as "—" with the
  reason on hover, never 0.
* **Configuration:** `MarketData:Fundamentals:Yahoo:Enabled` (default true; compose `FUNDAMENTALS_YAHOO_ENABLED`),
  `MarketData:Fundamentals:Mock:Enabled` (simulated figures for tests/e2e only; compose `FUNDAMENTALS_MOCK_ENABLED`).

## Stock labels

Every listed company gets up to eight labels (AMIR-65, D-72), each from stored data only and each stock compared with the
other stocks **of its own market** (ISO country of the listing) that Matrix covers – the index members, not the whole
exchange. Formulas F-CLS-001..008 in [formula-reference.md](quant/formula-reference.md); code `StockClassifier` (pure)
and `StockLabelService` (inputs, freshness, storage).

| Dimension | Labels | From |
|---|---|---|
| Style | Value · Blend · Growth | B/P, E/P, S/P ranks (≥ 2), top/bottom 30 % |
| Size | Large cap · Mid cap | market cap in EUR, first 70 % of the market Large (MSCI), the other index members Mid; no Small cap |
| Momentum | High momentum · Low momentum | 12-1 return of adjusted closes, top/bottom 30 % |
| Volatility | Low volatility · High volatility | one-year volatility, bottom/top 30 % |
| Quality | High quality · Low quality | ROE and low debt/equity (financials: ROE), top/bottom 30 % |
| Dividend | High dividend · No dividend | trailing cash dividends ÷ market cap, top 30 % of payers; 0 paid |
| Cycle | Cyclical · Sensitive · Defensive | sector, Morningstar super-sectors |
| Blue chip | Blue chip | Large cap and profitable in each of the last three fiscal years |

* **Peers and gaps:** a ranked label needs at least 10 stocks of the market with the input (`StockClassifier.MinPeers`),
  so the Netherlands (2 listings) gets none. Inputs must be fresh: valuation figures ≤ 90 days, trailing figures ≤ 400
  days, fiscal years ≤ 550 days, last price ≤ 10 days old. A missing or stale input gives no label with the reason; it is
  never filled in. Amounts in another currency are converted to EUR with the dated rate of each figure (`FxService`).
* **Storage:** `StockClassifications`, one row per company and dimension (label or null, value, percentile, peer group and
  count, explanation, as-of date, simulated flag) – derived reference data, replaced as a whole by each run.
  `ScheduledStockLabelRefresh` recomputes 5 minutes after start and every 12 hours (`MarketData:Labels:ScheduledRefresh`:
  `Enabled`, compose `LABELS_SCHEDULED_ENABLED`, off in tests and e2e; `InitialDelaySeconds` 300, `IntervalHours` 12);
  administrators can run it now with `POST /api/v1/admin/stock-labels/recompute`.
* **API:** `GET /api/v1/stocks?label=Value&label=Large%20cap` (any label of a dimension, every dimension named),
  `GET /api/v1/stocks/labels?country=&index=` (every label with definition and count in the chosen markets),
  `GET /api/v1/stocks/{symbol}/labels` (each dimension with its numbers and explanation). Stock list rows carry `labels`.
* **UI:** Choose stocks has a folded "Labels" group in the filter and a Labels column; the stock page and the stock-detail
  panel show a Labels card with the explanation of every dimension.
* **Single listings:** Atlas › Add asset (administrators, `POST /api/v1/assets`) adds one listing outside the indices
  (e.g. a new IPO such as ANT). Its market, MIC and currency follow from the symbol's venue (no suffix = United States), so
  the market filter and the labels find it; listings added before 2026-12-03 get their market at the next start.
* **Cross-filtered counts:** every count of the filter panel (regions, markets, indices, sectors, labels) comes from
  `GET /api/v1/stocks/facets` (same parameters as `/stocks`) and applies every other filter but not its own group's ticks,
  like a dashboard: it says how many stocks the list would show with that entry ticked as well; entries with none are
  dimmed. Each label dimension is its own group. A region adds up its markets (a stock listed in one market and in an
  index of another counts in both).
* Labels describe the past and are not recommendations; they are not used by optimizations, ML Optimizations or
  the reality check (style limits in Math Optimization follow in AMIR-66).

## Analyst data

Third tab of the stock card (AMIR-59, owner's decision D-70): what analysts think of a company, **as published by the
source – not a recommendation by Matrix and not investment advice**. The disclaimer is shown above the figures and comes
from the API (`StockAnalystDto.Disclaimer`). Nothing here feeds an optimization, an ML Optimization or a language model.

* **Source:** Yahoo Finance quote summary (`/v10/finance/quoteSummary/{symbol}`, modules `recommendationTrend`,
  `financialData`, `upgradeDowngradeHistory`, `price`; `YahooAnalystProvider`), unofficial and for personal,
  non-commercial use like the other Yahoo endpoints. It needs a session: a cookie from `fc.yahoo.com` and the crumb
  issued for it (`/v1/test/getcrumb`), kept for 6 hours in `YahooCrumbSession` and renewed once when the source rejects
  it (HTTP 401/403). The cookie is sent by hand (the HTTP handler keeps none), never logged or returned.
* **Shown:** (1) **ratings** – the counts of strong buy / buy / hold / sell / strong sell of one month only, the
  latest with ratings: the current month, or the most recent of the three earlier months the source also returns when the
  current one is empty, labelled with its month ("The latest month with ratings"); a refresh without ratings keeps the
  last stored ones (AMIR-61, owner 2026-12-02); (2) **consensus** – the source's average rating (1 = strong buy …
  5 = strong sell), its label and the number of analysts (a label without an average is the source's placeholder for
  "no analysts" – e.g. "strong_buy" with average 0 for 4IG.BD – and is dropped; a listing with nothing else to show is
  reported as without analyst coverage); (3) **price targets** – average,
  median, lowest and highest in the listing's trading currency (pence → pounds via `CurrencyUnits`); (4) **rating
  changes** – upgrades, downgrades, initiations etc. by named firms with their price targets, newest first (the 200 most
  recent are served; a `SearchableTable`). Each firm's latest target, if set in the last twelve months and outside the source's
  current range of analyst targets (below its lowest or above its highest), is tagged "below/above consensus range", with
  the range on hover and a count under the table (`outlierChanges`/`targetOutlier` in `lib/analyst.ts`, AMIR-63, owner
  2026-12-02; on 2026-12-02: 698 of 8,184 firms' standing targets, 286 companies – comparing every change of the year
  would have tagged 4,303 replaced targets too) – a neutral marker of one firm's view,
  e.g. GLJ Research's $24.86 on TSLA against a range of $128.11–$600; older targets are not compared with today's range. The source lists rating changes mostly for US companies (none for the
  Frankfurt, London and Tokyo listings probed on 2026-12-02; only 7 of 44 German listings have any, ALV.DE none). Without
  rating changes the tab says so; European listings say explicitly "No rating changes from the source: it lists them
  almost only for US companies, hardly ever for European listings" (`noRatingChangesMessage`, AMIR-64).
* **Storage:** `AnalystSnapshots` – one row per listing, replaced by every refresh (latest data only, also the fetch
  state: status, attempt, retrieval, last error); `AnalystRatingChanges` – events, inserted once (unique per listing,
  source, time and firm) and never rewritten. Shared reference data, cascade-deleted with the asset.
* **Refresh: daily.** The company-figure worker (`FundamentalsRefreshWorker`) fetches both for each queued listing
  (`AnalystService.RefreshAsync`, only when due): after 1 day when available, 7 days when the source has none, 15 minutes
  after an error. Opening the tab queues a missing or due listing ahead of the rest ("Pending", asked again every 2 s);
  the scheduled run (`ScheduledFundamentalsRefresh`, every 6 hours) queues every company whose data are due, so all
  ~2,300 companies are refreshed once a day (one request per listing, 2 per second ≈ 20 minutes). A failed refresh keeps
  the earlier data with a note.
* **Statuses:** as for company figures (`Available`, `Pending`, `NotFound`, `Error`, `NotApplicable` for ETFs and
  indices, `NotConfigured`); `GET /api/v1/stocks/{symbol}/analyst`, unknown symbol → 404, sign-in required.
* **Configuration:** `MarketData:Analyst:Yahoo:Enabled` (default true; compose `ANALYST_YAHOO_ENABLED`),
  `MarketData:Analyst:Mock:Enabled` (simulated data for tests/e2e only; compose `ANALYST_MOCK_ENABLED`; symbols with
  "FAIL"/"MISSING" fail or have none, US symbols get three rating changes).

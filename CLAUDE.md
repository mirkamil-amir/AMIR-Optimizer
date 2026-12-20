# Matrix – Claude Code notes

@AGENTS.md

## Claude-specific

- Skills: `/run-app` (start + verify the stack), `/ship-change` (checklist after any change), `/ml-experiment`
  (run ML Optimizations through the API, backtest/compare them within a portfolio, report honestly); subsystem skills
  `/quant-formulas`, `/optimization-backtesting`, `/market-data-fx`, `/ml-pipeline`, `/portfolio-accounting`,
  `/platform-architecture`, `/maintain-knowledge` (see AGENTS.md › Skills).
- Matrix Pilot is a chat copilot for the whole app (D-88, owner 2026-12-06; docs/matrix-pilot.md): a panel docked on the
  right, opened with the header button "Pilot" (administrators until the owner sets `Pilot__Access=ApprovedUsers`, AMIR-77), that stays open while the user moves
  through the app. It reads through tools (AMIR-73) and runs optimizations and backtests as unsaved drafts (AMIR-74); it prepares actions – save, create a
  portfolio, Arena comparison, trade proposal, simulated trades – that run only when the owner presses the card's button
  (AMIR-76: nothing saved, created or traded without that confirmation; waiting cards stay listed above the message box and a
  newer card replaces an older one for the same thing, AMIR-78). The panel's left edge resizes it (AMIR-78). It screens every stored data point, searches the web for names and facts with
  their sources (never prices), prepares price downloads and searches for the best portfolio with a held-out check year (AMIR-79, D-89). A listing on an
  exchange Matrix lacks brings that exchange and its currency along (AMIR-80, D-90: provider facts, Yahoo market closes for
  currencies the ECB does not publish). Its questions
  come as choice cards (one click, or several ticked). Label answers as
  AI-written, show the tools used, show the test script as "Test script – not an AI". The old Pilot tab was removed in
  AMIR-72; `…/pilot` addresses open the portfolio's View, `/pilot` opens Lens.
- UI names: "Math Optimization" (`/portfolios/:id/optimize`, an `OptimizationRun`) and "ML Optimization"
  (`/portfolios/:id/ml-optimize`, an `MlExperiment` linked to that portfolio) – two tabs of a portfolio with one shared
  layout (D-79, D-80): sub-tabs Optimizations · Arena · Trade · Trace (`OptimizerTabs`). Optimizations has a step bar (Model
  Selection → Stock Review → Mandate → Solve / Learn → Result → Backtesting → Save; each step shows only In process, Done or
  Waiting, and a bar under it fills from left to right), one screen per step: Model Selection (`…/optimize`, card "Model":
  only method, covariance, lookback, risk-free rate; `?from=<run>` starts from that run), Stock Review (`?step=stocks`, the
  equity universe), Mandate (`?step=mandate`: card "Mandate" – benchmark, costs, rebalancing, position limits, then the
  group ranges – then Validate – check + trial run – and Next), Solve (`?step=solve`, estimated progress bar, Next), Result
  (`…/optimize/:runId`: change figures, allocation, change bars, Next; Pattern: model check first; Learn is in process while
  the experiment runs), Backtesting (`…/:runId/backtest`: this optimization only) and Save (`…/:runId/save`). **Nothing is
  stored until Save (owner, 2026-12-04, D-80):** Solve/Learn send `draft: true`, the result and its backtests are held in
  memory (`UnsavedResults`, 24 h, lost on restart); Save stores them. Arena (`…/optimize/arena`) opens on its form – Strategy A and B, any two saved optimizations, then Face off; an
  earlier comparison only when picked (D-83) – and Trade (`…/optimize/trade`) opens on one card –
  choose a saved optimization, Create trade proposal, then the proposal with New trade proposal back to the card (D-84); Trace (`…/optimize/trace`,
  `…/ml-optimize/trace`) lists that tab's own saved runs; a saved run opens there as a read-only record
  (`…/trace/:id`: Model Selection, Stock Review, Mandate, Result, backtests – nothing runs from it) and Optimizations always
  starts a new one (D-81). No earlier-mandates
  list (removed 2026-12-04). Company names before tickers everywhere (`lib/company-names.ts`, D-81); results in `ResultSection`s, never tabs – secondary ones folded with a summary, D-74; "What your result means" last. Keep both pages alike when changing
  one. Backtesting and Comparison work on any optimization of one portfolio. Use these names in explanatory UI text, docs and
  tests; navigation uses the branded labels below (owner's choice, 2026-10-27, D-47).
- Navigation labels (`SECTION_NAMES` in `lib/navigation.ts`, shared by sidebar and tabs): top bar Core · Wire · Radar · Atlas · Codex · Lexicon · Settings; sidebar
  Lens (the user's portfolios as its sublist: indented, smaller Geist) · Forge (D-74: one navigation layer per scope – a portfolio's sections are only its tabs;
  Trace, Rewind and Arena across portfolios open from Lens). Portfolio tabs: View · Solver · Pattern ·
  Ledger (Backtesting, Arena, Trade and Trace belong to Solver and Pattern since D-77/D-79; Ledger's sub-tabs keep plain names). Each entry's `hint` gives the plain name (Backtesting, …) as tooltip and
  `aria-description`; page titles, docs and explanatory text keep the plain names. Buttons: a section's main action
  echoes its tab (Forge portfolio, Solve, Learn patterns, Rewind, Face off) and section links say "Open <tab>"; money,
  deletion, data, account and admin actions stay literal (D-47). Every tab stays under `/portfolios/:id/…` (no
  Performance or Holdings tab: their charts, cards and the positions table are on the Overview, each once; no efficient
  frontier there). A page title that repeats the tab or sidebar entry right above it is screen-reader only
  (`PageHeader titleHidden`). Long tabs: summary first, a sticky jump bar of their sections (`components/section-index.tsx`),
  secondary `ResultSection`s `collapsible` with a `summary`; messages are `Notice` action / warning / note (D-74). The app name is just "Matrix" (no tagline; "MatrixView" until 2026-11-01, D-49). The background world map (`components/world-map.tsx`) is decorative and `aria-hidden` (the markets it shows are named
  on the pages; no header map control since 2026-11-11, owner – it always frames automatically); pages light markets with `useMapHighlight`, stock interactions use `useMapSignal`. The camera is a
  CSS transform set imperatively (`lib/map-camera.ts`) – never put camera positions into React state or context.
- Start-up globe (`components/globe-intro.tsx`, `components/globe-canvas.tsx`, `lib/globe.ts`, `lib/intro.ts`, D-56):
  Matrix's own dotted globe with arcs between the catalogue's exchanges, gold accents and dot-matrix city markers, drawn
  by our code on a canvas from the Natural Earth outlines – never third-party artwork, footage or code. Always dark. **The sign-in page is the globe screen** (`GlobeScreen` in `pages/auth.tsx`: globe
  left of the sign-in panel, above it on narrow screens; same form, labels and messages as before); after sign-in it grows
  and fades into the app. Signed-in users get the Enter intro once per browser session: it keeps turning until they
  choose "Enter" (focused, so the Enter key works; owner, 2026-11-10) while the app stays inert underneath. Still frame
  with reduced motion; the Enter intro is off in Settings › Appearance and skipped by automated browsers unless `?intro=1`.
- No decorative icons (the owner finds them childish): buttons, navigation, badges, alerts, empty states and toasts are
  text only. Icons only where they are the control itself (fold/sort/pager arrows, remove ×, phone menu, delete bin).
  The mark is a 3 × 3 grid of dots – the front of a 3 × 3 × 3 cube of 27 balls (`lib/cube.ts`, D-62), only in the app's
  top-left corner and on the landing pages (above the name); no frame, one colour – the skin's brand colour on light
  surfaces, the light text colour on dark ones (`--mark-ink`). The logo is the thinking indicator: while work is in
  progress (any `MatrixLoader` or `WorkingPanel` on screen, `components/matrix-loader.tsx`) it opens into a round ball
  like the globe and tumbles while its layers twist, then untwists back into the grid (`lib/thinking-mark.ts`, drawn by
  `lib/cube-animator.ts`); the loaders show the same small tumbling ball. Never a spinner, no glow. Explanations use `InfoTip of={label}` – the label itself shows the tip on hover/focus, unmarked (no ⓘ, no underline).
- Typography: `.heading-display` (Sora) only for page titles, section headings and the wordmark; `.font-nav` (Sora too,
  chosen from nine options) for the top bar and sidebar; body, tables and figures stay Geist. Sidebar and top-bar entries magnify near the
  pointer (`lib/nav-zoom.ts`, CSS variable set imperatively); the selected entry stays enlarged. Text outside cards must stay readable over the map: put dense lists on `.map-surface`.
- Long lists: `SearchableTable` (search, paging, first/last, scroll under a fixed header, optional `fullScreen`); big matrices: `PannableArea` +
  windowed rendering + Full screen. Never a plain list that grows with the data – see `/platform-architecture`
  › "Frontend lists and large grids".
- Disk: the Podman VM disk file (`~/.local/share/containers/podman/machine`) grows with every image build and never
  shrinks by itself; when the Mac runs out of space, `podman machine ssh sudo fstrim -av` returns the VM's free blocks
  (2026-10-24: 47 → 20 GB) without deleting anything. Never prune volumes (the development database lives in one).
  Free space automatically when the disk is (nearly) full – `./scripts/free-space.sh` (`--check` before builds, < 10 GB
  → run it; `--restart-vm` when podman cannot connect); one image build at a time; anything beyond the script needs a yes.
- Integration tests in Rider/IDEs: Testcontainers reads `~/.testcontainers.properties` (Podman socket,
  `ryuk.disabled=true`) – set up on this machine; without it every integration test fails.
- Browser checks: Playwright from `frontend/portfolio-dashboard` against http://localhost:5173 (dev) or 8081
  (containers) with screenshots into the scratchpad; delete throwaway specs afterwards. Anything that creates
  accounts or runs must use `./scripts/e2e.sh`, never the development stack.
- The development database contains the user's data. Before any destructive SQL: dry run, backup
  (`pg_dump` into `../PortfolioOptimizer-backups/`), transaction, and report what was deleted.
- Commit only when asked, on a feature branch; `main` receives the user's merged pull requests. Ask before every
  commit and every push – approval is per change, never carried over (owner, 2026-10-30; `/ship-change` step 13).
  Branches `<type>/amir_<n>_<description>` (lowercase, underscores, never hyphens), PR titles and commit subjects
  `<type>(AMIR-<N>): <Description>` (e.g. `chore(AMIR-1): Commit, branch naming and disk space rules`), next
  free number from AMIR-1 on, types feat/fix/chore/docs/refactor/perf/test/ci (`/ship-change` step 14).

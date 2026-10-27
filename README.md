# AlgoTrader

AlgoTrader is a modular .NET 8 financial research platform for collecting and preserving market, macroeconomic and documentary data, investigating anomalies, and evaluating historical signals with explicit temporal controls. The current priority is data qualification before predictive-model validation. Data collection uses configured free-provider access; optional OpenAI and search integrations have separate costs and remain opt-in.

## Validation status

| Area | Validated scope | Boundary |
| --- | --- | --- |
| Lot 1 | Completed requirements, source/schema audit and evidence baseline: 124 requirements with traceability and owned follow-ups | Completion of the certification foundation, not certification of every requirement |
| Lot 2 | Issued `CertifiedForDeclaredReferenceScope`: fixed ten-instrument daily historical reconstruction and Windows reference-deployment recovery | Current retained captures; global Lot 2 and full Data Backtest-Ready certification remain ungranted |
| Lot 3 | Temporal safety controls for the inherited reconstruction scope; PR #35 merged | Real macro/document corpus completeness and strict historical factor availability remain excluded |
| Lot 4 | Operational reference workflows; PR #34 merged | Exercised local/API/storage scope; full global release remains ungranted |
| Lot 5 | Issued `CertifiedForDeclaredResearchDataScope`: portable frozen datasets, purge/embargo and independent market-window replay | Same accepted R&D scope; predictive performance, live execution and global certification remain ungranted |

Additional Lots 3–4 P0/P1 controls and their remaining qualification limits are documented in the [Quant QA supplement](docs/certification/QUANT_SUPPLEMENT_REPORT.md). Issued certificates remain unchanged.

The [Lot 6 market baseline](docs/RESEARCH_BASELINE.md) adds an explicit offline learning experiment on that accepted basket: five-session downside labels, purged quarterly retraining, retained models and independent replay. Its first market-only result does not beat the prevalence references; predictive validation remains unestablished.

The [price-only directional increment](docs/DIRECTIONAL_RESEARCH.md) adds separate Down / Stable / Up probabilities with stability bounds based on the current level, trailing volatility and recent trend. It preserves the original downside reference and issued certificates. Its exploratory model does not beat the per-asset frequency comparator; predictive validation remains unestablished.

The existing Lot 2 certificate already covers the declared retrospective R&D use. Later lots reuse its retained evidence. See [certification status and evidence](docs/certification/README.md) and the [Lot 5 research-data dossier](docs/certification/LOT5_RESEARCH_DATA.md) for scope, reproducibility and remaining boundaries.

The [configurable static technical score](docs/STATIC_TECHNICAL_SCORING.md) describes the current market state. A separate [five-session historical projection](docs/STATIC_FORWARD_PROJECTION.md) estimates conditional probabilities and amplitude, with explicit past-validation reliability, chronological candidate selection and frequency fallback. The [executed comparison](docs/STATIC_FORWARD_VALIDATION.md) corrects the state/horizon mismatch but does not establish directional trading advantage.


## Current ML research decision

The campaign through PR #54 does not establish predictive advantage. The matched 63-session ranking ablation does not demonstrate fundamental contribution over technical history. Its feature groups are research proxies, not an audit of every deployed expert. Keep the old certification scopes and target identities separate from these experiments.

The registered new-issuer feasibility screen passes on 106 monthly dates. Native replay finds 18 SHW completeness discrepancies; restricting the candidate panel to decision-time native-complete, numerically matching features leaves 104 supported dates. This remains conditional feasibility, not an admitted learning dataset. The follow-up retained-source/formula and all-action qualification freezes a conditional historical subset of 1,669 rows across 97 dates. Accounting replay has no numerical disagreement, but independent vendor/filing accuracy and historical investability remain unqualified. The registered three-model experiment on this subset is now complete: technical Ridge IC 0.098727, combined Ridge 0.093154 and fixed momentum -0.016649 over thirty dates. Neither registered incremental claim passes its adjusted uncertainty/stability gate. No model is promoted; stop tuning these reused periods. See the [frozen-panel experiment](research/new-panel-ranking/README.md). The [operational ranking journal](research/prospective-ranking/README.md) adds fixed-model before-outcome recording and an explicitly simulated historical rehearsal; the [provider capture integration](research/prospective-ranking/LIVE_FEED.md) now implements raw-source replay and local activation commands. Actual account entitlements, authenticated captures and live registration remain unverified. News and sentiment stay excluded. See the [campaign closure and decision gates](research/ML_CAMPAIGN_STATUS.md) and [new-panel pilot](research/new-panel-pilot/README.md). Existing historical CI/certification figures below refer to their cited executable sources, not the latest head or global predictive validation.

## Architecture

Four business APIs expose separate routes and workers, with shared composition and provider-independent persistence contracts. SQLite adapters implement the selected local storage backend. The compatibility Host exposes the combined surface.

| Application | Responsibility | Development port |
| --- | --- | --- |
| Data.Api | Market/macro collection, documents, archives, source versions and calendars | 5190 |
| Analysis.Api | Macro, Equity, News, Risk and manual verified aggregation | 5191 |
| Research.Api | Discovery, historical studies, datasets, quantitative models and backtests | 5192 |
| Trading.Api | Strategies, order intents, configuration and state | 5193 |

Specialist stores own Macro, Equity, News, Risk and Aggregation data. Research/industrial stores retain additional platform and trading duties. API separation does not imply independent deployments or distributed transactions. See [architecture and data model](docs/PROJECT_ARCHITECTURE_AND_DATA_MODEL.md), [dependency boundaries](docs/CLEAN_ARCHITECTURE.md) and [operations](docs/OPERATIONS.md).

## Build and run

Install the .NET 8 SDK (CLI or a compatible Visual Studio installation) and restore NuGet dependencies.

```sh
dotnet restore AlgoTrader.sln
dotnet build AlgoTrader.sln -c Release --warnaserror
dotnet test AlgoTrader.sln -c Release --no-build
dotnet run --project src/AlgoTrader.Data.Api
```

Set `ALGOTRADER_ADMIN_TOKEN` in the process environment. Business `/api/*` routes require the same value in `X-Admin-Token`; public health probes are `/health/live` and `/health/ready`. Swagger is available at `/swagger` in Development. Benchmark.Api has a separate access boundary and should be run in a controlled environment.

Configure provider credentials through environment variables: `TWELVEDATA_API_KEY`, `ALPACA_API_KEY_ID`, `ALPACA_API_SECRET_KEY` and `FRED_API_KEY`; `ALPHAVANTAGE_API_KEY` supports supplementary provider checks. Optional extraction/search use `OPENAI_API_KEY` and `BRAVE_API_KEY`. Do not commit secrets. Nested configuration uses double underscores, for example `Research__Enabled`.

Collection and paid research workers are disabled by default. Enable only the intended workflow and coordinate writers when sharing databases. See [API guide](docs/API_GUIDE.md), [provider setup](docs/DATA_PROVIDERS.md) and [cost controls](docs/COST_CONTROLS_V13.md).

## Data and research conventions

- Twelve Data is the primary historical provider; Alpaca is a fallback and a separate comparison source. Alpha Vantage provides supplementary weekly checks. A successful import is not financial qualification.
- The certified Lot 2 basket is AAPL, XOM, SPY, QQQ, VGK, EWJ, EWH, SHY, TLT and GLD, daily USD, 2016-01-01 through 2026-10-16. It differs from the default eight configured ETF proxies.
- Its explicit price rule corroborates Twelve Data raw closes with retained Yahoo captures after split-basis normalization. Alpaca consolidated closes remain a separate diagnostic.
- Split-only and gross event-close reinvestment calculations are validated for that retained corpus. Optional vendor adjusted close is a separate field; its presence does not automatically qualify a dataset or change every backtester.
- `HistoricalReconstruction` permits explicitly declared later captures for retrospective research. `StrictObservedAsOf` additionally enforces observed availability where implemented. Today's factor captures cannot prove historical availability.
- Phase A anomaly research is retrospective. Phase B predictive evaluation needs separately qualified publication/availability, labels, training cutoffs and walk-forward inputs. A fixed ex-post basket is not a survivorship-free historical index universe.

Documentary metadata, captured full text, macro vintages and market prices have distinct provenance and coverage requirements. The reference recovery's nonmarket stores start empty; their backup does not certify real macro/news/equity corpora. See [research validation](docs/RESEARCH_VALIDATION.md).

## Verification

The qualified combined source `d4e4d192` passed all 13 `push`/`pull_request` workflow executions: 1,236 NUnit tests and 202 Python tests, with 91.8% global C# coverage and 100% changed-source coverage. Both main CI runs issued the Lot 5 dossier after requalifying the temporal and operational controls. The downloaded dossier was independently checked against the exact source, 54,260 production series points, forty asset/window datasets and the portable source/feature archive. These results identify that executable source; later documentation edits do not create a new financial qualification.

- [Qualified push CI](https://github.com/dali1919/AlgoTrader/actions/runs/39312795147) and [pull-request CI](https://github.com/dali1919/AlgoTrader/actions/runs/39312804044).
- [Issued research-data dossier](https://github.com/dali1919/AlgoTrader/actions/runs/39312795147/artifacts/12216977936) and [scope/reproduction guide](docs/certification/LOT5_RESEARCH_DATA.md).
- [Inherited Windows recovery evidence](docs/certification/LOT2_REFERENCE_CERTIFICATE.md).

Both 80% C# coverage gates remain mandatory. No trading alpha, profitability, live broker execution, high availability or certification of an unobserved installation is established.

## Documentation

Use the [documentation index](docs/README.md) for setup, architecture, providers, research and qualification. The README describes current capabilities; dated audits, campaign reports and earlier increment guides retain historical context in their own documents and Git history.

The [technical ML architecture](docs/ML_TARGET_ARCHITECTURE.md) separates fifty unweighted features, a calibrated LightGBM challenger, descriptive context and an injectable feature/model store. Its optional monthly research lifecycle retains candidate/current models with paired chronological validation and rollback; predictive advantage remains unestablished.

[Configurable multiclass forecasts](docs/TECHNICAL_MULTICLASS_FORECASTS.md) add separate class probabilities for simultaneous short, medium and long horizons. JSON controls horizons, classes/boundaries, feature selection, training/calibration settings and predeclared algorithm/fold selection; defaults are five classes at5/63/252 sessions.

The [technical learning workflow](docs/TECHNICAL_LEARNING_EXECUTION.md) audits retained OHLC, executes eligible development recipes with a bounded search, exports external-asset probabilities and paired date-block diagnostics, and provides prospective registration/journaling commands. Actual market readiness and financial blockers are recorded separately from software CI success.

[Executed market results, 21 October 2026](docs/TECHNICAL_LEARNING_RESULTS_2026-10-21.md): ten OHLC reconstructions qualified; short-horizon search completed. Relative Brier improvement is 2.49% on development and 1.11% on external assets, whose uncertainty interval includes zero. Medium/long recipes remain blocked; predictive validation is not established.

[Medium/long research profiles](docs/TECHNICAL_HORIZON_UNBLOCKING.md) preserve those primary blockers and add explicit three-class exploratory recipes with reduced history requirements, bounded inherited grids, nonoverlapping-decision diagnostics and complete native-validated grouped forecasts. Operational execution and scientific confirmation are reported separately.

[Executed three-horizon results](docs/TECHNICAL_HORIZON_RESULTS_2026-10-21.md): medium/long exploratory fitting and complete native forecasts now run. Their external Brier skills are -2.96% and -9.85%, respectively, below the frequency reference; these candidates remain scientifically unvalidated.

[Probability selection and fallback](docs/TECHNICAL_SELECTION_GUARD.md) adds a configurable purged inner validation stage for medium/long exploratory profiles. It chooses raw or calibrated probabilities only when both proper scores improve over the reference; insufficient support or an unsuccessful comparison explicitly serves the reference. Native ablations, serving modes and selection evidence remain visible. This changes the development protocol, not the historical evidence or scientific acceptance requirements.



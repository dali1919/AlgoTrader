# V8 Historical training and leakage-resistant validation

> Earlier feature-increment guide. Use the [documentation index](README.md), [current data model](PROJECT_ARCHITECTURE_AND_DATA_MODEL.md) and [accepted Lot 1/Lot 2 status](certification/README.md) for current scope. Historical implementation/validation statements below are limited to this increment; they do not establish predictive-model qualification.

Historical version guide. Current topology, validation status and limitations are maintained in [Architecture and data model](PROJECT_ARCHITECTURE_AND_DATA_MODEL.md) and [the dated audit](ARCHITECTURE_AUDIT_2026-10-14.md).

## What is implemented

- Four **retrospective case definitions** (Ukraine 2022, COVID-19, Iran 2026, Fed tightening 2022). Their dates and references are NOT training labels or proof that a model could have anticipated them.
- Point-in-time feature gate: for each decision, every feature must match an HTTPS-sourced historical signal with `AvailableAt` and `PublishedAt` not later than `AsOf`.
- Outcome maturity gate and embargo: outcomes must be known before the training cutoff. Chronological, nonoverlapping evaluation blocks.
- Refit of the existing logistic event model on each eligible training window. Test-block predictions are out of sample. Brier score, prevalence baseline, log loss.
- A conservative **500 unique asset hard limit**. No automatic collection of 500 symbols.
- Illustrative, close-to-close, first-symbol-only long/cash trading proxy with turnover cost, drawdown and buy-and-hold comparator. **Not** a production backtester or economic-impact model.
- SHA-256 digest of decision data and a JSON report.
- Synthetic regression tests for temporal leakage, out-of-sample folds and asset cap.

## Running

```powershell
dotnet test tests/Unit/AlgoTrader.HistoricalValidation.Tests
dotnet run --project tools/AlgoTrader.ValidationRunner -- armed-conflict decisions.json signals.json adjusted-prices.json report.json
```

Inputs are JSON arrays with record fields from `HistoricalDecision`, `HistoricalSignal`, `HistoricalPrice` in `src/AlgoTrader.Prediction/HistoricalValidation.cs`. Every decision's `FeatureNames` must have a corresponding signal whose numeric `Value` equals the decision's feature and whose publication/availability timestamps are no later than the decision date. Outcomes must have a genuine `OutcomeKnownAt`.

## Case-study protocols (to be populated with independently sourced archived data)

| Case | Pre-event test interval | Anchor date | Ex-ante sources |
|---|---|---|---|
| Ukraine | 2021-11-01 to 2022-02-23 | 2022-02-24 | UK Parliament; Estonian intelligence report (dated 2022-02-15) |
| COVID-19 | 2020-01-09 to 2020-03-10 | 2020-03-11 WHO pandemic characterization | WHO contemporary publications |
| Iran 2026 | 2026-01-01 to 2026-02-27 | 2026-02-28 conflict escalation | Contemporary archived reporting; verify all dates and event definitions before labeling |
| Fed tightening | 2021-11-01 to 2022-03-15 | 2022-03-16 decision | Federal Reserve dated FOMC statements and calendars |

**Do not train on these four famous positive cases alone.** Build many comparable positive AND negative rolling windows (including crises that never materialized), across independent time periods and geographies. Separate event occurrence probability from conditional asset impact. For Fed decisions, use market expectations and *surprise* relative to consensus, not just the announced change. Use ALFRED vintages rather than revised macro values. News article publication timestamps must be independently verified; present-day GDELT search results do not establish what was accessible in 2020/2022.

## Important limits / acceptance criteria

1. No real historical training dataset is bundled: no claim of trained Ukraine/Iran/COVID prediction or realized out-of-sample profitability.
2. Backtesting proxy reuses close-to-close returns for multiple decisions; overlapping windows can inflate results. It does not simulate market hours, FX, dividends, slippage, corporate actions, liquidity, shorting or execution latency. Replace with event-driven portfolio accounting before trading use.
3. Feature evidence is provided by caller. HTTPS URLs and timestamp fields are checked but archived publication dates and content authenticity are **not independently verified** by the code.
4. A famous crisis used for model selection cannot simultaneously be called an untouched holdout. Pre-register event definitions, feature sets, thresholds and validation windows; keep a final unseen test period.
5. .NET SDK is unavailable in the authoring environment: the project is not compiled or test-executed here.
6. Strongly recommended initial instrument basket: 12-20 liquid proxies for global equities, US/European government bonds, Brent/WTI, gold, USD, EUR and relevant sectors. Source and license each dataset.

## Sources

- https://commonslibrary.parliament.uk/research-briefings/cbp-9401/
- https://raport.valisluureamet.ee/2022/en/russian-armed-forces/russia-is-ready-for-war/
- https://www.who.int/news/item/29-06-2020-COVIDtimeline
- https://www.federalreserve.gov/monetarypolicy/fomccalendars.htm
- https://theprint.in/world/oil-back-to-pre-war-levels-as-hormuz-traffic-rebounds-us-tries-to-reassure-gulf-allies/2969658/

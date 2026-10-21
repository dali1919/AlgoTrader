# Technical learning execution

The executable pilot now connects retained-input qualification, preparation, bounded configuration search, native out-of-sample observation exports, paired uncertainty diagnostics and a prospective journal. Financial blockers are retained as results. A successful workflow means that the audit executed; inspect `summary.json` and each audit before interpreting training readiness.

## Retained-data qualification

`scripts/qualify-technical-ohlc.py` accepts only the existing compressed and decoded corpus trust anchors. It reads original TwelveData OHLC, original hash-bound Yahoo chart bytes and the retained US calendar. It compares **all four** native OHLC fields with Yahoo prices reconstructed to the native split basis. Every expected session must exist exactly once. Price tolerance is the versioned reference rule `0.01 + 0.0001 * abs(native price)`, independently for each field. Disagreement in high/low/open blocks the instrument even when closes agree.

Accepted native prices are divided by the captured subsequent split factors consistently across OHLC. No dividend-reinvestment wealth index, adjusted close substitution, interpolated candle, rounded price or fabricated volume is used. Volume remains explicitly unqualified. The output records the transformation, capture hashes, calendar hash, per-instrument comparisons, mismatch examples and a hash-bound receipt for exactly the exported file.

This establishes a bounded **current-vintage vendor OHLC reconstruction** where the checks pass. It does not establish historical-as-known availability, exchange-authoritative prices, point-in-time universe membership, total returns or live execution quality. Availability at the retained calendar close is the explicit retrospective simulation convention. Existing Lot certificates and their scope remain separate.

## Run the fixed pilot

The [medium/long research profiles](TECHNICAL_HORIZON_UNBLOCKING.md) add explicit three-class exploratory recipes alongside the preserved primary specifications. The default execution policy can now assemble a native-validated mixed five/three/three-class bundle when those selected recipes complete.

```bash
dotnet build tools/AlgoTrader.Technical.ML.Runner/AlgoTrader.Technical.ML.Runner.csproj --configuration Release --warnaserror
python3 scripts/run-technical-learning.py \
  --corpus docs/certification/evidence/lot2/scoped-reference-deployment/corpus/retained-corpus.json.gz \
  --output research-results/technical-learning-001 \
  --runner dotnet tools/AlgoTrader.Technical.ML.Runner/bin/Release/net8.0/AlgoTrader.Technical.ML.Runner.dll
```

The runner audits the asset roles declared in `scope.json`. `execution-policy.json` configures recipe names, template filenames, per-recipe minimum purged history and native trial timeout; `--execution-policy` selects another explicit policy. The default attempts four recipes independently. Only SPY/QQQ/VGK enter fitting; EWJ/EWH are scored after configuration selection if qualified. AAPL/XOM/SHY/TLT/GLD remain inventory only. Missing qualification, history, classes or folds blocks that recipe. A blocked primary specification never silently becomes its exploratory alternative. All files use new output directories.

The dedicated GitHub workflow executes this command offline against the repository corpus and retains `technical-learning-pilot` for 90 days. It does not fetch provider secrets or schedule forecasts. The final `summary.json` lists actual qualification, training/search eligibility and blockers. Training is conditional on actual preparation success, not workflow success.

## Search and reproducibility

Preparation now writes an exact `RequestSha256` and derives the dataset ID from the input hash. Previously generated receipts without that request hash must be regenerated. The search CLI accepts only a matching ready preparation:

```bash
python3 scripts/technical-learning.py search \
  --preparation research-results/short-preparation-001 \
  --policy research/technical-learning/selection-policy.json \
  --output research-results/short-search-001 \
  --runner dotnet tools/AlgoTrader.Technical.ML.Runner/bin/Release/net8.0/AlgoTrader.Technical.ML.Runner.dll
```

One search covers one horizon. The default grid has 18 unique configurations: two feature sets times one logistic and eight LightGBM settings. The policy controls the grid, budget and seed. Threshold/target/seed searches are rejected. Every trial archives its request, native log, outcome and failure. Selection requires every declared fold and minimizes the row-weighted development log-loss difference versus past frequencies. Exact ties prefer logistic, then Core14, then fewer leaves/iterations, then stable configuration ID.

These fold scores are **development scores once used for selection**. No untouched test or prospective success is claimed. Native campaigns still predeclare their forecast algorithm/fold before scoring; the outer research search explicitly selects configurations from development campaigns.

## Native external evaluation and observation evidence

`TechnicalTrendCampaignRequest.EvaluationSeries` optionally supplies qualified instruments excluded from both training and calibration. Duplicate external symbols and overlap with training symbols are rejected. The training-frequency reference uses its pooled training distribution for unseen assets.

Each completed native campaign writes `observations.jsonl`: exact symbol, decision, outcome-availability time, observed class, calibrated probabilities, reference probabilities, target/model IDs, horizon, algorithm, fold, cohort and model knowledge time. `report.json` distinguishes `Results` from `ExternalResults`. Exported probabilities come from reopened native artifacts.

The fixed pilot completes selection before adding EWJ/EWH to an evaluation request. The selected configuration is refitted on the same training/calibration scope for external scoring; external data never selects or fits it. Report the resulting exact artifact IDs. Asset transfer and future-time confirmation are different evaluations.

## Independent statistical diagnostics

```bash
python3 scripts/technical-learning.py evaluate \
  --observations research-results/short-search-001/SELECTED_ID/observations.jsonl \
  --policy research/technical-learning/acceptance-policy.json \
  --output research-results/short-uncertainty-001.json
```

The standard-library evaluator rejects duplicate decisions, mixed targets/algorithms/cohorts, invalid probability vectors and in-sample knowledge. It recomputes Brier, log loss, confusion matrices, class support, calibration-bin means and observed frequencies, plus per-asset and per-fold diagnostics.

Paired moving date blocks retain every asset in a sampled date and resample model/reference losses together. Default lengths are 20/63/252 observed dates with 1x/2x sensitivity, 2,000 replicates and seed 1919. Percentile intervals target `1 - ModelBrier / ReferenceBrier`. At least eight nonoverlapping block lengths are required; this is an evidence guard, not a claim that blocks are independent. Zero reference loss or insufficient date history yields no interval. The centered bootstrap one-sided p-value is approximate and descriptive.

These intervals are retrospective diagnostics, including after development selection. They do not correct model-selection bias, certify calibration-bin uncertainty, or establish prospective superiority. No joint horizon success claim is issued; a future confirmatory family requires its registered Holm procedure. Nonoverlapping-decision diagnostics and missing observed-class warnings are retained separately; confirmatory hypothesis testing remains future scientific work. `ScientificGatePassed=false` and `PredictiveValidation=NotEstablished` are explicit.

## Prospective registration and append-only evidence

`scripts/technical-prospective.py` can register a completed selected native bundle against a ready preparation, exact selection/request/report hashes, source revision and policy. It records **actual UTC time**. It copies the bundle and binds its bytes and native target IDs. Native inference continues to verify serialized model identity on every prediction.

```bash
python3 scripts/technical-prospective.py register \
  --search research-results/short-search-001 \
  --preparation research-results/short-preparation-001 \
  --policy research/technical-learning/prospective-policy.json \
  --source-commit EXACT_40_CHARACTER_SOURCE_SHA \
  --output research-results/short-prospective-001
```

Generate a native forecast using the registered `modelset.json`, then record it:

```bash
python3 scripts/technical-prospective.py record-forecast \
  --registration research-results/short-prospective-001 \
  --forecast future-native-forecast.json \
  --series qualified-single-series.json \
  --qualification qualified-single-series-receipt.json
python3 scripts/technical-prospective.py record-outcomes \
  --registration research-results/short-prospective-001 \
  --series qualified-single-series-with-mature-outcomes.json \
  --qualification updated-single-series-receipt.json
```

The receipt must bind the exact single-series file and declare its calendar/OHLC evidence. Recording rejects pre-registration decisions, duplicate decisions, future decisions, stale recording beyond the configured delay, partial horizon bundles and mismatched model/target probabilities. Outcomes append only when the endpoint is available and are issued once. Changed already-known input prefixes require separate revision review. A lock prevents concurrent writers; a hash chain detects accidental editing, but is not independently timestamped or tamper-proof against a writer who can replace every file.

The CLI exposes no clock override. Unit fixtures use an injectable library clock only. No real registration, scheduled collection or predictive confirmation is implied by installing these commands. A missing selected market model keeps actual prospective activation blocked.

## Executed market evidence

The [21 October market results](TECHNICAL_LEARNING_RESULTS_2026-10-21.md) document an actual qualified ten-instrument reconstruction, the completed 18-configuration short-horizon search, external-asset diagnostics and the medium/long blockers. Predictive confirmation remains unestablished.

## Verification and remaining boundaries

Financial-boundary tests observed missing implementations before implementation. Local Python tests cover exact grid limits, failure retention, complete-fold selection, paired-date reproducibility, malformed and insufficient evidence, OHLC/split/calendar qualification, registration integrity, duplicate/backdated forecasts, mature outcomes and hash-chain edits. Native NUnit campaigns test both algorithms and three horizons with actual external observation exports and pooled references.

The rebuilt SDK is available locally, but this execution environment fails inside .NET process-information calls during MSBuild. Native build/test and unchanged global/changed C# coverage gates are therefore verified by source-bound GitHub CI; local native success is not claimed. Real qualification/training results belong to the workflow artifacts and the dated execution receipt, not to synthetic tests.

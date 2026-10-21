# Medium/long horizon research profiles

The [executed results](TECHNICAL_HORIZON_RESULTS_2026-10-21.md) show completed medium/long fitting and native grouped inference, along with learned candidates below their frequency references. Operational unblocking does not establish predictive superiority.

## Resolution and scientific scope

The original primary specifications remain unchanged: five classes with eight purged training years for medium, and ten purged years plus long calibration/testing requirements for long. The retained 2016-2026 corpus does not satisfy them. An attempted free extended Yahoo capture returned HTTP 429; no older observations were fabricated or certified.

Two explicit **data-constrained exploratory** targets make actual fitting/inference possible with the qualified retained corpus. This is an operational resolution with a documented change of research scope, not fulfillment of the original primary history specification or proof of predictive validity. All existing historical periods, including dates inspected during feasibility review, are development data.

| Profile | Horizon | Classes and neutral band | Minimum purged training span per asset | Calibration / development scoring |
|---|---:|---|---:|---|
| Short unchanged | 5 sessions | Five classes; existing boundaries | 5 years | Existing six chronological folds |
| Medium exploratory | 63 sessions | Bearish / Neutral / Bullish; original neutral band -5% to +5% | 5 years | One-year independent calibration; six half-year development folds from July 2023 through June 2026 |
| Long exploratory | 252 sessions | Bearish / Neutral / Bullish; original neutral band -10% to +10% | 4 years | Calibration starts January 2022 and expands; testing January 2024 through September 2025 in two nonoverlapping decision folds |

The default upper-inclusive boundary rule remains explicit. Strong and ordinary directional classes are collapsed; the inner economic cut points are preserved. These targets have different identities from the original five-class medium/long targets. Predictions across different class schemas must not be compared as if they were the same task.

The lower history requirements are explicit feasibility deviations. Four market years, correlated ETFs and many overlapping annual labels do not imply a scientifically sufficient long-term sample. The original recipes and their blockers remain in each execution summary.

## Guards retained

- Qualified split-only OHLC, exact calendar/source hashes and 220-bar feature warm-up.
- Minimum 25 observations in **each** class in both training and calibration; no oversampling, synthetic candles or relabeled tail examples.
- Training labels mature before calibration; calibration labels mature before testing. Only available mature outcomes are evaluated.
- SPY/QQQ/VGK fit the models. EWJ/EWH enter evaluation after configuration selection and never fit normalization, classifiers, calibration or frequency references.
- Costs, seed, class cut points and date windows stay frozen within each run.
- Scientific acceptance remains false until actual future confirmation; no automatic trading or promotion.

## Configuration and bounded search

`research/technical-learning/execution-policy.json` adds separate recipe names and records `EvidenceScope`, `ProtocolDeviationReason`, minimum history and optional per-recipe `SelectionPolicy`. The new templates are `campaign.medium.three-class.exploratory.template.json` and `campaign.long.three-class.exploratory.template.json`.

The inherited policy compares four fixed configurations per new horizon: Core14/All50 features crossed with regularized logistic and one LightGBM setting (80 iterations, 7 leaves, learning rate 0.03). That tree setting was inherited from the already completed short study, not optimized using medium/long scores. Every trial/failure is retained. The original short grid still has 18 configurations. No threshold/seed search is added.

`ServingRecipeNames` declares which selected recipes form the grouped manifest. Other custom class/horizon/window/history settings remain editable; native financial/temporal integrity guards remain mandatory.

## Complete grouped inference

The existing native runner supports different class counts per horizon. The new `scripts/technical-learning-bundle.py` composes the selected **resolved, intact** native manifests without altering fitted artifacts. It rejects duplicated horizons, incomplete manifests, changed fitted protocols and incompatible currencies.

The pipeline invokes native `--trend-predict` for all five pilot instruments at a common observed decision. Native inference verifies serialized model identities, exact horizon contracts, feature schemas and strict out-of-sample knowledge. `bundle/modelset.json` is published only after every requested native forecast contains every declared horizon and normalized class probabilities. Failures retain a candidate/evidence directory but no completed manifest.

`bundle/bundle-evidence.json` binds source manifest hashes, profile deviations, modelset identity and each native forecast/input hash. Files named by symbol hash are indexed with their actual symbol. These are retrospective research forecasts on the latest qualified session, not forecasts registered before their outcomes.

## Long-horizon evidence limits

Independent diagnostics now flag classes absent from observed test outcomes and provide decisions spaced by each horizon's observed-session count, preserving all assets at a selected date. Many annual forecasts share the same future year; thinning exposes the very small number of nonoverlapping annual decisions.

The existing paired date-block interval still requires eight nonoverlapping block lengths, with the 252/504-date long sensitivities unchanged. Insufficient dates produce no interval. A supported training class with no test examples cannot be declared validated. This can leave a trained long model scientifically unestablished even though fitting and grouped inference are operational.

## Execution

```bash
dotnet build tools/AlgoTrader.Technical.ML.Runner/AlgoTrader.Technical.ML.Runner.csproj --configuration Release --warnaserror
python3 scripts/run-technical-learning.py \
  --corpus docs/certification/evidence/lot2/scoped-reference-deployment/corpus/retained-corpus.json.gz \
  --output research-results/all-horizons-001 \
  --runner dotnet tools/AlgoTrader.Technical.ML.Runner/bin/Release/net8.0/AlgoTrader.Technical.ML.Runner.dll
```

Inspect `summary.json`, each preparation/class-support report, every trial ledger, development/external uncertainty diagnostics and `bundle/bundle-evidence.json`. The source-bound workflow retains the actual models and grouped native forecasts. PR validation records executed source, results and software checks; no success is inferred merely from these configuration files.

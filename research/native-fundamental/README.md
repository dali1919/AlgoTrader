# Matched native Short LightGbm corporate ablation

This research integration tests whether the existing corporate fundamental
features improve the exact five-session native LightGbm control evaluated in
PR #62. It does not alter PR #63's registered prospective model, protocol or
ledger, and does not add production promotion, orders or dependencies.

Protocol: `protocol.json`, registered in Git commit
`329193dbb45501472c2a40faf68247727fa424af` before model fitting/scoring. The
corporate corpus was captured and its source coverage qualified before fitting;
its exact manifest SHA-256 and issuer CIKs are part of that registration.

## Compared variants

| Variant | Inputs |
|---|---|
| Technical | Exact 50 native technical factors |
| TechnicalAvailability | 50 technical factors + nine observed flags + nine ages |
| Corporate | Nine existing corporate ratios + their observed flags and ages |
| Combined | 50 technical factors + the same 27 corporate channels |

The availability control isolates whether numeric company information adds value
beyond missingness and publication freshness. No issuer or date is excluded for
missing corporate fields. All four variants use the same retained 16-asset
panel, the same 452 mature decision dates, the same quarterly purged fitting and
independent two-year calibration, and the same native five ordered return
classes/costs. All 7,232 paired rows per variant are retained.

The nine corporate variables come from the existing `CorporateFeatureBuilder`:
RevenueYoY, OperatingMargin, CfoToAssets, DebtToAssets, Accruals,
MarginChangeYoY, NetMargin, NetIncomeYoY, AssetsGrowthYoY. This first integration
includes accounting quality/growth ratios; it does not include valuation,
analyst expectations, earnings surprises, macro, news or sentiment.

## Source and temporal limits

Use the retained official SEC companyfacts JSON for each explicit ten-digit CIK,
not a latest-ratio service. The existing native parser and flow normalizer are
reused unchanged. Filings become eligible strictly after the next New York
midnight following their filed date. Amendments/revisions enter only when their
own filing date is eligible. Present-day capture timestamps mean the study is
**HistoricalReconstruction**, not proof of historically observed ingestion or a
pristine point-in-time archive. SEC corrections/deletions and the surviving
universe remain limitations.

The unchanged native Revenue mappings do not treat including-assessed-tax-only
revenue as an automatic alias for excluding-tax revenue. Consequently TJX has
missing contemporary corporate features; some fields for other issuers are
missing/stale too. Debt requires all three declared components. Financial
meaning is not silently changed to improve feature coverage or scores. All
coverage is retained by issuer/feature; values older than 180 days stay missing.

Within each training partition only, learn median imputation and empirical
1st/99th percentile caps for corporate numeric inputs. Completely unobserved
columns use zero and remain diagnosed. Missing flags distinguish imputation
from observed zero; ages are capped at 365 days and divided by 365. Technical
features are untouched. No calibration/test information fits preprocessing.

## Native compatibility

Production technical input contracts are fixed at 50 features. This research
adapter extends the vector while preserving the same ML.NET LightGbm recipe:
80 iterations, seven leaves, minimum ten examples/leaf, learning rate .05,
one thread, seed 1919, native-equivalent independent temperature calibration.
It is deliberately outside the production solution, with its own explicit CI.

Before accepting any challenger fold, the dynamic 50-feature control must
reproduce the retained native model's probabilities within 1e-12, and its full
training/calibration dataset identity must match the original native split.
A synthetic native/adapter parity test also blocks CI. No algorithm or
hyperparameter search is performed. A production deployment would additionally
need a separate approved artifact/DI/API contract; this PR delivers research
integration and measured comparison only.

## Scoring and decision

Primary comparisons are Combined vs Technical and Combined vs
TechnicalAvailability. Use equal complete decision dates and equal assets,
paired circular 20-date blocks, 5,000 bootstrap draws, exact seed 1919, and
Bonferroni family alpha .05 for two comparisons. An incremental development gate
requires positive adjusted lower logloss-gain bounds and nonnegative Brier gains
against both controls, plus positive gains against both in at least 75% of the
eight quarters. Corporate-only and the original frequency/momentum references
remain descriptive diagnostics. A gate pass still never establishes prospective
validation or economic PnL.

The executed study did **not establish consistent incremental corporate value**.
Detailed scores, uncertainty, models and provider-derived evidence are in the
private deliverable. The negative result is retained without tuning afterward.

## Reproduce

.NET 8 and the repository's existing packages suffice. The private dossier
contains the exact SEC capture/manifest, original native source series and
Short LightGbm controls, current study outputs and independent reports. Frozen
inputs are required: a fresh SEC capture can differ and cannot reproduce the
registered manifest identity.

```text
dotnet build research/native-fundamental/Runner/NativeFundamental.Runner.csproj -c Release --warnaserror
dotnet test research/native-fundamental/Tests/NativeFundamental.Tests.csproj -c Release
dotnet research/native-fundamental/Runner/bin/Release/net8.0/NativeFundamental.Runner.dll protocol.json native-baseline-results sec-inputs NEW-output 329193dbb45501472c2a40faf68247727fa424af
dotnet research/native-fundamental/Runner/bin/Release/net8.0/NativeFundamental.Runner.dll --verify output native-baseline-results
python scripts/analyze-native-fundamental.py output native-baseline-results NEW-report.json
```

The verifier streams and validates all full snapshot identities and source
availability, refits preprocessing statistics using fitting rows only, verifies
model membership hashes, replays all 32 serialized adapters without refitting
models, and independently reconstructs native targets from prices. The Python
audit additionally requires exact support, classes, model/source identities and
technical/reference probability parity with the original PR #62 observations;
it recomputes scores, intervals, stability and the final gate, checking .NET
replay metrics. It does not independently reimplement all nine accounting
ratios or all 50 technical features.

Original outputs cannot be overwritten. `--verify` creates a new
`verification.json`; Python requires a new report path. No action writes to
native production/prospective databases.

# Native predictive walk-forward development evaluation

The frozen study has been executed using the existing native feature builder, multiclass trainer, calibrator, predictor and evaluator. It is a retrospective reconstruction on the reused qualified research panel, not a fresh holdout or a validation of historical investability. `PredictiveValidation=NotEstablished` remains explicit; no model is promoted and no trading or fundamental/aggregation behavior changes.

## Registered design

`protocol.json` was committed at `13e6bb9f318d46a576e17eaab912b15eb94f3b1b` before fitting. The adapter reads a specified immutable native model artifact from the qualified SQLite installation in read-only mode. Only its checked source inputs are reused: all walk-forward models are fitted anew. Native input/content identities, source availability metadata and the source database hash are retained in the private plan.

The design fixes quarterly expanding fits from January 2025, two years for independent calibration, both existing algorithms, all three native default horizons/classes/costs and unchanged support/trainer settings. Fit labels must mature strictly before calibration begins; calibration labels must mature strictly before the test quarter. Test decisions are nonoverlapping across quarters, and only labels mature by the fixed evaluation cutoff are scored. Unsupported or unmatured cells remain explicit rather than removing instruments or weakening support.

The two references are the native fit-only per-asset class frequencies and an independently specified momentum probability table: global fit-only class frequencies conditioned on the native float32 return60 buckets at ±2%, with Laplace alpha=1. The boundaries are compared in the same float32 representation as native features. Calibration labels and test outcomes never fit the reference.

Uncertainty uses paired circular date blocks, preserving the full cross-section on every sampled date. Blocks are fixed by horizon, the seed is exactly 1919, and the family uses twelve predeclared comparisons. Intervals are withheld below four block equivalents. This last rule is a conservative study requirement, not a claim that four blocks guarantee reliable asymptotics. Brier/calibration and quarterly stability supplement the primary log-loss comparison. The full protocol retains all exact rules.

## Outcome

Only the short-horizon LightGbm variant passes the registered exploratory development criterion. Medium-horizon models do not show incremental value against the momentum reference in this study. Long-horizon mature history is insufficient for the declared uncertainty procedure. These conclusions are development evidence and do not establish predictive acceptance.

The unchanged native frequency reference can assign zero probability to a class within an asset. Its fixed log-loss floor can then heavily penalize it, especially at long horizons. Advantage over that comparator alone must not be presented as skill; the independent momentum comparison and maturity/history limitations remain essential. No smoothing variant, hyperparameter, sign, subset or algorithm is selected after scoring.

Detailed provider-derived observations, models, partitions, numerical results and audit evidence remain in the private reproduction dossier. No authenticated market data or model artifacts are published here. Earlier periods were already explored, the universe is a fixed present-day research panel, adjusted histories were observed later, and overlapping long-horizon outcomes are highly dependent.

## Reproduce

Use the qualified Alpaca installation from the native qualification dossier, its explicit frozen artifact ID, and a new output directory. No provider credentials or network requests are needed for this study. Set `DOTNET_PROCESSOR_COUNT=4`; native training thread counts remain unchanged.

```bash
dotnet build research/native-walk-forward/Runner/NativeWalkForward.Runner.csproj -c Release --warnaserror
dotnet test research/native-walk-forward/Tests/NativeWalkForward.Tests.csproj -c Release

dotnet research/native-walk-forward/Runner/bin/Release/net8.0/NativeWalkForward.Runner.dll \
  research/native-walk-forward/protocol.json PATH_TO_RISK_DB FROZEN_ARTIFACT_ID \
  NEW_STUDY_DIRECTORY 13e6bb9f318d46a576e17eaab912b15eb94f3b1b

dotnet research/native-walk-forward/Runner/bin/Release/net8.0/NativeWalkForward.Runner.dll \
  --verify NEW_STUDY_DIRECTORY

python scripts/analyze-native-walk-forward.py NEW_STUDY_DIRECTORY \
  research/native-walk-forward/protocol.json NEW_ANALYSIS_DIRECTORY
```

Verify the reviewed protocol bytes against the registration commit before executing; the local adapter records the supplied commit/hash but does not contact GitHub to authenticate that claim. New paths and exclusive plan/model/evaluation writes prevent overwriting a completed study.

The C# study reopens every issued model and checks its identity and knowledge boundaries. The separate native verification mode recomputes metrics with `TechnicalTrendEvaluation`. Python independently reconstructs every mature price-return target/class, training/calibration/test membership and membership hash, frequency/momentum reference, pairing/coverage and model binding, then cross-checks native loss/Brier values. It does not independently reimplement all fifty features or ML.NET: causality of the native feature prefix is tested by perturbing future bars.

## Verification and scope

The added research projects are outside the production solution. They reuse existing production projects without changing them. A dedicated CI workflow explicitly builds the adapter, runs its NUnit boundary suite and discovers the Python controls. The existing certification-bound main workflow is byte-identical to the parent; adding checks there initially invalidated its retained fingerprint, so the additional checks were moved without modifying that guard. The existing solution builds/tests and both blocking production coverage gates remain unchanged; no denominator or assertion is narrowed.

Local checks passed: warning-as-error Release adapter/tests builds, eleven NUnit research cases, thirteen Python controls, formatting, the complete fixed study, native metric replay and independent audit. TDD evidence includes the missing helper compile failure, model/metric binding failures before their checks existed and a bootstrap-seed conformance failure. The preliminary postprocessor used an offset seed; it was corrected to the exact registered seed before the final report, without refitting or changing any forecasts or point scores. Only the registered-seed intervals and decisions are retained as final results.

Next scientific work must use a separately registered untouched or prospective period to confirm any candidate. This study does not activate a model or expand the expert ensemble.

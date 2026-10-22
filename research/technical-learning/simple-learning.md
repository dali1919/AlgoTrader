# Simple logistic learning study

This iteration strengthens the existing ML.NET SDCA multiclass logistic model.
PI experiments are maintained in a separate PR. This branch has no dependency
on the controlled optimizer and can be reviewed independently of that PR.

## Scope and data

The qualified pilot provides SPY/QQQ/VGK for training and EWJ/EWH for external
asset evaluation. It has five ETFs, not ten assets. The native 50-slot feature
schema and existing five-session/five-class and 63-session/three-class targets
are unchanged. Split-adjusted prices exclude dividends. Return labels include
20 bps round-trip costs and next-open entry. Unqualified volume stays masked.

Existing 2023H2–2026H1 folds are retrospective diagnostics: they have already
been examined in prior iterations. The source suffix after the last existing
fold is kept separate in reporting and scored after inner selection. It is
also retrospective; it is not a prospectively registered untouched holdout.
Long-horizon labels are audited only. Six-month inner windows cannot mature
252-session labels, and existing long test outcomes do not cover all classes.

## Phase-specific support

The previous experiment's 117 Reference decisions all reported
`InsufficientPurgedSelectionSupport`; none was a completed losing comparison.
Training still requires the original minimum observations in every class.
The new explicit, opt-in `Support` policy separates scalar-temperature fitting
and aggregate probabilistic scoring from multiclass coefficient estimation.

* Full calibration: at least 120 rows, 60 distinct dates and two observed classes.
* Temperature fitting: at least 60 rows, 40 distinct dates and two observed classes.
* Selection: at least 60 rows, 40 distinct dates and two observed classes.

These are feasibility thresholds, not statistical certification. They do not
claim 60 independent observations; overlapping labels and shared asset exposures
remain. Every phase reports class counts, missing classes, date counts, bounds,
label knowledge-through and dates/horizon as a rough overlap indicator.
Missing classes are not synthesized. Their conditional performance/calibration
is not validated. Aggregate log loss and Brier remain observable on the outcomes
that occurred; a scalar temperature can be fitted on those outcomes, with that
limitation explicit. A single observed class remains unsupported under this policy.
With `Support = null`, legacy all-class support rules are unchanged, as is JSON
serialization of old protocols. Model identities include the explicit new policy.

Calibration is extended to two calendar years before each test start. Its first
and second halves are selected by dates; labels crossing the inner boundary are
purged from temperature fitting. The existing winner gate requires improvement
in both log loss and Brier over training-only per-asset frequencies.
Reference output is explicitly labeled as a fallback, not learned-model skill.

## Model selection

For every outer fold, use the two consecutive six-month validation periods
immediately before calibration starts. Each inner training set and its feature
normalization contain only rows whose label ended strictly before validation.
Validation labels must end strictly before their own period ends. Outer
calibration, outer tests and external assets never choose hyperparameters.

The frozen 36 configurations are 2-year, 5-year or all-available training windows
times L2 = 0.001/0.01/0.1/1 times Reduced10/Intermediate25/Complete50 feature sets.
The named sets are declared in `TechnicalTrendSimpleLearningOptions.FeatureSets`.
They are nested subsets; they are not selected using test importances.
All grid fits use L1 = 0, one native trainer thread, seed 1919 and a 1000-iteration
maximum. Each candidate must complete both inner folds. Rank by mean inner raw
log loss, then Brier, then ordinal ID. Unsupported candidates are recorded rather
than silently scored on fewer folds. No test-driven model retuning is performed.

Separately record training/inner-validation scores for 100/300/1000 maximum
iterations at all-available history, Complete50 and L2 = 0.01. These are budget
diagnostics, not a proof of an optimization theorem. SDCA may stop before its
maximum; flat scores across budgets do not imply all iterations executed.

Outer comparisons use Fixed100, FixedConverged (1000 maximum), and Tuned (1000
maximum). Fixed models use all history, Complete50, L2 = 0.01. All share the same
expanded calibration and explicit support policy, so tuning is compared against
a matched protocol. The primary seed is 1919; 2027/42 are sensitivity checks for
the already chosen Tuned configuration, never independent market samples or
additional chances to choose a winner.

## Group ablations

A separate inner-validation-only experiment fixes all-available history, L2 =
0.01 and the maximum iteration budget. It compares TrendMomentum, VolatilityRisk,
PriceStructure and Complete50. Exact groups are frozen in their own plans before
ablation scoring. Their outcomes do not modify the 36-configuration grid or its
winners. Standalone group performance is not causal feature importance, and
groups need not add linearly.

## Reproduction

Use the recorded base checkout with the cumulative source overlay. Standard
verification requires .NET 8 solution build, affected NUnit tests, and the
unchanged global and changed-line 80% coverage gates. The local Roslyn/NUnitLite
harness compiles real C# sources but does not replace full solution CI.

```bash
dotnet build tools/AlgoTrader.Technical.ML.Runner/AlgoTrader.Technical.ML.Runner.csproj
dotnet test tests/Unit/AlgoTrader.Technical.ML.Tests/AlgoTrader.Technical.ML.Tests.csproj
python3 scripts/run-simple-learning.py --pilot /path/to/pilot --output /path/to/new-study --workers 4 --runner dotnet tools/AlgoTrader.Technical.ML.Runner/bin/Debug/net8.0/AlgoTrader.Technical.ML.Runner.dll
python3 scripts/run-simple-learning.py --pilot /path/to/pilot --output /path/to/new-ablation --workers 2 --ablation-only --runner dotnet tools/AlgoTrader.Technical.ML.Runner/bin/Debug/net8.0/AlgoTrader.Technical.ML.Runner.dll
python3 scripts/run-simple-learning.py --pilot /path/to/pilot --output /path/to/new-audit --workers 2 --audit-only --runner dotnet tools/AlgoTrader.Technical.ML.Runner/bin/Debug/net8.0/AlgoTrader.Technical.ML.Runner.dll
python3 -m unittest discover -s scripts -p 'test_*analysis.py'
python3 scripts/simple_learning_analysis.py /path/to/new-study
```

The runner exposes `--simple-study request.json options.json new-output-directory`
and `--simple-ablation request.json options.json new-output-directory`, plus
`--simple-window-audit request.json options.json new-output-directory`. The latter
records each inner window's pre/post-purge row counts and eligibility for each
training history. Every fitting job
writes an exclusive frozen plan before fitting. Models are saved, reopened and
scored using the native predictor. Archive raw, calibrated, selected and reference
probabilities with temporal knowledge boundaries and model identities.

Primary results use seed 1919 only. Pair comparisons on identical asset-dates and
targets. Descriptive circular date-block intervals retain cross-asset dependence
by averaging assets per date and resampling within folds. Require at least four
blocks per fold and eight total, using h and 2h blocks. Unsupported intervals are
null. They assume local stationarity, are conditional on these fitted models and
are not adjusted for multiple tests. Historical data reuse prevents a fresh
out-of-sample certification claim even when a descriptive interval excludes zero.

No portfolio returns, Sharpe or drawdown are established by this classifier study.

## Local execution notes

The standard SDK runner build succeeded with single-node MSBuild and shared
compilation disabled (`-m:1 -nodeReuse:false -p:UseSharedCompilation=false`).
Standard VSTest crashed before executing tests with a host NullReferenceException.
NUnitLite executed the actual SDK-built affected test assembly successfully.
This is a test-launcher limitation, not a reason to change repository test gates.
The full repository solution was not materialized; complete global CI remains required.

The frozen grid ran across independent processes. A runtime/instrumentation
incident interrupted three jobs; their incomplete outputs are retained separately
and the same frozen requests/options were retried. Only completed jobs enter
analysis. Protocol validation and feature-mask creation were optimized without
changing classification or fitting inputs. A repeated complete first fold
confirmed exactly equal grid scores and raw/calibrated/selected/reference
predictions before subsequent jobs used the equivalent faster implementation.
Runtime across these mixed verification activities is not a clean benchmark.
The Python checks for this branch can be run with:

```bash
python3 -m unittest discover -s scripts -p test_learning_metrics.py
python3 -m unittest discover -s scripts -p test_simple_learning_analysis.py
```

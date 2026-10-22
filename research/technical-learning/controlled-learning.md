# Controlled learning experiment

This is an opt-in research implementation, not a validated trading strategy.
Base repository: `dali1919/AlgoTrader`, source commit
`d45fc355a25b4dffd3ce8eaf681df55d1586af0e` (PR 39 head at retrieval).

## Three modes

All modes use the same full-batch, standardized, L2-regularized multiclass
softmax model and deterministic initialization. They differ only in the
probability-stability penalty:

* `Baseline`: no stability penalty.
* `Fixed`: constant penalty after warmup.
* `AdaptivePi`: bounded proportional-integral control of the penalty after warmup.

These modes are not LightGBM vs SDCA vs PID. The baseline here is a custom
softmax optimizer, not the legacy ML.NET SDCA baseline. LightGBM with controlled
training is rejected. Omitting `Training.Stability` preserves legacy training.

For block b, freeze reference probabilities q on training features at the
start of the block. Minimize

`J(W) = mean cross-entropy + (L2/2)||W_nonbias||² + lambda_b C(W,q)/delta`,

where `C = mean_i (1/2) sum_c (p_ic - q_ic)²`. The exact softmax Jacobian enters
the gradient. At block end, smooth C with an EMA and compute
`e_b = EMA(C_b)/delta - 1`. A positional PI controller updates the next block's
penalty with bounded integral state and conditional integration at saturation.
The controller is reset for every fitted model. It sees training predictions
only; no calibration/test labels, portfolio P&L or macro news.

The derivative term is deliberately absent. This is PI-inspired learning
control, not a full PID implementation. Market inputs and control-performance
criteria are different concepts: this experiment controls prediction movement
between optimizer blocks, not equity drawdown or market regime risk.

## Frozen defaults

20 blocks, five gradient steps per block, two warmup blocks; step size 0.05,
L2 0.01, standardization using training means/scales only, standardized feature
clipping at 10; drift budget 0.0001; fixed/initial penalty 0.01; Kp 0.002,
Ki 0.001; penalty cap 0.1; EMA smoothing 0.3. Each step allows 30 backtracking
attempts; a rejected candidate does not replace weights. Backtracking enforces
non-increase of the current block's objective, not monotonic test performance.
The drift budget is a control target, not a guaranteed hard constraint.
Anchors change between blocks, so there is no common global objective across
blocks and no asserted closed-loop convergence theorem.

## Experiment and interpretation

Seeds: 1919, 2027, 42. Fit on SPY, QQQ, VGK; evaluate these assets on later dates
and EWJ/EWH as unseen assets. The existing qualified pilot has five assets, not
the desired ten. No external asset enters fitting, normalization or calibration.
The native feature builder supplies 50 feature slots; unqualified volume is
masked. Labels use next-open entry, horizon-close exit and 20 bps round-trip
cost, on split-adjusted price data without dividends. This is not total return.

Short: five sessions/five classes, six folds. Medium: 63 sessions/three classes,
six folds. Long: 252 sessions/three classes, two folds with a fixed training
cutoff and expanding calibration. Long is not expanding-training walk-forward;
its development test contains no bearish outcomes. Support requirements are
not relaxed. Overlapping labels greatly reduce effective sample size.

Compare raw log loss and Brier first (lower is better), and served predictions
separately. The native calibration-only gate may choose class-frequency
reference predictions. That fallback must never be attributed to controller
skill. Class-frequency references use training data only. Calibration candidate
fitting and selection use the native internally purged temporal split.

Paired circular-date-block intervals average seeds and assets per date and
resample within folds at block lengths h and 2h. They are exploratory, conditional
on these fitted models and market history, and unadjusted for multiple testing.
Insufficient history (fewer than eight total blocks or four blocks in any fold)
produces null intervals rather than false precision. Circular resampling assumes
local stationarity within folds. The minimum per-fold support rule was tightened
during analysis after diagnosing unstable medium-horizon intervals; it was not
prospectively registered and did not change any model or prediction.
Seeds test initialization sensitivity; they are not independent market samples.
Hyperparameters were frozen before scoring; do not optimize them on these test
folds. Equal gradient-step budget is not equal compute budget: report runtime
and backtracking as well. This experiment does not measure trading Sharpe,
equity risk, adaptation to streaming news or learning-rate control.

## Reproduce in a full checkout

Copy the `overlay` files from the deliverable onto the recorded base commit.
Use .NET 8 and the existing project package references. No production dependency
was added. Install NumPy for the independent Python score analysis.

```bash
dotnet build tools/AlgoTrader.Technical.ML.Runner/AlgoTrader.Technical.ML.Runner.csproj
dotnet test tests/Unit/AlgoTrader.Technical.ML.Tests/AlgoTrader.Technical.ML.Tests.csproj
python3 scripts/run-controlled-learning.py --pilot /path/to/extracted-pilot --output /path/to/new-run --runner dotnet tools/AlgoTrader.Technical.ML.Runner/bin/Debug/net8.0/AlgoTrader.Technical.ML.Runner.dll
python3 -m unittest discover -s scripts -p test_controlled_analysis.py
python3 scripts/controlled_analysis.py /path/to/new-run
```

The pilot is the workflow artifact from run 39654738023, artifact 12372085934;
archive SHA256 `42b0e6bb4ba2fc47e6b172866cfb73b3d8f073b77e596b958c4854be5fc77701`.
Input request hashes, frozen plans, exact models, raw observations and controller
traces are retained in the experiment output. These are retrospective research
results, not a prospectively registered experiment or untouched holdout claim.

## Verification scope

The work environment could execute the native .NET runtime and Roslyn compiler,
but standard SDK/MSBuild attempts failed. Initial attempts failed on process
information APIs; the final build attempt failed during restore project traversal
without a useful diagnostic error. Logs are retained and the cause is not fully resolved.
The supplied local harness compiles the actual native source files and runs
NUnitLite; it is not a replacement for full solution CI. Global and changed-line
80% coverage gates remain required and unchanged. Do not merge until the normal
solution build, complete test suite and both coverage gates pass in supported CI.

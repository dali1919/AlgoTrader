# Optional PI learning research: retrospective outcome

This optional research increment is stacked on the simple-learning integration
in PR #42, which carries #40 into master after #39. Native ML.NET training remains the default;
the controlled optimizer is selected only by explicit `Training.Stability`.

The research implementation compares otherwise identical full-batch softmax
models: Baseline, Fixed and AdaptivePi. It changes the probability-drift penalty,
not the asset allocation or trading positions. No derivative term is implemented.
It does not reproduce Azhmyakov's PID trading strategy.

| Raw log loss | No penalty | Fixed penalty | Adaptive PI |
|---|---:|---:|---:|
| Short / development | 1.398047 | 1.433698 | 1.404584 |
| Short / external | 1.545604 | 1.554516 | 1.546089 |
| Medium / development | 0.967508 | 0.985451 | 0.970619 |
| Medium / external | 1.034501 | 1.045186 | 1.034196 |
| Long / development | 0.648821 | 0.787560 | 0.728381 |
| Long / external | 0.798913 | 0.864375 | 0.827579 |

These are 126 fitted models across 27 campaigns and three seeds, using the
qualified five-ETF pilot. External EWJ/EWH never fit training, normalization or
calibration. Lower is better; class counts differ between horizons. Results are
retrospective diagnostics. The small medium external change is not evidence of
a general advantage; long has inadequate independent history and missing regimes.

PI reduces average post-warmup drift relative to the no-penalty optimizer by
about 46% / 48% / 59% for short/medium/long. Numerical movement control does not
imply better prediction. Keep this experiment optional and disabled by default.
Do not automatically promote a controlled model or infer portfolio profitability.

The original gate chooses Reference for 117 models because of
`InsufficientPurgedSelectionSupport`, not because 117 completed comparisons lost.
All medium/long served predictions are reference frequencies. Reference fallback
must not be attributed to PI or calibration skill. These historical results used
the original support rules. The integrated source now inherits the opt-in Support
policy from #40; omitting Support retains those legacy rules. The market campaign
has not been rerun on this integration commit, so the table is not evidence for
the revised support policy. Simple-learning studies explicitly disable Stability.

The retained full research ZIP SHA256 is
`3233dff58ae9f0030bc15ebea5daee5175cb04e03be502d8074d394acfb0e211`.
Models, traces, predictions, frozen inputs and independent analysis are retained
in that deliverable rather than committed as large source-repository artifacts.

See [methodology and reproduction](../research/technical-learning/controlled-learning.md).
Numerical gradient, round-trip, reproducibility, anti-windup and calibration-label
isolation tests are included. Both unchanged global/changed-source 80% CI gates
remain required before merge. No predictive advantage is established.

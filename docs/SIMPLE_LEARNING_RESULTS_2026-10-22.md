# Simple logistic study: retained retrospective results

This PR is independent of the PI research PR and based on the technical ML
module in PR #39. It contains no controlled optimizer types or training options.

The local experiment executed 1008 inner grid fits (36 configurations, two inner
folds, fourteen short/medium outer windows), 84 convergence-budget fits, 112
feature-family ablation fits and 70 archived/reopened outer models. The qualified
pilot uses SPY/QQQ/VGK for fitting and EWJ/EWH exclusively for external scoring.
The same class targets, costs and price conventions were retained.

| Historical diagnostic cohort | Fixed raw log loss | Tuned raw log loss |
|---|---:|---:|
| Short / development | 1.384617 | 1.390454 |
| Short / external | 1.600479 | 1.581255 |
| Medium / development | 0.999957 | 0.977325 |
| Medium / external | 1.128989 | 1.116152 |

Lower is better; horizons have different class counts and must not be ranked
against each other. Primary seed is 1919. Previously inspected folds are reused
diagnostics, not fresh confirmation. Both short paired log-loss intervals cross
zero. Medium folds do not provide the minimum independent block support for an
interval. No statistical superiority or profitability claim is established.

All seventy probability-selection windows complete a real comparison: 22 choose
Raw, 16 Calibrated and 32 Reference. None fails for insufficient selection support.
Expanded calibration alone also satisfies the old all-class rule in all seven
short windows and five of seven medium windows. The remaining two medium windows
use the explicit partial-class aggregate policy; absent-class reliability is not
validated. Served reference probabilities are not raw model skill.

Iteration caps of 100, 300 and 1000 produced exactly identical diagnostic scores.
Reduced10 wins nine of fourteen selections, Intermediate25 three and Complete50
two. More iterations or inputs are not automatically useful. Raw medium forecasts
still underperform their own past-frequency references in aggregate.

The separately reported historical suffix has 71 short dates and only thirteen
medium mature dates. Short tuned raw log loss is 1.273991 / 1.416306 for
development/external; fixed is 1.261519 / 1.439562. Medium chooses the default
configuration and matches its scores. This is not regime-robust confirmation.
Long remains audit-only; no unsupported annual learning claim is manufactured.

The complete local delivery ZIP SHA256 is
`04a279c8efbd4425b620afb534e5b0a1b6aae935167aee02a67bdec0cfd5c309`.
It contains frozen plans, source hashes, exact model artifacts, observations,
inner rankings, per-phase support, convergence, ablations and independent scores.
Large model/data artifacts are not embedded in this source PR.

These experiments used the cumulative local prototype. Separation removes only
unused PI wiring, extracts shared scoring into `learning_metrics.py` and formats
source; the market study is not claimed to have rerun on a future PR commit.
Each isolated branch is built and regression-tested separately before publishing.

See [methodology and reproduction](../research/technical-learning/simple-learning.md).
Keep `PredictiveValidation=NotEstablished`; do not automatically promote a tuned
model. Full repository CI and both unchanged 80% C# coverage gates remain required.

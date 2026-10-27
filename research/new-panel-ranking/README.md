# Registered comparison on the frozen issuer history

Registration commit: `eba74b646e74e361de677fcd7cbe60656cf4bb16`, before this experiment's fits. Depends on PR #56's frozen source-qualified history at `56716538609c28f62a84c1149852c46aeaba0aa8`. Captures, issuer coverage and economic evaluation periods had already been inspected; registration does not create an untouched holdout.

## Result and decision

Execute Momentum, RidgeTechnical and RidgeCombined on exactly the same **540 observations over thirty monthly dates**, January 2024–June 2026. The registered panel contains nineteen issuer identities, but **eighteen have qualified rows on every evaluation date**. TJX is absent in that period under the inherited data qualification, not removed by the model. Retain all nineteen registered identities in the fixed issuer-cluster resampling rule; do not change the uncertainty population after looking at results.

| Model | Mean monthly rank IC | Relative-return MSE | Decision |
| --- | --- | --- | --- |
| Fixed cash momentum, 252 to 21 sessions | -0.016649 | Not a return-scale forecast | Registered reference |
| Technical Ridge | 0.098727 | 0.017146 | Point advantage is not statistically established |
| Combined Ridge | 0.093154 | 0.017333 | No incremental fundamental advantage established |
| Zero relative-return forecast | Undefined constant-score IC | 0.017176 | Contextual MSE reference |

No candidate passes the fixed gate. Technical Ridge's mean IC exceeds momentum by 0.115377 and wins in four of five half-years, but the adjusted uncertainty intervals include zero and are wider than the registered precision requirement. Combined minus technical is -0.005573 and positive in only two of five half-years. These four fundamental variables do not add value in this fixed exploratory experiment; that does not establish a general claim about all fundamental information or production experts.

| Registered claim | Three-month-block adjusted interval | Six-month-block robustness interval | Positive half-years |
| --- | --- | --- | --- |
| Technical minus Momentum | [-0.125959, 0.354615] | [-0.164188, 0.360184] | 4/5 |
| Combined minus Technical | [-0.122153, 0.113130] | [-0.122245, 0.112821] | 2/5 |

Each interval is a two-sided 97.5% bootstrap interval for one of two Bonferroni-adjusted claims; finite-sample bootstrap coverage is not guaranteed. A claim requires lower bound above 0.02, width at most 0.30, four positive half-years and both block-length checks. A combined candidate also requires the technical-reference claim. No model, sign, parameter or test period is selected after outcomes.

## Frozen model and data procedure

Use PR #56's exact 1,669-row, 97-date historical subset. Bind history, qualification receipt, raw capture manifest and every retained capture hash. Preserve all existing membership/action exclusions, targets and maturities. Recompute technical features only from close/cash observations ending at the decision: 20/60-session cash returns, sample log-return volatility over twenty sessions, and cash momentum from session -252 to -21. Fundamental inputs are RevenueYoY, NetMargin, CfoToAssets and Accruals. No macro or news input is added.

Both Ridge models use the same expanding annual fits, exact training rows, mature labels and date weights. Each date has total fit weight one; standardization uses only weighted fit means and population deviations. L2 is fixed at 0.01, with unpenalized intercept; no hyperparameter selection, clipping or test-dependent preprocessing occurs. Momentum has no fitted parameter.

| Annual cutoff | Mature training dates | Training rows | Last decision | Last label maturity | Test dates |
| --- | --- | --- | --- | --- | --- |
| 2024-01-01 | 64 | 1,075 | 2023-09-29 | 2023-12-29 | 12 |
| 2025-01-01 | 76 | 1,291 | 2024-09-30 | 2024-12-30 | 12 |
| 2026-01-01 | 88 | 1,507 | 2025-09-30 | 2025-12-30 | 6 |

Decision and label maturity are both strictly before the fit cutoff. Targets are frozen next-open to decision+63-session gross cash returns relative to the exact equal-weight monthly panel. Average monthly Spearman IC gives every test date equal weight. Gross top-minus-bottom forward returns are secondary overlapping-label diagnostics, not a strategy wealth curve, Sharpe, CAGR or cost-adjusted PnL. These regression scores are not class probabilities.

Inference uses 5,000 accepted draws for each of circular three- and six-calendar-month blocks, starting seed 1919 separately for each block length. Resample the same nineteen registered issuer identities across all dates and models; rerank with integer multiplicities. Reject undefined draws explicitly. Both executed runs accept all 5,000 draws without rejection. Thirty overlapping 63-session outcomes still represent limited independent economic information.

## Verification

Fourteen local tests pass. TDD records initial missing-module and workflow/inference failures before implementation; boundaries cover label maturity, date weighting, analytic Ridge fit, fit-only preprocessing, technical/fundamental separation, future-price independence, average ties, undefined correlations, circular blocks and precision/robustness gates.

A separate checker uses multiplicative raw cash factors for all 1,669 feature rows, augmented least squares for all six fits, SciPy rank statistics for ninety monthly ICs and expanded issuer replicas for all 10,000 bootstrap draws. It also checks exact train partition hashes, learned forecast replay and prediction CSV round-trip. The evidence dossier retains that checker and the detailed numerical proof. Correcting descriptive metadata to distinguish nineteen registered from eighteen evaluated issuers leaves models, predictions, monthly metrics and bootstrap draws unchanged; it does not revise the registered policy.

Production C# sources, serving, dependencies, inherited workflows/certificates and blocking 80% coverage gates are unchanged. The partial local checkout does not support a full solution-validation claim; assess CI on this PR's exact head separately from the now-green PR #56 parent.

## Reproduce

Python 3.12 and NumPy 2.3.5 are required. Existing CI already installs the pinned scientific dependencies. Use retained captures and exact frozen history/receipt:

```bash
python3 -m unittest discover -s scripts/tests -p test_frozen_panel_ranking.py -v
OPENBLAS_NUM_THREADS=1 OMP_NUM_THREADS=1 python3 scripts/compare-frozen-panel-ranking.py \
  research/new-panel-ranking/protocol.v1.json QUALIFIED_HISTORY.csv FREEZE_RECEIPT.json \
  RETAINED_INPUTS NEW_OUTPUT_DIRECTORY
```

The output directory must not exist. Results preserve all models, supports, forecasts, ninety monthly metrics, both bootstrap streams and exact protocol/script identities. Compact models, forecasts, metrics and inference are committed; full prepared features/bootstrap draws/raw data remain in the evidence dossier. A repeat for deterministic reproduction does not authorize retuning.

## Next decision

Close this protocol with `NoCandidatePassesFixedGate`. Preserve the simpler technical model only as an unvalidated research reference; do not impose fundamental weights, expand the ensemble or optimize these same outcomes again. The next useful validation would require predictions recorded before outcomes under a declared operational panel/action rule. Any new economic target or feature hypothesis needs a new registration. No promotion or production activation is authorized by this study.

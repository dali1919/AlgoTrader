# Fixed relative-selection comparison

This research experiment asks whether four accounting inputs plus four price-history inputs can rank future cash-distribution returns better than fixed rules. It is a new target and comparison, not a promotion of the previous absolute-return classifiers or meta-model.

## Registered design

`protocol.v1.json` was committed at `c7b23dc62a9b2af8b92449c91020a99d8500e3ef` before fitting these models. It binds the qualified input CSV, original prices, qualification policy and event manifest. Outcomes from these periods had already been inspected in earlier research: this registration does not make the study a fresh confirmation.

All twenty issuers may enter training. Old Development/External labels are descriptive metadata only; there is no new issuer holdout. Models are refitted at January 2024, January 2025 and January 2026, with only fully mature labels strictly before the cutoff. The fixed evaluation interval is January 2024 through June 2026. There is no parameter search, early stopping, calibration, model selection or test-period refit.

At each completed month, require four finite qualified fundamental inputs, enough price history, and no unreviewed action in the prior 252 sessions; require at least fifteen names. Membership is chosen before consulting the future return flag. If any member then has an unqualified forward outcome, the **whole date** is unqualified: never remove only that name and recompute an easier benchmark. Two 2025 dates are excluded this way. This is conditional retrospective data qualification, not a guarantee of future tradeability or a full reconstruction of historical investability.

The target is gross next-open to decision-plus-63-session close cash-distribution return minus the equal-weight return of the exact same panel. The upstream cash-reinvestment convention, dividend entitlement and corporate-action limitations remain those of PR #52. This panel benchmark is not a US market index.

Inputs: RevenueYoY, NetMargin, CfoToAssets, Accruals, cash-return20, cash-return60, volatility of twenty daily log cash-return factors with sample standard deviation, and cash-return momentum from session -252 to -21. These history features are reconstructed on a cash-reinvestment close index; this is not a replay of the old price-only technical classifier.

## Four frozen models

- Momentum: the twelve-to-one-month cash-return momentum, unchanged across years.
- Fundamental: mean within-panel percentile ranks of RevenueYoY, NetMargin, CfoToAssets and minus Accruals. Fixed weights are a control, not learned coefficients.
- Ridge: eight inputs with fit-only weighted mean/scale; mean squared error plus `0.01 * ||coefficients||²`, unpenalized intercept. Coefficients are learned.
- LightGBM: the same eight inputs, L2 regression, 100 iterations, seven leaves, depth three, minimum 100 rows per leaf, learning rate .03 and L2 leaf penalty 10. Seed 1919, one thread, deterministic column-wise training. Parameters are in the registered JSON; weights total one per training date, rather than one per row.

The zero relative-return forecast is an MSE reference. A constant score has undefined Spearman correlation, so it is not reported as an estimated ranking IC.

## Run and evidence

```bash
python3 -m pip install -r scripts/relative-selection-requirements.txt
python3 -m unittest discover -s scripts/tests -p test_relative_selection.py
python3 -m unittest discover -s research/relative-selection/tests -p test_native_fit.py
OPENBLAS_NUM_THREADS=1 OMP_NUM_THREADS=1 python3 scripts/compare-relative-selection.py \
  QUALIFIED_ROWS_CSV QUALIFICATION_POLICY_JSON PRICE_SERIES_JSON \
  EVENT_CAPTURE_DIRECTORY research/relative-selection/protocol.v1.json NEW_OUTPUT_DIRECTORY
```

Dependencies are scoped to research: NumPy 2.3.5, SciPy 1.17.0 and LightGBM 4.6.0. A dedicated research workflow installs these and executes all ten temporal/panel tests plus the real native LightGBM round-trip test. The existing CI workflow is byte-identical to master, preserving its certificate-bound fingerprint. Production serving and C# dependency graphs do not change. Existing coverage gates are unchanged.

The output directory must not exist. Outputs bind the registered protocol and script hashes and include admitted/rejected dates, exact prepared rows, annual fitted model artifacts and support/partition hashes, individual predictions, monthly scores and inference. The evaluation calendar in this version is deliberately fixed to 2024–June 2026; use a new protocol for another campaign.

## Executed exploratory result

Common evaluation: **541 observations, 28 monthly dates, all twenty issuers over time**. Training supports are 991 rows/53 dates for 2024, 1,225/65 for 2025 and 1,421/75 for 2026. These monthly observations and 63-session labels overlap; row counts are not independent sample counts.

| Model | Mean monthly rank IC | Mean top-minus-bottom forward spread |
|---|---:|---:|
| Momentum | -0.099526 | -2.0451% |
| Fundamental | -0.036112 | -0.6057% |
| Ridge | 0.112021 | 3.2862% |
| LightGBM | 0.068208 | 1.8460% |

Rank IC is same-date Spearman correlation between score and realized relative-return rank. Secondary spreads use `ceil(N/4)` top/bottom names with deterministic symbol tie-breaking. They are gross, overlapping forward-window averages, not a strategy equity curve, CAGR, Sharpe ratio or net alpha.

| Claim | Mean IC gain | Simultaneous 98.75% interval | Positive half-years |
|---|---:|---|---:|
| Ridge vs Momentum | 0.211547 | [-0.215666, 0.621308] | 4/5 |
| Ridge vs Fundamental | 0.148133 | [-0.085537, 0.399417] | 5/5 |
| LightGBM vs Momentum | 0.167733 | [-0.248018, 0.571753] | 3/5 |
| LightGBM vs Fundamental | 0.104320 | [-0.157302, 0.379174] | 5/5 |

Inference uses 5,000 bootstrap draws, seed 1919, shared circular blocks of three calendar months retaining missing-date gaps, and issuer identities resampled jointly across dates. Duplicate issuer draws are reranked as duplicates. All 5,000 draws were identifiable. Bonferroni-adjusted two-sided 98.75% intervals cover the four fixed incremental-IC claims. They condition on these fitted forecasts and do not capture all training or prior research selection uncertainty.

**No model passes the registered exploratory gate.** Ridge has better point estimates than the fixed controls and LightGBM, but uncertainty includes zero for every claimed gain. Both learned models have negative IC in 2025H2. This study does not establish that LightGBM adds value over a linear model, does not certify a strategy and does not activate a model.

## Verification

Eleven local tests pass, including a real native LightGBM fit/model-text round-trip, strict label maturity, equal date weights, fit-only standardization, tied/constant ranks, issuer-cluster multiplicities and whole-date quarantine. A separate source/least-squares/model replay verifies all 1,592 prepared rows, three annual training partitions, 541 forecasts and 112 monthly ICs. Maximum prediction error is below `8e-17`. An independent SciPy reranking implementation checks the registered bootstrap intervals.

Price-vendor, historical survivorship, incomplete noncash-action accounting, sparse sector representation and already inspected periods remain. Keep these results as development evidence. Any future confirmation needs a frozen hypothesis and forecasts recorded before new outcomes; do not retune these parameters to make this same test pass.

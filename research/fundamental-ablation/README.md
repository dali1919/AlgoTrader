# Fundamental increment: matched Ridge ablation

## Question and registration

Does adding four accounting inputs improve the same fixed Ridge model over four technical inputs alone? Protocol `protocol.v1.json` and the revised prediction contract were committed at **83c3d24566d6eec6995f9bce3e4354d4130c416f** before fitting. This is attribution on previously inspected outcomes, not a fresh confirmation. No production model is changed or activated.

The parent PR #53 protocol, implementation and raw input hashes are bound explicitly. Reconstruct the same panel from PR #52 qualified inputs and the retained price/event captures. All twenty issuers may train; old Development/External names are not an issuer holdout. Require all four fundamentals in **every** variant, including technical-only, so neither labels nor coverage change between models. Thus this does not measure how technical-only performs on a larger, less restricted universe.

## Fixed comparison

- RidgeTechnical: cash returns over 20/60 sessions, 20-session log-return sample volatility, and cash momentum from session -252 to -21.
- RidgeFundamental: RevenueYoY, NetMargin, CfoToAssets and Accruals.
- RidgeCombined: the same eight inputs together, reproducing the prior Ridge comparison.

These are simple feature-group proxies, not the deployed technical/fundamental classifiers or a new meta-model. Every model uses the same date weights (one unit/date), fit-only standardization, L2 penalty 0.01, unpenalized intercept, mature labels and annual January 2024/2025/2026 cutoffs. No search, early stopping, calibration or post-test refit. Macro and news remain outside this experiment.

Target: gross next-open to decision-plus-63-session close cash-distribution return minus the equal-weight return of the exact admitted panel. Parent action quarantines and whole-date rejection remain unchanged. There are **541 evaluated issuer/date rows, 28 monthly dates and five half-years**. Training has 53/65/75 dates. Overlapping labels and surviving-name selection limit inference; row counts are not independent sample counts.

## Results

| Model | Mean monthly Spearman IC | Mean monthly MSE |
|---|---:|---:|
| Technical only | 0.104842 | 0.01267143 |
| Fundamental only | 0.005666 | 0.01263886 |
| Combined | 0.112021 | 0.01257441 |
| Zero relative-return forecast | Undefined ranking | 0.01271223 |

| Registered claim | IC gain | Bonferroni-adjusted 97.5% individual interval | Positive half-years |
|---|---:|---|---:|
| Combined minus technical | 0.007179 | [-0.190554, 0.221619] | 2/5 |
| Combined minus fundamental | 0.106355 | [-0.020695, 0.226740] | 4/5 |

Two claims use Bonferroni-adjusted individual 97.5% intervals (family coverage at least 95%). Inference resamples shared three-calendar-month circular blocks over the full 30-month calendar, retaining the two missing 2025 dates, and all twenty issuer identities jointly across dates. Duplicate identities are reranked. All 5,000 seed-1919 draws are identifiable. Intervals condition on fitted forecasts and do not capture all training or prior research selection uncertainty.

**The incremental gate fails.** Both intervals include zero, and the combined model improves on technical-only in only two half-years instead of the required four. In 2025H2 the technical IC is -0.063471 and combined IC -0.095927. The small aggregate improvement does not establish fundamental complementarity. Lower point MSE is a secondary diagnostic, not evidence overriding the registered ranking objective.

The earlier fixed Momentum (-0.099526) and fundamental rank rule (-0.036112) remain context on the exact same panel, not new inferential claims. IC is a rank correlation, not percentage accuracy or investable alpha. No portfolio return, CAGR, Sharpe or production probability follows from this experiment.

## Decision

Do not add model complexity or force fundamental/macro weights based on these results. For a next fresh campaign, retain technical Ridge as a simple **research comparator**, combined Ridge as a fixed challenger, and a zero-relative-return/control portfolio baseline; neither Ridge is a validated production candidate. Freeze prospective forecasts and operationalize the execution/cash ledger before any economic claim. Improving fundamental coverage or features is a separately registered hypothesis requiring new validation, not permission to optimize this same test repeatedly.

See `../prediction-contract/README.md` for target/horizon semantics, aggregation, confidence, data and economic gates. Existing multi-horizon .NET aggregation is reused conceptually; serving DTOs, price-only target identities and existing confidence behavior are unchanged by this research PR.

## Reproduce and verify

Use the original qualification dossier from PR #52 for `monthly-qualified-inputs.csv`, `policy.json`, `prices/series.json` and `inputs/events-manifest.json` plus `inputs/events/*.json`. Required hashes are in the protocol. Input qualification is conditional, single-vendor and historically reconstructed; this is not a claim of fully certified data or historical investability.

```bash
python3 -m pip install -r scripts/relative-selection-requirements.txt
OPENBLAS_NUM_THREADS=1 python3 -m unittest discover -s scripts/tests -p test_fundamental_ablation.py -v
OPENBLAS_NUM_THREADS=1 OMP_NUM_THREADS=1 python3 scripts/ablate-relative-fundamental.py \
  QUALIFIED_ROWS_CSV QUALIFICATION_POLICY_JSON PRICE_SERIES_JSON \
  EVENT_CAPTURE_DIRECTORY research/fundamental-ablation/protocol.v1.json NEW_OUTPUT_DIRECTORY
OPENBLAS_NUM_THREADS=1 python3 research/fundamental-ablation/verify_results.py NEW_OUTPUT_DIRECTORY
```

The runner refuses changed input, parent implementation, parent protocol or dependency hashes/versions, changed feature groups/claims, and an existing output directory. It saves full prepared rows, admissions, fitted models, support hashes, predictions, monthly metrics, inference and run registration. Committed `results/` files contain the compact numerical evidence; the evidence archive retains the full outputs.

Verification: twelve unit tests pass; independent augmented least-squares replay checks all nine fits and 1,623 predictions (maximum error below 6.5e-17), plus 84 SciPy monthly ICs and all 5,000 bootstrap draws (interval error zero). A deliberately altered forecast is rejected by that independent replay. Prepared rows and admissions are byte-identical to PR #53; the combined forecasts agree within 8e-17 floating-point error. No C# files, coverage thresholds, assertions or certificate-bound CI workflow are modified.

Publication authorized by the repository owner on 2026-10-27. `results/predictions.csv` preserves all issuer/date identifiers, maturities, realized returns and three model forecasts; the complete prepared rows and original full prediction JSON remain in the retained evidence archive. Publication adds evidence only; it does not change the fitted experiment or its failed incremental gate.

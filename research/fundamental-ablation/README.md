# Fundamental increment: matched Ridge ablation

This tool asks whether accounting inputs improve a fixed linear ranking model over technical inputs alone. It implements a registered experiment, not a change to production experts or serving. The protocol and prediction contract were registered at `83c3d24566d6eec6995f9bce3e4354d4130c416f` before fitting. Reused historical evaluation periods remain exploratory, not fresh confirmation.

## Design

Three models use identical labels, admitted issuers/dates, mature training rows, date weights, regularization and annual cutoffs:

- RidgeTechnical: cash returns over 20/60 sessions, 20-session log-return sample volatility and cash momentum from session -252 to -21.
- RidgeFundamental: RevenueYoY, NetMargin, CfoToAssets and Accruals.
- RidgeCombined: all eight inputs together.

These feature groups are research proxies, not the deployed experts. Require complete qualified fundamentals even in the technical-only variant to isolate feature contribution on the same panel. This does not evaluate technical-only on a larger universe. Reuse the parent's whole-date quarantine and corporate-action checks. All issuers may train; old cohort labels do not create a fresh issuer holdout. Macro and news are excluded.

Fit-only weighted standardization and a fixed L2 penalty are shared. Labels must mature strictly before each annual cutoff. Do not tune parameters or select models on this evaluation. The target is gross 63-session cash-distribution return relative to the exact equal-weight panel, distinct from deployed price-only absolute-return classification.

Two primary claims compare combined Ridge with each single-source Ridge. Shared calendar blocks preserve missing dates and overlapping outcomes; issuer-cluster draws rerank duplicate identities. Bonferroni intervals cover both claims. Both lower bounds and the registered half-year stability rule must pass; even a passing exploratory gate cannot promote a model. Constant-score dates fail explicitly rather than disappearing from evaluation.

## Run

```bash
python3 -m pip install -r scripts/relative-selection-requirements.txt
OPENBLAS_NUM_THREADS=1 python3 -m unittest discover -s scripts/tests -p test_fundamental_ablation.py -v
OPENBLAS_NUM_THREADS=1 OMP_NUM_THREADS=1 python3 scripts/ablate-relative-fundamental.py \
  QUALIFIED_ROWS_CSV QUALIFICATION_POLICY_JSON PRICE_SERIES_JSON \
  EVENT_CAPTURE_DIRECTORY research/fundamental-ablation/protocol.v1.json NEW_OUTPUT_DIRECTORY
OPENBLAS_NUM_THREADS=1 python3 research/fundamental-ablation/verify_results.py NEW_OUTPUT_DIRECTORY
```

Inputs come from the retained qualification dossier referenced in PR #52. The protocol binds their hashes and parent protocol/implementation; the runner checks dependency versions and refuses an existing output directory. Full outputs contain fitted coefficients, predictions, admissions, support hashes, monthly metrics and inference. Keep generated outputs private until publication is authorized; no fitted artifacts or numerical study results are included in this PR.

The independent verifier uses augmented least squares instead of centered normal equations, SciPy ranks and an independent bootstrap implementation. Tests cover expert isolation, maturity boundaries, equal date weighting, missing calendar months, reproducibility, undefined rankings and the combined gate. A dedicated workflow installs pinned research dependencies; existing certificate-bound CI and coverage gates are unchanged. No C# changes are included.

See `../prediction-contract/README.md` for horizon/output semantics, aggregation roles, probability/data-quality reporting and separate data, predictive and economic gates. Coefficients and gross overlapping forward returns do not establish causal factor roles or investable performance.

# Fundamental coverage and expert complementarity

This follow-up to PR #47 separates source coverage repairs from predictive research. The prior experiment and source captures remain immutable. The frozen protocol and unchanged logistic options are in `research/coverage-complementarity/`. This is a retrospective diagnostic on previously examined outcomes, not a new independent confirmation. News remains excluded and no model is promoted.

## Source repairs

The retained SEC taxonomy defines `RegulatedAndUnregulatedOperatingRevenue` as total operating revenue. It is added as a last-priority Revenue alias. Tax-inclusive contract revenue is not substituted for total utility revenue and subcategory revenues are not added together.

Total operating cash flow includes discontinued operations. Continuing operating cash flow is not treated as an alias. A missing total is reconstructed only from explicit signed continuing and discontinued amounts for the exact same start/end period and accession, in USD. Both components are required, including an explicit zero when applicable. An existing reported total wins. The derived fact retains the accession, maximum availability/capture instants and a content hash of both component facts; the parsed components are retained. Different filings are not combined, and missing discontinued cash flow is not assumed zero.

Continuous four-quarter reconstruction now accepts individual reported fiscal intervals with 75–125 days between inclusive start/end (or consecutive cumulative endpoints). This accommodates twelve-week quarters and sixteen/seventeen-week year-end quarters. The existing 350–380 day annual-span check, exactly four intervals, exact continuity, non-overlap and unique matching interval remain required. Six-month statements cannot qualify as quarters. Freshness remains unchanged; reporting dates are not filing dates.

The repaired source campaign uses exactly the same retained price/SEC bytes, observation start, development/external roles, final folds, targets, costs, feature subset, coverage threshold, calibration policies, model capacities and seeds. New facts, snapshots, models and forecasts are written to fresh output directories.

## References and diagnosis

`analyze-complementarity.py` scores every reference on identical complete Technical/Fundamental/Macro test rows. It retains per-symbol registered coverage and missing-feature counts separately from forecast metrics.

References include uniform probabilities, a fitting-only date-weighted class prior (one pseudo-date per class), the native Technical fitting reference, raw Technical forecasts, equal TF/TM/FM/TFM arithmetic pools, and simplex weights on a frozen 0.25 grid. The selected pools use only the development OOF chronological calibration tail, never test outcomes or external issuer labels. The fitting prior excludes labels reaching the calibration boundary. This is a diagnostic selection policy, not an automatically promoted live allocation rule.

The existing native logistic TF fusion is rerun with unchanged options. A batch inference path loads each native pipeline once; it matches the retained single-row method exactly in tests. Every study prediction is replayed in a second batch from the reopened saved artifact, and every 125th row plus each fold's last row is additionally checked through the original single-row method. Replay reports distinguish the full batch replay count from the additional single-row count. It uses all qualified TF OOF rows, whereas the other references use the retained complete Macro-covered meta input history. All are scored on the same test rows; their fitting populations differ explicitly, so this is an operational benchmark rather than a pure model-capacity ablation.

Reports include expert top-class disagreement, both-wrong and one-wrong/other-correct frequencies, correlation of date-mean negative log losses, classwise reliability bins, mean probabilities versus observed class frequencies, and one-versus-rest calibration error. These are descriptive diagnostics, not causal feature importance or evidence of profitability.

The Technical native selection mode is reported for every fold. A Reference-mode expert supplies historical class frequencies rather than a feature-responsive technical forecast; its presence must not be interpreted as evidence of three complementary active ML signals. The quality gate is not removed to make Technical look more active.

Paired bootstrap intervals average assets within each date first, use 63-session circular blocks within each fold, 2,000 draws and seed 1919. They are descriptive: the number of independent market regimes is small, labels overlap, and multiple comparisons are not adjusted. No winning reference is promoted by inspecting these results.

`compare-coverage-experiments.py` reports newly covered/removed observations separately and recomputes before/after metrics on their exact common keys. It rejects changed evaluation labels. Old and repaired experiments are also summarized separately on their respective full covered populations.

## Reproduction

Bind the PR #47 request template to the retained original data, changing only the output dataset version. Use fresh directories:

```text
study repaired-request.json repaired-base
macro-meta-study repaired-base retained-native-vintages.json macro-options.v1.json meta-options.v1.json assets.v1.json repaired-meta
learned-fusion original-base logistic-options.v1.json original-logistic
learned-fusion repaired-base logistic-options.v1.json repaired-logistic
```

Then run the independent scripts:

```bash
python scripts/analyze-complementarity.py original-base original-meta original-logistic universe.v1.json original-diagnostics
python scripts/analyze-complementarity.py repaired-base repaired-meta repaired-logistic universe.v1.json repaired-diagnostics
python scripts/compare-coverage-experiments.py original-diagnostics repaired-diagnostics universe.v1.json comparison.json
python -m unittest discover -s scripts/tests
```

Retain the native replay, source hashes, model artifacts, fitting/calibration support, per-observation predictions and test logs. HistoricalReconstruction remains explicit. Enlarging data coverage is not itself evidence of improved predictions or net portfolio returns.

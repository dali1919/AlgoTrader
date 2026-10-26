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

The existing native logistic TF fusion is rerun with unchanged options. A batch inference path loads each native pipeline once; it matches the retained single-row method exactly in tests. Every study prediction is replayed in a second batch from the reopened saved artifact, and every 125th row plus each fold's last row is additionally checked through the original single-row method. Replay reports distinguish the full batch replay count from the additional single-row count. It uses all qualified TF OOF rows, whereas the other references use the retained complete Macro-covered meta input history. All are scored on the same test rows. The diagnostic compares exact fitting/calibration identities, including symbols, decision dates, label availability, classes and TF probabilities, for each fold. On the original experiment both partitions match exactly in all five folds; repaired-experiment matches are reported independently.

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

## Executed coverage and original-population diagnosis

All thirteen repaired source folds completed, with 32,936 preparation and 12,296 final paired forecasts. Native replay verifies all 45,232 source forecasts with zero maximum probability difference. Source bytes, actual captures, targets, cohorts and training options remain frozen.

| Population | Registered rows | Original fundamental coverage | Repaired fundamental coverage |
| --- | ---: | ---: | ---: |
| Development | 7,500 | 6,826 (91.01%) | 7,296 (97.28%) |
| External | 5,000 | 3,125 (62.50%) | 5,000 (100%) |

NEE, DUK and APD each recover all 625 final fundamental rows. PEP increases from 155 to 625. NEM retains 204 unavailable rows from 2024-04-30 through 2025-02-21: the retained quarterly cash-flow data do not supply a qualified total or both explicit components. Continuing operations alone is not substituted. This source coverage table does not imply that Macro is present on every row.

The original experiment's 2,865 common-covered external rows give these diagnostic log losses:

| Reference/model | Log loss |
| --- | ---: |
| Uniform | 1.098612 |
| Native Technical training-frequency reference | 1.093691 |
| Selected Technical output | 1.101555 |
| Raw Technical ML | 1.127871 |
| Native logistic TF | 1.094169 |
| LightGBM TF | 1.092497 |
| LightGBM TFM | 1.096110 |
| Equal TF | 1.091767 |
| Equal TM | 1.086930 |
| Equal FM | 1.088714 |
| Equal TFM | 1.087349 |
| Calibration-selected TFM pool | 1.093040 |

Simple averages are controls declared before this diagnostic, not automatically selected replacement models. The best observed average is not independent confirmation. The native logistic reference replays all 9,951 original final predictions with zero error and checks 87 additional single-row forecasts against batch inference.

Technical uses Reference mode in four of the five final folds. Technical and Fundamental disagree on their top class on 18.05% of the original common external population; their date-mean NLL correlation is 0.631. Technical/Macro disagreement is 87.54%, with NLL correlation 0.249. Diversity therefore exists, but the tested meta-model does not establish incremental external value over these simple controls. These are descriptive associations rather than causal attribution.

The universe has seven development sectors; Utilities is represented only externally. Newly covered utilities test transfer to a sector absent from development, not prior in-sector learning. Price-return targets still exclude dividends; no total-return or portfolio-performance claim is made.

Repaired aggregate metrics, calibration tables, sector results, paired before/after comparisons and uncertainty intervals are retained in the PR's final research report/evidence archive. They must be read on their declared populations rather than compared directly to the smaller original sample.

## Verification

TDD first demonstrated absent revenue/cash-flow coverage and the rejected long fiscal quarter. Batch inference first failed to compile because the API was absent; after implementation a mixed native/fallback batch exactly matches the original single-row path, including raw probabilities, ordering and validation failures. The complete local suite passes 77 Fundamental/Ensemble/Macro tests, 62 unchanged Technical tests and 31 Python checks. Native source compilation covers twenty assemblies; production whitespace formatting passes.

The full repository CI validates Release/Debug builds, 602 integration tests, 31 architecture checks and 322 data-certification tests. On the native batch implementation commit the global coverage is 18,148/19,652 (92.3%) and changed C# coverage is 84/85 (98.8%). Both blocking 80% thresholds remain unchanged. The local standard CLI build was attempted but fails in sandbox Process.StartTime; full solution builds are validated in CI. Heavy real-data campaigns use isolated runtime binaries and run sequentially after a failed concurrent local attempt; failed attempts are not predictive evidence.

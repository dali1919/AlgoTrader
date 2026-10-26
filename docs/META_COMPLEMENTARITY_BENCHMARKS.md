# Expert complementarity and nested reference benchmarks

This experiment follows the merged coverage repair (#48). It freezes the repaired Technical/Fundamental/Macro forecasts, labels, universe and 2024H1–2026H1 outer folds. It does not recollect sources or retrain the three producers. Parent outcomes have already been inspected: this is retrospective exploratory research, not independent confirmation or model promotion. News remains excluded.

## What changes

The frozen grid in `research/meta-complementarity/protocol.v1.json` contains seven expert subsets (T, F, M, TF, TM, FM, TFM), each under three LightGBM capacity profiles:

| Profile | Iterations | Leaves | Minimum rows per leaf |
| --- | ---: | ---: | ---: |
| legacy | 80 | 7 | 10 |
| small | 40 | 3 | 100 |
| stump | 40 | 2 | 250 |

Learning rate, seed, targets, probability floor, chronological calibration fraction and support thresholds remain unchanged. The smaller profiles impose structural regularization; they do not claim a new L2 penalty. All native candidates use identical qualified development OOF rows and identical outer test observations.

There are also 31 simple controls: uniform probabilities; a fitting-only date-weighted historical prior with one pseudo-date per class; the actual native Technical producer's historical frequencies; and each equal expert pool shrunk toward the fitting prior with alpha 0.25, 0.50, 0.75 or 1.00. These are controls, not newly hard-coded production coefficients. Native frequencies retain the existing distinction between a known development issuer and an unseen external issuer.

## Honest expert ablation

`LightGbmMetaOptions.ExpertSubset` is an optional schema-bound native feature mask. The default null is omitted from JSON and preserves existing model identities and schemas. Actual producer probabilities, model IDs, knowledge timestamps, availability flags and source snapshots remain intact. The mask creates a separate native input buffer and zeros only excluded expert columns before both fitting and inference. Context and asset-class columns remain unchanged. No expert is relabelled and no fabricated probabilities are stored as source evidence.

All candidates retain the original complete-source requirements. Ablating Macro does not create new coverage on missing-Macro dates, and a configured unavailable Macro remains withheld. Existing Technical fallback behavior is retained and explicitly labelled. The ablation option is not a new live routing policy.

`LightGbmMetaPredictor.PredictMany` validates every source snapshot, preserves order and fallback modes, then loads the native data view once for the included rows. Tests compare its selected and raw probabilities exactly against the original single-row path. Missing/invalid source checks remain in force.

## Chronological model selection

For each outer fold, the last 20% of unique OOF dates form a selection window. Inner rows must precede that window and their labels must mature strictly before it. Each native candidate fits and calibrates on this earlier, purged prefix using the existing chronological partition. Its calibrated predictions are evaluated on the separate selection tail. Thus a candidate's fitted temperature cannot select itself on its own calibration data.

The winner is chosen by date-weighted selection log loss, then Brier, then ordinal candidate name. Outer outcomes and external issuers never enter this choice. All native candidates are refitted on the full mature pre-test OOF history, with their own chronological calibration; the chosen configuration remains fixed during the outer test. Simple fitting priors use the same purged fitting-date boundary as the native candidates. The full candidate grid and all predictions are retained, even when a simple reference wins.

Selection metadata records the boundary, support, label knowledge, OOF identity, all inner scores and the winner. It is checked independently. No candidate or selector is staged, promoted or activated.

## Parent evidence and reproducibility

The study verifies the parent source-plan/forecast identities, sealed OOF hashes, development roles, mature labels and intact producer artifacts. It replays the native outer Macro forecasts and both original two-/three-expert meta-models on every retained complete test row before accepting the comparison. The independent analyzer additionally requires the unchanged full-feature legacy LightGBM refit to reproduce the parent probabilities.

This is a replay of the sealed prior producer evidence and native Macro/meta pipelines. It does not claim a new complete ingestion or Technical/Fundamental producer replay from raw prices/accounts; that evidence remains in the #48 archive.

Use extracted parent `repaired-base` and `repaired-meta` directories without editing their plans. Their raw price paths are not reopened by this counterfactual study.

```text
meta-ablation-study repaired-base repaired-meta protocol.v1.json fresh-output
```

```bash
python scripts/analyze-meta-ablation.py fresh-output fresh-analysis.json
python -m unittest discover -s scripts/tests
```

Outputs retain original OOF/test inputs, inner and outer native models, selection scores, every forecast and date-weighted summary. The analyzer recomputes native metrics, checks selections and reports paired TFM-versus-TF/TM/FM marginal contributions for each capacity, plus selected-policy comparisons against historical priors, the equal TFM pool and the original TFM model. Bootstrap intervals use 2,000 draws of 63-session circular blocks within folds after averaging assets within each date. They are descriptive and not adjusted for multiple comparisons.

Do not choose a production winner from the best outer candidate. Data reuse, survivorship bias, overlapping labels, limited regimes, sector imbalance and returns excluding dividends remain limitations. A prospective or otherwise untouched confirmation and a portfolio simulation are still required before any profitability claim.

## Verification

TDD first failed because expert masking, native batch prediction and the ablation study were absent. Tests then verify masking without evidence mutation, schema isolation/default compatibility, exact batch/single probability parity, fallback order, invalid subset rejection, native fixture end-to-end selection, strict label boundaries and tampered OOF rejection. The complete local suite has 79 Fundamental/Ensemble/Macro tests, 62 unchanged Technical tests and 33 Python checks. Native source compilation covers twenty assemblies. Both existing blocking 80% coverage gates remain unchanged; full solution validation is performed by repository CI.

Final real-data metrics and independent uncertainty checks are retained in the PR's research report and evidence archive. Predictive improvement is not presumed from extra candidates or smaller trees.

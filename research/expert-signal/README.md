# Standalone expert signal falsification

This retrospective experiment asks whether any existing raw expert has a stable probability advantage before adding more aggregation. The target, universe and five outer periods remain fixed. No expert is tuned, selected or activated from these evaluation outcomes.

The three fixed claims are raw Technical, raw Fundamental and raw Macro versus a reference selected on earlier validation data. The four reference candidates are uniform probabilities, a global historical class prior, a three-bucket 60-session momentum rule, and a fixed regularized multinomial logistic regression using return20, return60 and volatility20. All references use global coefficients/probabilities with the same policy for known and unseen issuers. Training has equal total weight per date; the class prior and momentum buckets have one date-unit pseudocount per class.

For each test fold, fitting uses development-only labels mature strictly before test minus 12 calendar months. Validation decisions start at that boundary and their labels must mature strictly before test. Only the simple reference is selected by date-weighted validation log loss, Brier and frozen candidate order. There is no refit after selection. Scaling and all linear coefficients are fit on training data only. All baseline parameters, partition hashes, validation scores and selections are retained.

The primary population is the identical complete T/F/M external panel: 4,584 observations, eight unseen issuers, five half-year periods. Development results, each issuer and each period are reported separately. Raw expert probabilities come from the sealed native producer campaign. Macro raw probabilities are recovered by analytically inverting its retained temperature; this is an invertible transform of positive three-class probabilities, not a newly trained model. A separate native predictor parity check should accompany the scientific evidence.

The frozen exploratory gate requires lower log loss than both the validation-selected simple reference and the global prior, Brier no worse than either, positive gain against the selected reference in at least four of five periods and six of eight external issuers, and a strictly positive lower uncertainty bound. Shared-date circular blocks of 63 sessions preserve contemporaneous cross-asset dependence; issuer clusters are also resampled jointly across periods. With three fixed expert claims, two-sided 98.333% Bonferroni intervals are reported, alongside descriptive date-only 95% intervals. Only eight issuer clusters and roughly two horizon-length blocks per half-year limit precision.

The protocol is registered before the new baseline fits, but the expert predictions and test periods have already been inspected. A passing result is only an exploratory candidate for genuinely fresh confirmation. Failure stops further aggregation of this target/features hypothesis. Neither result is economic or production validation.

Inputs are the immutable calendar-refit artifacts produced by commit `efa3d1cf0ac9ec64ffbd04e0b3c4c8121b97f088` (PR #50); that PR need not be merged to read these JSON artifacts. The producer dossier is Library file `libfile_f28463d6780c8191b33592afac2a98f0`. The new script is independent of producer runtime code and can be reviewed separately on master.

```bash
python -m pip install -r scripts/forward-audit-requirements.txt
python scripts/experiment-expert-signal.py NATIVE_BASE NATIVE_META QUALIFIED_CORPUS/series.json research/expert-signal/protocol.v1.json NEW_OUTPUT
python -m unittest discover -s scripts/tests -p test_expert_signal.py
```

Every required input is SHA-256-bound by the protocol. The run rejects changed inputs, altered native lineage, duplicate observations, mismatched labels/populations, fitting contamination and unbalanced panels used for joint inference. It writes to a fresh directory and retains forecasts and fitted simple models. Reconstruction, survivor selection, no-dividend single-vendor prices and the upstream scoped qualification limits remain; this is not independent vendor certification.

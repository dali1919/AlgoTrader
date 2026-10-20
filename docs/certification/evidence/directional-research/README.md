# Directional research execution evidence

Executed on 20 October 2026 against the fixed ten-instrument daily USD historical reconstruction. This is execution evidence for the new three-class research protocol, not a replacement or extension of an issued certificate. See [financial design](../../../adr/0020-price-only-directional-probabilities.md) and [measured result](../../../DIRECTIONAL_RESEARCH.md).

## Local red / green

- dataset-red.xml: ten failing cases before the adaptive-band/classification implementation; dataset-green.xml: the same ten cases pass.
- model-red.xml: seven failing cases before the classifier/chronological experiment implementation; directional-green.xml: all 17 directional unit cases pass after implementation, including immutable-at-decision bands, rescaling, future perturbations, probability normalization, three-class fitting, invalid inputs, JSON model replay and chronological folds.
- unit-green.log: the complete 344-case unit suite passes, with zero failures/skips.
- corpus-green.xml: five cases pass, covering the real approved corpus and refusal to overwrite an existing file/directory.
- python-tests.log: 226 policy tests pass, including six independent directional-oracle regressions.
- artifact-mutations.json: the independent verifier rejects both a modified probability and a modified realized class in otherwise complete campaign copies. Original outputs are preserved.

## Actual-corpus replay

directional-replay.json records 26,180 mature labels, all 29 models' normalizers/inference, 17,020 scored predictions and ten latest forecasts. The report SHA-256 is `f674493d0b84e7505291bf1c4a9be3a6e26bda4bcfda67b2db84af31d0c28857`. Multiclass Brier is 0.5759969153 versus 0.5785174503 pooled-frequency and 0.5554873569 per-asset-frequency references. PredictiveValidation remains NotEstablished. No parameters were retuned after this result.

binary-regression.json records successful replay of the original downside experiment. Its report remains byte-identical to the prior campaign: SHA-256 `669d950f770269ca99a07daaf7461416018b7c0463b248b9216b123f7c49c513`. price-stability.json confirms that the original corpus, manifest, four issued certificates and binary comparison protocol are unchanged.

Fresh .NET 8.0.422 Roslyn builds of the changed assemblies/runner ran with warnings as errors. Targeted whitespace verification passed. Standard local SDK attempts are recorded in local-build.log and local-test.log: build exits 1 without a diagnostic error, and the test CLI aborts in Process.GetStat/StartTime before discovery. These are not counted as successful standard builds/tests. The PR links the published revision's standard GitHub builds, analyzers, complete test suites, original 80% coverage gates and downloadable source/protocol/dataset/model/prediction artifacts.

The generated latest.json records the actual generation time and explicitly marks the forecasts RetrospectiveReconstructionNotProspectivelyRegistered. The data stop on 16 October 2026; these are not live or prospectively registered estimates. Full offline outputs are retained in the CI artifact rather than duplicated in source control.

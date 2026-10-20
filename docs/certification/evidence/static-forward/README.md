# Static forward projection execution evidence

This increment separates descriptive technical state from a fixed-horizon historical conditional forecast. These receipts do not replace an issued data certificate and do not establish a directional trading advantage.

## TDD and local execution

- `compile-red.log`: projection tests were written before the public projection APIs; compilation failed on the missing types. This is a compile-stage receipt, not an assertion-stage NUnit result.
- `hierarchy-red.nunit.xml`: a coherent-count but inconsistent asset/global class hierarchy was initially accepted; the new assertion failed before aggregate hierarchy validation was added.
- `support-red.nunit.xml`: the reported support risk initially omitted the global-support shortage; the test failed before the global component was included.
- `calendar-red.nunit.xml`: the campaign initially accepted a feature observation outside the declared sessions; the test failed before calendar-membership validation.
- `horizon-red.nunit.xml`: relabelling the horizon without rebuilding five-session outcomes initially passed; the test failed before source-session outcome-maturity validation.
- `unit-green.nunit.xml`: 19 executed NUnit cases cover exact shrinkage at both hierarchy levels, normalized amplitude, expected/modal class disagreement, real support/fallback, missing factors, forecast/protocol identity, chronology, null tails, deterministic JSON reload, artifact integrity and separate historical reliability.
- `runtime-green.nunit.xml`: five executed NUnit cases cover JSON fit/project replay, past-only chronological selection, all-family archives, future perturbation, no-overwrite behaviour, explicit calendars and horizon consistency.

.NET 8.0.422 Roslyn compilation with warnings as errors and NUnitLite supplied the local receipts. Final standard solution builds, analyzers, formatting, all suites and both unchanged 80% coverage gates are assessed by GitHub Actions on the published head; local receipts alone do not imply their success.

## Retained real-corpus experiment

- `plan.json`: the fixed candidate/protocol plan archived before output inspection.
- `feature-verification.json`: retained features/labels and the original 17,020 comparison keys/targets were checked against the previous campaign.
- `analysis.json`: paired metrics, ablations and block-bootstrap uncertainty; see the validation guide for interpretation.
- `independent-replay.json`: independent reconstruction of selected tables and 17,030 evaluated/latest forecasts, including moments, shrinkage and probabilities.
- `production-runtime-parity.json`: the reusable repository campaign reproduces the exploratory runner's 17,020 evaluation forecasts, ten unlabelled latest forecasts, all candidate trials and selections without model-identity drift.

The source request, 145 table artifacts and full outputs are retained separately rather than duplicating the market corpus or large campaign outputs in git. All inputs remain the declared current-vintage retrospective reconstruction. No class weights, bins or family were changed after observing the evaluation result; the selected forecast remains strongly Stable-dominated.

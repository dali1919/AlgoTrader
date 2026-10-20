# Lot 6 — First reproducible market learning experiment

The first implementation joins the accepted market data scope to explicit five-session labels, purged chronological folds, a logistic baseline and independent numerical replay. See [ADR 0019](adr/0019-reproducible-market-baseline.md) for design and boundaries.

The equity/ETF price reference is now maintained under the [frozen price scope policy](PRICE_RESEARCH_STABILITY.md). CI rejects replacement corpus anchors, issued-certificate drift and changes to the market-only comparison protocol. This guard preserves the existing qualification and does not widen it.

## Run

Use the .NET 8 SDK from the repository root. Select an output directory that does not already exist:

```sh
dotnet build AlgoTrader.sln -c Release --warnaserror
dotnet test tests/Unit/AlgoTrader.UnitTests -c Release --no-build
dotnet test tests/Integration/AlgoTrader.IntegrationTests -c Release --no-build
dotnet run --project tools/AlgoTrader.ResearchBaselineRunner -c Release --no-build -- . TestResults/ResearchBaseline
python3 scripts/verify-research-baseline.py --output TestResults/ResearchBaseline
python3 scripts/verify-price-research-stability.py --output TestResults/ResearchBaseline
```

The retained corpus and its externally stored manifest are tracked under docs/certification/evidence/lot2/scoped-reference-deployment/corpus. No credentials or external network calls are required. The manifest is a repository trust anchor, not proof that any arbitrary package is financially authoritative.

Outputs: source.json, protocol.json, ten *.dataset.json snapshots, report.json and independent-replay.json. Models include coefficients, means/scales, training hash/cutoff, class counts and both baselines. Report predictions retain their model identity. Re-run into a fresh directory; dataset/model/report identities are deterministic for identical inputs and settings. Source receipts identify the exact source and the CI commit when available. The independent verifier rejects source drift and mismatched corpus, labels, features, model normalizers, predictions or Brier scores.

## First executed retrospective result

The local .NET 8 Roslyn/NUnitLite campaign produced 28 quarterly models and 17,020 evaluated predictions over 2020–16 October 2026. The independent Python replay checked 26,180 mature labels, all 28 normalizers/models' inference and all 17,020 probabilities. The last five sessions remain unlabelled; 90 sessions warm up each instrument.

| Measure | Observed |
| --- | --- |
| Positive labelled predictions | 570 / 17,020 (3.349%) |
| Model Brier | 0.0329567670 |
| Global prevalence reference Brier | 0.0326468320 |
| Per-asset prevalence reference Brier | 0.0327285761 |
| Global-reference Brier skill | -0.949% |
| Per-asset-reference Brier skill | -0.697% |
| Average precision | 0.0375809883 |
| Log-loss | 0.1516972714 |

Both 20- and 60-session bootstrap intervals for the Brier difference against the global baseline include zero. This first market-only classifier does not establish an improvement over the simple references. No parameters were changed in response to this result. Small differences across platforms should be assessed with the declared numerical tolerance rather than relabelled as new financial evidence.

The whole historical campaign is RetrospectiveDevelopment. Years 2024–2026 are not advertised as a pristine independent holdout. Market data certification, experiment execution and predictive validation remain separate. No trading-return claim is made.

## Verification evidence

New NUnit tests cover exact session horizons over weekends, incomplete tail labels, future-price perturbations, malformed series/protocols, legacy JSON compatibility, deterministic cross-asset replay, empty/overlapping folds, embargo exclusions, probability metrics/ties, block bootstrap, real retained reference qualification and actual SQLite dataset/report restart with mutation rejection. Existing event-model and dataset workflows run as regressions.

Recorded TDD receipts: 13 dataset cases red before implementation, four experiment cases red, one retained-source case red and one bootstrap case red. The passing local full unit run has 327 cases; targeted SQLite/API integration has three passing cases. The retained-source acceptance passes on the actual corpus. Local standard MSBuild aborts on this host's process metadata; direct SDK Roslyn compiles with warnings as errors and NUnitLite supplies local receipts. Normal solution builds, analyzers, adapter discovery and coverage are assessed by GitHub Actions. See the PR and research-baseline-evidence artifact for current source-bound results.

The initial baseline campaign had 214 passing Python policy tests. Later price-stability and [directional research](DIRECTIONAL_RESEARCH.md) increments add policy regressions; consult their execution evidence and the current PR for consolidated counts. Historical Lot 1 requirement dispositions, Lot 2 integrity decisions and all issued certificate files are retained. No coverage threshold or original assertion is relaxed.

## Next increments

1. Qualify macro corpus/vintages, implement as-of features and compare on identical evaluation rows.
2. Qualify documentary availability and add text-only/combined ablations without retrospective feature selection on confirmation data.
3. Freeze a prospective protocol and register predictions before outcomes; implement a separate controlled inference/registry workflow.
4. Reuse the pre-2008 feasibility study to qualify a separate 2005–2009 stress dataset.

These are explicit remaining tasks. This implementation does not certify the full future model or extend the existing data certificates.

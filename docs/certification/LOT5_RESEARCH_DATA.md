# Lot 5: reproducible Quant Research data

## Decision and inherited scope

The executable [contract](LOT5_SCOPE.json) accounts for all 18 original requirements in campaigns L (DBR-101–108) and N (DBR-115–124). Issuance is conditional on the current build, actual passing TRX receipts, both blocking 80% C# coverage gates, renewed temporal/operational qualification and an independent financial replay. The generated `TestResults/Lot5/certificate.json` is the execution result; this document is not a substitute for it.

The only successful decision is `CertifiedForDeclaredResearchDataScope`, with `ScopedDataBacktestReady=true`, `GlobalLot5Certified=false`, `FullGlobalReleaseEligible=false` and `ExecutionReady=false`. It composes the accepted Lot 2 certificate and current Lot 3/Lot 4 controls without replacing their original evidence.

The scope remains the fixed ex-post ten-instrument, daily USD, 2016-01-01–2026-10-16 `HistoricalReconstruction` basket. Factors remain `CaptureTimeOnly`; distributions follow `ReinvestGrossAtEventClose-v1`, with no fees/taxes or foreign-currency cash. Europe/Asia exposure is through US-listed ETF proxies VGK/EWJ/EWH, not direct local-market or FX execution qualification.

## Issued execution

The certificate was issued on executable source `d4e4d192de7d6fb2b79bf4a048d8a5b5040dfafd` in both [push CI](https://github.com/dali1919/AlgoTrader/actions/runs/39312795147) and [pull-request CI](https://github.com/dali1919/AlgoTrader/actions/runs/39312804044). All 13 workflow executions passed, including Windows. The complete campaign passed 1,236 NUnit tests and 202 Python tests with no failed/skipped NUnit cases. Coverage was 12,688/13,823 global C# lines (91.8%) and 67/67 changed lines (100%); both 80% gates remained blocking.

The emitted decision is `CertifiedForDeclaredResearchDataScope`, accounting for all 18 requirements and observing all 21 mandatory research methods. It includes renewed qualification of the 43 mandatory temporal methods and 33 operational methods, the independent 54,260-point financial replay, forty dataset identities and the independently decoded portable archive.

The [downloaded dossier](https://github.com/dali1919/AlgoTrader/actions/runs/39312795147/artifacts/12216977936) has ZIP SHA-256 `87de096b838d9000d9836b8ab837cb74b897a196906c4473febb1dbebc5fac45`. Independent replay confirmed that its pre-execution fingerprints match the exact source and that its market/window and archive/feature proofs recompute identically. The ZIP contains `certificate.json`, `pre-execution-source.json`, `production-series.json` and `portable-archive.json`. The original TRX/coverage receipts are retained separately in that run's `recovery-drill-evidence` artifact. Preserve both artifacts for a full later replay.

Qualification and merging are separate: these results were obtained on PR #36 before merge. Later documentation commits do not relabel the certificate's executable-source identity or expand its scope.

## Implemented controls

`ResearchDatasetArchive.Export` produces a bounded JSON envelope containing a canonical catalog, training dataset, analysis context and every referenced source payload. Each source's exact UTF-8 bytes, version, family, availability and SHA-256 must agree with the manifest. Import verifies the envelope and repeats domain validation. Missing, extra, duplicate, future or altered inputs fail. Catalog/proxy rationale, feature order and label definitions survive export/import and a fresh isolated SQLite database restart.

This is a transport API in the Domain library; existing HTTP/model workflows do not silently switch to it. Payload hashes establish identity/integrity, not publisher authenticity. Callers must retain trusted capture anchors and resolve native versions through the existing verified-input path. The cross-source transport fixture is explicitly synthetic; it does not qualify real macro/document corpus completeness.

The integration campaign emits the exact exported envelope after fresh-database replay. An independent Python decoder verifies the outer checksum, every source reference/payload, catalog linkage, feature dimensions and availability, and label maturity. Its archive and feature-payload hashes are mandatory in the final certificate; a .NET-only round trip is insufficient.

`ResearchWalkForward.Select` accepts explicit training start, test start, test end and pre-test embargo. Windows are half-open. Training observations precede the test, labels must exist, and both `OutcomeKnownAt` and label `AvailableAt` must be strictly before test start. A closed outcome interval ending exactly at the test boundary is purged. The pre-test gap is applied to feature timestamps; there are no post-test training observations requiring a post-test embargo. Test membership uses features independently of label maturity. Empty usable folds and future features fail. Repeated event names retain their dated identities. This additive primitive does not certify predictive performance or replace the existing model's evaluation path.

The real-data campaign replays the original hash-bound 54,260 native observations and 27,130 primary closes. Production .NET emits both complete split-only and gross-reinvestment series. Python independently computes wealth using adjacent-price recurrences and Decimal arithmetic; it does not import the production return implementation. All 54,260 series points must agree within the explicit numerical tolerance. Raw prices and session identities must agree exactly.

Forty frozen asset/window datasets are identified independently: COVID 2020, the 2022 geopolitical window, rates 2022–2023 and the 2026 research window, for every asset. Their manifests retain counts, observed date bounds and deterministic dataset hashes. They characterize reconstructed market data; no crisis label, causal explanation or predicted outcome is hardcoded. Later rows cannot change earlier window identities. Session dates never imply that current captures were available historically.

## Requirement dispositions

| Requirements | Mandatory proof / boundary |
| --- | --- |
| DBR-101–107 | Rerun source/schema, checksum, native snapshot, retained-version, catalog, separate-label and immutable-dataset tests |
| DBR-108 | Exact source-payload manifest and dataset transport, canonical identity, fresh isolated database replay; synthetic cross-source scope |
| DBR-115–116 | Feature/label timing rejection, chronological purge, label-release cutoff, explicit pre-test embargo, dated identity and invalid/empty-fold rejection |
| DBR-117 | Outside the unchanged 2016–2026 period; 2008 is not certified |
| DBR-118–120 | Real retained market windows and offline revision guards; actual pandemic/geopolitical documents and macro publication-time completeness excluded |
| DBR-121 | Raw identity and independent split/gross wealth recurrence on the complete retained corpus |
| DBR-122 | Retained fixed-basket/proxy metadata; no survivorship-free historical constituent or delisting claim |
| DBR-123 | Reject execution readiness; spread, liquidity, trading costs and profitability remain unqualified |
| DBR-124 | Source-bound composed decision that rejects missing mandatory methods, altered scope, stale source, missing windows or failed evidence |

The original Lot 1 matrix and gap register remain historical baselines. Scoped dispositions are recorded in `LOT5_SCOPE.json` rather than rewriting their original global statuses.

## Reproduction and evidence

The main CI captures all source/build/test/workflow inputs, the scope contract, original inherited certificate and frozen corpus before execution. It runs the complete solution, checks coverage, issues the current operational certificate and then invokes `scripts/qualify-lot5.py`. The script independently requalifies temporal receipts, verifies the operational certificate against the same receipts, recomputes the financial oracle and emits the final dossier. Both `push` and `pull_request` executions must succeed on the Lot 5 branch.

For an explicit local replay, use a clean .NET 8 build, capture source with `python3 scripts/qualify-lot5.py --capture-source TestResults/Lot5/pre-execution-source.json`, and execute the main CI steps in order. Issuance requires the original nine TRX receipts, coverage log and current operational certificate; see the complete command in `.github/workflows/ci.yml`. `python3 -m unittest discover -s scripts/tests -v` exercises the independent arithmetic and adverse qualification policies. No live supplier/OpenAI call is required.

The `lot5-research-data-certificate` CI artifact retains the production series, portable cross-source archive, before-execution source hashes and generated certificate for 90 days. The certificate embeds receipt hashes, exact corpus/source identities, independent archive/feature hashes, inherited qualification, forty dataset identities and all 18 dispositions. A green workflow without this issued artifact does not establish Lot 5 qualification.

TDD: the initial 21 archive/fold tests failed before implementation and then passed; the independent oracle and decision policy also failed before their implementation. Further boundary cases cover empty folds and mismatched source metadata. Local Roslyn/NUnit runs supplement validation; clean SDK build and coverage results come from GitHub CI.

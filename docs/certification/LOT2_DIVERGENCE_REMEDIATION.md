# Lot 2 divergence analysis and remediation

> Historical campaign record. Read [current Lot 1/Lot 2 status](README.md) first. The later retained Yahoo reference rule adjudicated all 933 raw-close differences for the declared reconstruction scope, and Windows issued the scoped reference-deployment certificate. Earlier counts, unresolved price statements and local/Windows execution limitations below are not the latest scoped verdict. The separate global qualification remains ungranted.

## Decision

The implementation defects are corrected; the historical data remain **NotCertified**. Keep Twelve Data primary, Alpaca independent, and Alpha Vantage supplementary weekly. Retain the ten-instrument 2016-01-01–2026-10-16 scope and original financial tolerance parameters.

## Quantitative findings

The retained collection contains 54,261 daily observations and 27,130 common sessions. The original QA maximum-based threshold flagged 1,174 closes. Production uses the existing additive allowance `0.01 + 0.0001 * primaryClose`, which rejects 933 pairs and accepts 26,197. The collector now uses that same production rule, including bounded floating-point representation noise; zero tolerance remains exact.

All original QA discrepancies precede or include 2022-06-02. This concentration supports investigating historical aggregation conventions, but does not establish a universal cause. On VGK 2019-03-06 and EWH 2020-07-22, retained SIP trade diagnostics contain earlier exchange-code P closing trades at the Twelve Data daily price, followed by exchange-code T closing-cross trades at the Alpaca daily price. This is concrete evidence of different available closing prints on those sessions; it does not authorize rewriting all disputed daily closes. SPY 2020-03-12 remains unresolved by the short closing-window probe.

Twelve Data also returns EWJ on 2025-12-25, a closed session in the retained calendar. Calendar snapshots cover only the explicitly bound NYSE-family venues and years; missing coverage elsewhere remains a release blocker.

## Implemented corrections

- Explicit typed adapter settings and host binding: certification requests Alpaca SIP/raw and Twelve Data none/raw. Legacy request defaults remain available. Returned prices retain their actual adjustment convention.
- SQLite accepts the explicit dividend-only and split-and-dividend price conventions, preserving their distinct names in the revision journal. These are not relabeled as raw prices or total-return series.
- Optional reconciliation minimum provider count, set to two in the certification profile. Missing eligible independent observations fail closed, including after point-in-time filtering. Legacy profiles without this requirement retain their previous semantics.
- Cache-only collector replay partitions conflicts and known closed sessions into auditable quarantine without modifying original observations. Candidate rows require agreement from both providers. The 934 findings retain 1,867 observations; 52,394 observations form candidates, not certified data.
- Historical baseline source archives preserve the original evidence hashes. Current modified source hashes are also included in integrity reporting.

The generated `appsettings.Certification.json` belongs beside the built/published executable, whose content root is its base directory. Select it with `DOTNET_ENVIRONMENT=Certification` and supply secrets through the environment. Background bootstrap remains disabled. The native synchronizer is a fallback ingestion workflow: this configuration alone does not make it collect both sources. The dedicated dual-source collector is required for the demonstrated campaign, and the selector refuses to certify single-source native history.

## Validation and limits

Red checks cover missing quorum, adapter request conventions, quarantine boundaries, zero-tolerance behavior, and SQLite rejection of valid adjustment conventions. Green local checks include 208 certification tests, 281 unit tests, 561 integration tests, 101 Python tests, source traceability and whitespace verification. Exact execution logs are retained alongside this report's evidence.

The affected integration project builds with zero warnings/errors. A full local Release solution build was attempted but fails in unrelated smoke projects and Benchmark API because the local dependency cache lacks NUnit/OpenAPI compile references; it is not reported as passing. GitHub full builds and both unchanged 80% coverage gates remain required.

Offline replay deliberately returns exit code 2 because provider comparisons still fail. No new provider capture, full native-store corpus ingestion, complete corporate-action/factor-vintage qualification, or Windows operational certification is claimed. Do not waive the 933 conflicting pairs, missing calendar/lifecycle references, or existing operational blockers.

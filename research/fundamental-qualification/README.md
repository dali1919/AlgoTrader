# Fundamental completeness qualification

This opt-in research tool measures complete windows under the existing native nine-ratio corporate contract. It retains a strict 180-day maximum age, source-bound disjoint balance-sheet debt, historical-reconstruction knowledge mode and all supplied exchange sessions. It does not impute missing values, train models or certify security continuity. Any reviewed source mapping requires a new replay and must not relabel historical receipts.

## Exact event intervals

`FundamentalCoverageIntervals` divides an ordered UTC decision schedule at every native fact-publication boundary and every potential revenue-staleness expiry. Facts enter strictly after their availability boundary; expiry occurs at midnight on day181. Between these boundaries the native eligible facts and ratio-presence state are constant. Only completeness and numerical ratio values can be extended over the interval: age and snapshot identity belong to its first decision and must not be presented as daily snapshot identities.

The runner evaluates and validates the unchanged native builder at each interval start, preserves its first snapshot ID and source checksum, and records the exact first/end-exclusive calendar indices. Every input issuer must receive an explicit success or blocked status; consumers must reject incomplete issuer/session support. Input files require symbol, exact ten-digit CIK, path, original observedAt and SHA-256. Decisions require session and close. Outputs must be new files.

The companion SEC parser accepts integer and ASCII-digit-string representations of the same CIK while preserving exact issuer matching. It rejects signs, whitespace, decimals, oversized strings, non-ASCII digits and alternate identities. This representation fix does not authorize predecessor/successor joins or alter a source fact.

## Reproduce

```bash
dotnet build research/fundamental-qualification/Runner/FundamentalCoverage.Runner.csproj -c Release --warnaserror
dotnet run --project research/fundamental-qualification/Tests/FundamentalCoverage.Tests.csproj -c Release -- --result=coverage-tests.xml
dotnet test tests/Unit/AlgoTrader.Fundamental.ML.Tests/AlgoTrader.Fundamental.ML.Tests.csproj -c Release

dotnet research/fundamental-qualification/Runner/bin/Release/net8.0/FundamentalCoverage.Runner.dll \
  inputs.json sessions.json new-intervals.jsonl
```

Eight interval controls cover strict publication timing, UTC staleness, mixed issuers, ordering and invalid schedules; six failed with the initial permissive implementation. Eighteen additional issuer-format controls include fifteen failures/errors before correction. Independent retained-data replay compares interval completeness against the earlier exhaustive daily native audit. Detailed source captures and per-company results remain in the private reproduction dossier.

## Admission limits

The [37-candidate debt audit](DEBT_SCOPE_AUDIT.md) is a retained historical assessment. Its accession-only total fallback is retired: passing an approval list to the parser is rejected, and numerical completeness no longer authorizes debt admission. Current callers must supply hash-bound calculation/instance captures under the shared [debt qualification rule](../../docs/DEBT_QUALIFICATION.md). The coverage runner exports every accession/period disposition and qualification evidence identity. GEHC's note-level current maturity is not added to its reported current borrowing aggregate. Remaining ambiguous periods are quarantined before studies.

Fundamental completeness, price quality, issuer/security identity, corporate events and chronology remain distinct gates. New issuer discovery and current SEC metadata do not establish a historical investable universe. Companies with malformed source facts remain blocked pending source review. The joint certified admission list remains empty while identity/event evidence is unresolved; numerical completeness alone cannot activate training.

## Frozen producer compatibility

The earlier source-qualification receipt and its native-producer binding remain immutable. A reviewed migration separately binds the current parser and an exact archived copy of the historical parser. The verifier checks both versions, every unchanged dependency, and rejects unregistered edits or altered archives. The earlier numeric-CIK compatibility comparison applies to the representation-only commit 92c13828731e6e1dc0cd5dfdb65faecd98211285. Current v2 accounting semantics require a fresh coverage audit and do not claim equality with v1 outputs. Neither historical output hashes nor a frozen receipt are rewritten to describe newer code.

## Parent-income semantics in Corporate-Compact-v2

NetIncomeLoss denotes income attributable to the parent. ProfitLoss includes noncontrolling interests and is not an alias. Parent income may be reconstructed only as ProfitLoss minus an explicitly reported signed NetIncomeLossAttributableToNoncontrollingInterest for the same period and accession, using the latest component availability and composite provenance. Missing minority income is never assumed zero. Direct reported parent income remains authoritative. Historical v1 receipts retain their old producer; current coverage must be recalculated, and prior model artifacts are not promoted by this correction.

## Generic debt qualification replay

The [37-issuer replay](GENERIC_DEBT_QUALIFICATION_2026-11-02.md) and [machine-readable results](generic-debt-qualification-results.json) supersede accession-only debt approvals. They report accepted partitions, quarantines, coverage gains/losses and unchanged other-eight-factor values. Software CI and accounting qualification remain distinct controls.

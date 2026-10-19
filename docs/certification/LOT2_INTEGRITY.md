# Lot 2 — Integrity and financial consistency certification

Verdict: **NotCertified**. Full Data Backtest-Ready certification remains blocked.

Scope: campaigns A, B, C, H and I; DBR-001–026 and DBR-065–082 (44 P0 requirements).
Baseline: `dfde5963352261094e062d8df61c18b10ece3a9e` (merged PR #32); remediation changes provider reconciliation and rejects ambiguous equal-capture revisions.

Executed: **304 passing NUnit cases**, including 13 new independent SQL/backup cases; no failures or skips.
These include broader fixture regressions; passing case counts do not equal independently qualified requirements.

| Assessment | Requirements |
|---|---:|
| Partial | 10 |
| VerifiedOffline | 34 |

DBR-004, DBR-068 and DBR-069 now have retained per-case proof and are closed for their offline acceptance scope.
The Lot 1 assessment and its historical gap register are preserved; current Lot 2 dispositions are in LOT2_INTEGRITY.json.

## Engineering remediation

112 additional NUnit acceptance cases cover dated catalog/lifetimes, factor vintages, provider reconciliation, NYSE 2025/2026 references and production persistence recovery/reopen. Six additional Python oracle tests cover split/dividend/reinvestment/FX arithmetic and source eligibility.
The operational recovery drill restored four domains, 166 tables and 73 rows plus external content with all byte/schema/content hashes, integrity checks and foreign keys verified. Its RPO/RTO budgets apply to the synthetic drill, not a production SLO.
DBR-018 remains partial pending independent numeric financial evidence. DBR-023/026 are partially qualified for NYSE core 2025/2026 only. DBR-070 now includes two production persistence initializations, native market/macro and four raw-capture rereads after restore; deployed-corpus and full host-service qualification remain open. See LOT2_REMEDIATION.md for configuration and operation.

## Independent SQL and negative controls

- Three asset fixtures (SPY, QQQ, EWJ) retain one canonical row and ordered adjusted revisions 50/49/50, raw close 100; replay adds no revision.
- A forced second journal-insert failure leaves neither the earlier peer canonical row nor its journal entry.
- Direct updates to retained hashes and capture timestamps are rejected by SQLite guards.
- Deliberately bypassed repository validation demonstrates that the independent financial SQL detects invalid high, low and volume even when integrity_check passes.
- All four specialist domains restore a committed WAL snapshot without uncommitted probe rows; migration counts match, full integrity_check returns only ok and foreign_key_check returns no row.
- Existing tests independently exercise catalog FK/overlap constraints, source checksum tampering, corrupt headers/indexes, hot-journal recovery, concurrent writes and replay counters.

The injected invalid rows are negative oracle controls in disposable fixtures, not observed production incidents.

All ten remaining controls are implemented and tested; LOT2_QUALIFICATION.md describes the executable, hash-bound operational evidence gate. Implementation completion does not replace the missing operational evidence.

## Remaining release blockers

| Requirement | Owner | Required evidence/action |
|---|---|---|
| DBR-006 — Delisting and ticker reuse truth | Quant data engineer | Retain independent listing/delisting and ticker-reuse histories for configured instruments and compare dated resolution. |
| DBR-007 — Historical universe without survivorship bias | Quant data engineer | Extend the independently referenced TWTR/ACGL November 2022 transition to complete dated membership histories for the intended universe. |
| DBR-015 — Split-adjustment financial truth | Quant researcher | Retain independent split events and provider price captures; compare adjusted economic returns against the independent reference. |
| DBR-016 — Dividend-adjustment financial truth | Quant researcher | Declare dividend/reinvestment/FX conventions, retain independent cash flows and prices, and compare within reviewed tolerances. |
| DBR-017 — Corporate-action adjustment vintage eligibility | Quant researcher | Retain provider adjustment-factor publication/capture vintages and qualify strict historical eligibility on real actions. |
| DBR-018 — Cross-provider numeric price reconciliation | Quant researcher | Configure reviewed per-asset PriceReconciliation tolerances and retain independent aligned numeric price references and discrepancy dispositions. |
| DBR-023 — Real exchange timezone and DST oracle | Market data engineer | Extend NYSE core 2025/2026 (including the January 9 exceptional closure) to every required venue/year and historical source revision. |
| DBR-026 — Independent calendar source qualification | Market data engineer | Qualify complete calendar source publications, revisions and capture dates for every configured research window. |
| DBR-070 — Operational backup and restore acceptance | Persistence engineer / QA | Declare the deployed database/content inventory and approved RPO/RTO; drill a representative corpus with application startup and immutable-input verification. |
| DBR-074 — Physical corruption root cause has operational evidence | Persistence engineer / QA | Supply the actual preserved incident package, available workload/host/storage evidence or explicit unavailable reasons, unresolved-cause tracking and a verified recovery receipt. |

## Evidence and reproduction

LOT2_INTEGRITY.json binds every mapped method/parameter case, the source/test hashes and the three fresh NUnit XML files under evidence/lot2/.
304 cases = 197 certification + 94 selected integration + 13 selected unit cases. Filtered discovery totals are recorded separately.
The retained run used NUnitLite; affected adapter executions also ran locally. Normal solution builds, adapter regressions and both coverage gates run in CI.

```sh
python3 -m unittest discover -s scripts/tests -v
python3 scripts/verify-data-certification.py
python3 scripts/verify-lot2-certification.py --check
dotnet test tests/Certification/AlgoTrader.Tests.DataCertification/AlgoTrader.Tests.DataCertification.csproj --configuration Release
```

Regenerate the report with `python3 scripts/verify-lot2-certification.py` after explicitly rerunning and retaining evidence.
CI checks that committed reports reproduce exactly; it also reruns the normal unit/integration/certification suites with the existing 80% coverage gates.

## Qualification limits

- No production financial corpus or independent corporate-action history was supplied; the retained NYSE 2026 reference is an announced schedule only.
- Recovery tooling and a production-schema fixture drill qualify hashes, logical contents and declared fixture budgets; deployed corpus completeness, production SLOs and full host-service restart remain unqualified; production persistence startup and native rereads are qualified on fixtures.
- Corruption tests prove rejection/recovery boundaries, not the root cause of a real disk incident.
- Fresh scoped results supplement the immutable Lot 1 baseline; partial external-truth requirements remain open.
- Passing test cases are not the same as passing requirements; all 44 P0 requirements must be qualified.

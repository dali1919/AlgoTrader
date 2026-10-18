# Lot 2 — Integrity and financial consistency certification

Verdict: **NotCertified**. Full Data Backtest-Ready certification remains blocked.

Scope: campaigns A, B, C, H and I; DBR-001–026 and DBR-065–082 (44 P0 requirements).
Baseline: `dfde5963352261094e062d8df61c18b10ece3a9e` (merged PR #32). Production behavior is unchanged.

Executed: **192 passing NUnit cases**, including 13 new independent SQL/backup cases; no failures or skips.
These include broader fixture regressions; they are not 192 independent requirements.

| Assessment | Requirements |
|---|---:|
| Gap | 8 |
| Partial | 3 |
| VerifiedOffline | 33 |

DBR-068 and DBR-069 now have retained per-case proof and are closed for their offline acceptance scope.
The Lot 1 assessment and its historical gap register are preserved; current Lot 2 dispositions are in LOT2_INTEGRITY.json.

## Independent SQL and negative controls

- Three asset fixtures (SPY, QQQ, EWJ) retain one canonical row and ordered adjusted revisions 50/49/50, raw close 100; replay adds no revision.
- A forced second journal-insert failure leaves neither the earlier peer canonical row nor its journal entry.
- Direct updates to retained hashes and capture timestamps are rejected by SQLite guards.
- Deliberately bypassed repository validation demonstrates that the independent financial SQL detects invalid high, low and volume even when integrity_check passes.
- All four specialist domains restore a committed WAL snapshot without uncommitted probe rows; migration counts match, full integrity_check returns only ok and foreign_key_check returns no row.
- Existing tests independently exercise catalog FK/overlap constraints, source checksum tampering, corrupt headers/indexes, hot-journal recovery, concurrent writes and replay counters.

The injected invalid rows are negative oracle controls in disposable fixtures, not observed production incidents.

## Remaining release blockers

| Requirement | Owner | Required evidence/action |
|---|---|---|
| DBR-004 — Currency and venue identity validation | Quant data engineer | Qualify the stated oracle: Reject invalid or inconsistent identities rather than conflate instruments |
| DBR-006 — Delisting and ticker reuse truth | Quant data engineer | Qualify the stated oracle: Match independently retained listing/delisting dates without conflating identities |
| DBR-007 — Historical universe without survivorship bias | Quant data engineer | Qualify the stated oracle: Use constituents known at that date rather than today's survivor list |
| DBR-015 — Split-adjustment financial truth | Quant researcher | Qualify the stated oracle: Remove mechanical split jumps while preserving the independently expected economic return |
| DBR-016 — Dividend-adjustment financial truth | Quant researcher | Qualify the stated oracle: Match the declared dividend/reinvestment/FX convention within a documented tolerance |
| DBR-017 — Corporate-action adjustment vintage eligibility | Quant researcher | Qualify the stated oracle: Exclude future-known adjustment factors and preserve prior adjusted versions |
| DBR-018 — Cross-provider numeric price reconciliation | Quant researcher | Qualify the stated oracle: Explain or quarantine discrepancies beyond tolerance instead of selecting by priority alone |
| DBR-023 — Real exchange timezone and DST oracle | Market data engineer | Qualify the stated oracle: Match every boundary and zone rule without a one-hour or date shift |
| DBR-026 — Independent calendar source qualification | Market data engineer | Qualify the stated oracle: Prove reference completeness and provenance rather than treating synthetic fixtures as exchange truth |
| DBR-070 — Operational backup and restore acceptance | Persistence engineer / QA | Qualify the stated oracle: Meet the declared RPO/RTO and reproduce all required immutable research inputs |
| DBR-074 — Physical corruption root cause has operational evidence | Persistence engineer / QA | Qualify the stated oracle: Identify the cause or explicitly retain the unresolved incident and prove safe recovery boundaries |

## Evidence and reproduction

LOT2_INTEGRITY.json binds every mapped method/parameter case, the source/test hashes and the three fresh NUnit XML files under evidence/lot2/.
192 cases = 85 certification + 94 selected integration + 13 selected unit cases. Filtered discovery totals are recorded separately.
Local execution used NUnitLite because the local VSTest host cannot initialize its process diagnostics; normal adapter execution and coverage gates run in CI.

```sh
python3 -m unittest discover -s scripts/tests -v
python3 scripts/verify-data-certification.py
python3 scripts/verify-lot2-certification.py --check
dotnet test tests/Certification/AlgoTrader.Tests.DataCertification/AlgoTrader.Tests.DataCertification.csproj --configuration Release
```

Regenerate the report with `python3 scripts/verify-lot2-certification.py` after explicitly rerunning and retaining evidence.
CI checks that committed reports reproduce exactly; it also reruns the normal unit/integration/certification suites with the existing 80% coverage gates.

## Qualification limits

- No production financial corpus, independent corporate-action history or exchange publication was supplied.
- Backup cases qualify committed SQLite WAL snapshots and migration counts, not RPO/RTO or a complete research corpus.
- Corruption tests prove rejection/recovery boundaries, not the root cause of a real disk incident.
- Fresh scoped results supplement the immutable Lot 1 baseline; partial external-truth requirements remain open.
- Passing test cases are not the same as passing requirements; all 44 P0 requirements must be qualified.

# Data certification — Lot 1 baseline

> Current status: Lot 1 is complete for its foundation scope. Counts below belong to its closure baseline; they are not a consolidated current gap count after Lot 2. See [qualification status](README.md) for the accepted later campaign.

The specification, source/schema/test audit and evidence-linkage work for Lot 1 are complete. The full Data Backtest-Ready certification is not granted.

- Production commit: `404b79c37d588e0f3a23825a51cdb5bed71e968b`.
- Audited pre-closure candidate: `239560082566c98702422f2e5256cfd0b48bacab` in PR #32.
- Canonical specification: `tests/Certification/AlgoTrader.Tests.DataCertification/Catalog/certification-requirements.json`.
- 124 explicit acceptance requirements across the original 14 campaigns.
- 70 verified offline; 8 partial; 12 without bound per-method execution; 34 qualifying-evidence gaps.
- 54 owned follow-up actions, including 32 P0 release blockers.

Read `LOT1_CLOSURE.md` for completion criteria and decisions, `SOURCE_SCHEMA_AUDIT.md` for the audit, `LOT1_TRACEABILITY.csv` for the full matrix and `LOT1_GAPS.json` for follow-up work. Historical first-increment execution evidence remains in `LOT1_EXECUTION.md`; it is not the latest scope statement.

The original generic 124-row inventory is retained in Git history. Version 1 here defines explicit Given/When/Then criteria while preserving the earlier IDs, campaigns and priorities. No percentage of financial readiness is inferred from the test count or offline-verification count.

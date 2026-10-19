# Lot 1 closure — Data Backtest-Ready certification foundation

> Later qualification: [current Lot 1/Lot 2 status](README.md) records the accepted scoped Lot 2 certificate. The counts and follow-ups here remain the Lot 1 closure baseline; no global certificate or later-lot completion is implied.

**Decision: Lot 1 specification/audit/evidence baseline completed. Full Data Backtest-Ready release remains NotReady.**

Lot 1 establishes what must be qualified, what the code already implements, what the tests actually prove, and which follow-up work remains. It does not silently include or claim completion of the subsequent financial-reference, operational, API and reproducibility qualification campaigns.

## Completion criteria

| Lot 1 deliverable | Observed result |
| --- | --- |
| Explicit requirement specification | 124/124 requirements have unique titles, Given/When/Then oracles, priority and scope; original IDs/campaign ranges/priorities preserved |
| Source and schema audit | 43 production projects, 608 C# files, full reference graph; 26 explicit migration calls inventoried; production blobs match the pinned baseline |
| Actual schema baseline | Four isolated specialist databases inspected after repeated production initialization; identical DDL/checksum ledgers, integrity ok and no FK violations |
| Requirement/test/proof matrix | Every row assessed; exact existing file/method candidates and SHA256-checked passing XML cases linked where supported |
| Follow-up register | All 54 unresolved requirements have a role owner, priority, next action, follow-up campaign and explicit closure criterion |
| Baseline consistency enforcement | Canonical JSON, CSV exports and NUnit evidence validated locally and in CI; missing/stale/falsely passing evidence is rejected |
| Consolidated decision | Offline scope is distinguished from independent financial truth; 32 P0 release follow-ups prevent certification |

## Assessment

| Assessment | Requirements | Meaning |
| --- | ---: | --- |
| VerifiedOffline | 70 | The stated synthetic/offline contract has direct retained passing case evidence |
| Partial | 8 | Bound evidence covers only part of the stated requirement |
| NotRun | 12 | Candidate tests/source exist, but no requirement-specific per-case execution file is bound |
| Gap | 34 | A complete qualifying oracle/test/evidence set is missing |
| Total | 124 | This is an assessment inventory, not a score of financial readiness |

The previous generic inventory had repeated campaign labels, not 124 detailed scenarios. This closure authors specification version 1 from that inventory. The 70 offline verifications are not retrospectively asserted to satisfy an unseen earlier detailed plan. A green complete-project CI run is recorded separately and does not turn every mapped candidate into a requirement-level verification.

## Executed validation

- **72/72** tests in the current certification assembly passed with no failures or skips, including six catalogue/evidence tests and the actual specialist-schema test.
- **97/97 additional existing regression instances** passed in the closure audit: 77 source/provenance/catalog/provider cases, 17 dataset/history cases and 3 migration cases. Previous market/calendar and temporal regression evidence is retained separately.
- **19/19 Python infrastructure tests** passed. Eight negative catalogue checks failed against the initial no-validation stub; after implementation all nine catalogue checks passed. Other tests continue to reject missing coverage, uncovered changed source, and a test-only PR below the global threshold.
- The affected certification/runner dependency graph compiled in Release with warnings as errors. Local execution used the documented NUnitLite workaround; production code and assertions were not bypassed or substituted.
- The **pre-closure** head `239560082566c98702422f2e5256cfd0b48bacab` passed GitHub CI with **925 tracked NUnit tests**, **30 additional architecture tests**, and **12143/13273 production lines covered (91.5%)**. Its Release/Debug builds, normal NUnit adapter execution, startup checks and four specialized workflows were green. The closure commit has its own Actions results; the earlier result is not asserted as proof that a later commit already passed.

## Deliverables and reproduction

- `tests/Certification/AlgoTrader.Tests.DataCertification/Catalog/certification-requirements.json`: authoritative specifications, assessment and hashes.
- `LOT1_TRACEABILITY.csv`: full reviewable Given/When/Then/source/test/proof/next-action matrix.
- `LOT1_TRACEABILITY.md`: compact campaign and requirement overview.
- `LOT1_GAPS.json`: detailed owned follow-up register.
- `SOURCE_SCHEMA_AUDIT.md`: audit conclusions and source/schema limitations.
- `evidence/closure/`: XML executions, actual schema DDL, source inventory, CI metadata, red/green checks and summary manifest.

From the repository root:

```bash
python3 -m unittest discover -s scripts/tests -v
python3 scripts/verify-data-certification.py
dotnet build AlgoTrader.sln --configuration Release --warnaserror
dotnet test tests/Certification/AlgoTrader.Tests.DataCertification/AlgoTrader.Tests.DataCertification.csproj --configuration Release --no-build --collect:"XPlat Code Coverage"
```

The traceability command validates actual source/test file hashes, declared NUnit methods, proof bytes, case counts and passing outcomes before regenerating the matrix and register. Updating an implementation invalidates its bound baseline hash; refreshed evidence must be reviewed rather than preserving an old passing label automatically.

## Subsequent work and release limits

The 54 open entries are defined follow-up work, not a promise that the data module is ready. Prioritize the 32 P0 entries by financial consequence: independent corporate-action vintages and return truth, historical delistings/universes, exchange calendar/release timing proof, cross-domain strict cutoff qualification, deterministic extraction replay and portable complete research datasets. Existing implementations such as raw provenance, verified manifests and frozen training datasets should be qualified and extended where needed, not rebuilt on the assumption that they do not exist.

Operational backup/RPO/RTO, secret/network/retention acceptance, HTTP contract campaigns and BR-LOCAL-01 performance measurements follow their explicit register entries. The performance profile contains proposed engineering budgets, not measured results or an inherited contractual SLA. No prediction quality, strategy profitability or executable trading performance is certified by Lot 1.

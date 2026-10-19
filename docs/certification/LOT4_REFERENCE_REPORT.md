# Lot 4 operational reference qualification

## Scope and decision

This campaign inherits the accepted `Lot2-HistoricalReconstruction-FixedBasket-CurrentVintage-v1` contract unchanged. `CertifiedForDeclaredReferenceScope` has been issued and was reissued against combined executable source `d4e4d192de7d6fb2b79bf4a048d8a5b5040dfafd`: 32 original requirements accounted for and 33 mandatory operational methods passed. `GlobalLot4Certified=false` and `FullGlobalReleaseEligible=false` remain explicit. The earlier global `LOT4_REPORT.md` remains a historical assessment and is not rewritten as a global pass.

The 32 original requirement IDs remain in `LOT4_REFERENCE_CERTIFICATION.json`. DBR-063 inherits only the exact accepted vendor EOD price/product adjudication; DBR-114 inherits only the actual Windows WAL reference deployment inventory and recovery proof. Other requirements require fresh executed tests. DBR-111 arbitrary document fetching is outside the accepted retained-market-capture workflow. Broader DNS/egress and unexercised credential paths remain unqualified.

The operational stress profile uses a local single-machine filesystem. Physical SSD equivalence is not part of the inherited Lot 2 storage contract. The 20-asset/30-year and retained-document stress inputs are synthetic capacity tests; they do not extend financial qualification beyond the accepted ten-instrument corpus or establish real nonmarket coverage.

The inherited original Windows certificate is retained byte-for-byte at `evidence/lot4/inherited/certificate.json`, SHA-256 `7d6bdd9fa18903a8415444ac6a7ece41475535935420acac1ca14620e5e93b55`. It was extracted from accepted workflow artifact `12176033597`, whose complete downloaded ZIP matched the already accepted SHA-256 `0f4e4f7b77ed18559c203aa3972bfae589c9d7634eb4b4fe677bb345c658e7e0`. Its exact scope and exclusions remain unchanged. The issuance gate rejects any replaced or rewritten inherited receipt.

## Iterative BA and development review

The merged Lot 2 closes the former financial-reference and actual-reference recovery dependencies for the declared scope. It does not automatically validate newly integrated source. Master integration retains the Lot 4 market/API/error-boundary repairs and all their non-regression tests. Historical Lot 1 source fingerprints stay historical; current source must be bound separately rather than relabelling earlier executions.

The executable scope gate was developed with failing checks followed by six passing adversarial tests. It rejects stale source fingerprints, missing executed methods, failed/skipped tests, either production C# coverage ratio below 80%, non-finite ratios, an unrelated/Linux-only or replaced inherited certificate, unknown exclusions and unsupported global certification. The original Windows artifact and certificate bytes were independently checked. The later combined campaign passes 202 Python tests and reissues the operational certificate using fresh current-source TRX and coverage receipts; see the [combined evidence](README.md#current-combined-qualification-evidence).

The first current-source Windows campaign exposed an actual resource-lifetime defect: SQLite connection context managers committed transactions but left database handles open, preventing Windows cleanup. A tracked-connection regression reproduced this on Linux before the fix. Every production backup/restore connection now uses explicit closing; fixture seed/read connections do so as well. The regression and subsequent Windows campaigns pass without weakened assertions, including the [combined push Windows run](https://github.com/dali1919/AlgoTrader/actions/runs/39312794972) and [pull-request Windows run](https://github.com/dali1919/AlgoTrader/actions/runs/39312804073).

The [combined push CI](https://github.com/dali1919/AlgoTrader/actions/runs/39312795147) and [pull-request CI](https://github.com/dali1919/AlgoTrader/actions/runs/39312804044) both reissue the operational certificate with 91.8% global and 100% changed-source C# coverage. The [Lot 5 dossier](LOT5_RESEARCH_DATA.md) embeds the verified operational decision and preserves its source and inherited scope; the run's `recovery-drill-evidence` artifact retains the standalone operational certificate and original TRX/coverage files.

## Reproduction and retained receipts

Before running the complete current-source campaign, capture the tested source:

```sh
python3 scripts/qualify-lot4-reference.py --capture-source TestResults/Lot4/tested-source.sha256
```

Execute the full existing CI build/test commands, retaining every TRX and Cobertura report. Retain the successful output of `scripts/verify-test-results.py` as `TestResults/Lot4/coverage.log`; the existing two 80% global and changed-source gates remain blocking. Then supply the actual accepted Windows Lot 2 certificate JSON downloaded from workflow artifact `12176033597`:

```sh
python3 scripts/qualify-lot4-reference.py --tested-source TestResults/Lot4/tested-source.sha256 --coverage-log TestResults/Lot4/coverage.log --lot2-certificate /path/to/accepted-windows-certificate.json --output TestResults/Lot4/certificate.json
```

The decision requires an unchanged tested source, exact original requirement inventory and executed scenario identities. It grants `CertifiedForDeclaredReferenceScope` only; `GlobalLot4Certified` and `FullGlobalReleaseEligible` remain false. A pending campaign or green fixtures alone do not issue the certificate.

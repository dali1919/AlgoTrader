# Lot 4 operational reference qualification

## Scope and decision

This campaign inherits the accepted `Lot2-HistoricalReconstruction-FixedBasket-CurrentVintage-v1` contract unchanged. The new operational certificate is **pending executed current-source receipts**. The earlier global `LOT4_REPORT.md` remains a historical assessment and is not rewritten as a global pass.

The 32 original requirement IDs remain in `LOT4_REFERENCE_CERTIFICATION.json`. DBR-063 inherits only the exact accepted vendor EOD price/product adjudication; DBR-114 inherits only the actual Windows WAL reference deployment inventory and recovery proof. Other requirements require fresh executed tests. DBR-111 arbitrary document fetching is outside the accepted retained-market-capture workflow. Broader DNS/egress and unexercised credential paths remain unqualified.

The operational stress profile uses a local single-machine filesystem. Physical SSD equivalence is not part of the inherited Lot 2 storage contract. The 20-asset/30-year and retained-document stress inputs are synthetic capacity tests; they do not extend financial qualification beyond the accepted ten-instrument corpus or establish real nonmarket coverage.

## Iterative BA and development review

The merged Lot 2 closes the former financial-reference and actual-reference recovery dependencies for the declared scope. It does not automatically validate newly integrated source. Master integration retains the Lot 4 market/API/error-boundary repairs and all their non-regression tests. Historical Lot 1 source fingerprints stay historical; current source must be bound separately rather than relabelling earlier executions.

The executable scope gate was developed with failing checks followed by five passing adversarial tests. It rejects stale source fingerprints, missing executed methods, failed/skipped tests, either production C# coverage ratio below 80%, non-finite ratios, an unrelated/Linux-only inherited certificate, unknown exclusions and unsupported global certification. The five existing real-SQLite retention/recovery tests also passed locally. Complete .NET execution and the inherited artifact verification are still required before issuance.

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

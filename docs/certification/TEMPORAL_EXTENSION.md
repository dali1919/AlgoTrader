> Historical increment record. The completed specification/audit baseline and current disposition are in LOT1_CLOSURE.md and LOT1_TRACEABILITY.csv.

# Data certification — macro and document temporal extension

This increment extends Lot 1 without changing production behavior. It adds 17 explicit acceptance scenarios (32 NUnit instances) for the macro-source store and live document snapshots. `Catalog/temporal-executable-cases.csv` maps the LC cases to DBR campaigns D/E/F; passing these cases does not certify those whole campaigns.

## Macro acceptance

The production `SqliteMacroSourceStore` runs against a unique SQLite file and a fixed injected `TimeProvider`. Observation date, provider publication and first local capture are separate fixtures. The cases exercise:

- Publication and capture cutoff boundaries before/at/after the exact UTC tick.
- Strict observed-as-of exclusion before local capture, while reconstruction may admit an already published vintage.
- Later release revisions and same-release corrections preserving earlier observed values.
- Exact replay and equivalent-offset replay preserving the first recorded version and capture time.
- Series isolation; invalid chronology and non-finite values rejected without persisted evidence.
- Checksum mismatch rejection after deliberate payload corruption.

The store exposes retained eligible versions, not a certified macro-revision selection policy. No FRED/ALFRED timestamp, release calendar, response payload or live integration is independently qualified here. `ALFRED-vintage` is a synthetic provenance label in these fixtures.

## Document acceptance

The production `ResearchArchive` initializes and reads real isolated SQLite files. Snapshot fixtures use `live-collection`, requiring availability to equal collection time. The cases exercise:

- Publication does not make a later live collection visible earlier; capture bounds are inclusive to one tick.
- Corrections use new version identities and preserve the old text at earlier cutoffs.
- Exact replay retains one row; conflicting text, publisher or publication metadata cannot overwrite an identity.
- Invalid chronology, backdated live availability and unsupported provenance are rejected.
- Equivalent timezone offsets identify the same cutoff instant.
- GDELT metadata-only events are excluded from text evidence and counted as excluded.
- Snapshot-text tampering is rejected before returning research evidence.

These are snapshot storage/reading guarantees. They do not certify raw capture/extraction lineage, archival provider availability, extraction quality, or end-to-end document ingestion.

## Observed validation

- Certification runner/project dependency build: Release, warnings as errors, successful.
- NUnitLite 3.14.0: **68/68 certification tests passed**, including the previous 36; no skips or failures.
- **22/22 additional existing temporal regression tests passed** from `MacroRevisionRecoveryAcceptanceTests`, `ResearchDocumentTemporalIntegrityTests` and `DocumentVersionProvenanceWorkflowTests`.
- Python coverage infrastructure: **10/10 tests passed**, including rejection below the global 80% threshold even for test-only PRs.
- XML, JSON and case traceability: `evidence/temporal-extension/`.
- Fixture hashes and UTC dates: `temporal-fixture-manifest.json`.

The first commit's CI check and the updated branch head must be evaluated separately. Local tests used the previously documented NUnitLite workaround; the GitHub workflow executes the normal NUnit adapter, discovery check and unchanged 80% coverage thresholds.

## Next qualification work

Give each of the 124 generic DBR inventory rows an independently reviewable acceptance specification; bind them to LC tests only where the actual oracle matches. Next prioritize immutable raw document/extraction provenance and cross-source frozen research datasets, then historical instrument universe membership, corporate-action vintages and independent calendar/provider truth. Continue to distinguish strict observed knowledge from historical reconstruction.

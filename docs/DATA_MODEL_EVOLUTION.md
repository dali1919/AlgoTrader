# Data model evolution

## Delivery rules

Every behavior change follows a verified red/green/refactor cycle. Global production C# line coverage and changed-source coverage must both remain at least 80%; existing CI denominators and assembly completeness checks remain unchanged. Integration tests use isolated SQLite files and mocked network services.

## Ordered increments

1. Protect point-in-time document evidence: immutable version provenance, conservative legacy availability, exact UTC boundaries, incomplete extraction exclusion, and consistent archive/research reads.
2. Introduce stable instrument identity, dated provider mappings, explicit research proxies, and historical universe membership.
3. Preserve provider price revisions and adjustment conventions; establish a canonical series and replace the independently written close-only copy with a rebuildable projection.
4. Store versioned exchange sessions, suspensions and expected availability to detect holes common to all peer series.
5. Separate feature observations from outcome labels, version feature schemas, and support multiple instruments, horizons and definitions per event.
6. Add evidence-to-event validation lineage and explicit model/dataset/code/configuration provenance.
7. Add cross-provider ingestion runs, item results, quality issues and quarantine with restartable workflows.
8. Complete macro series metadata and deterministic source/revision selection.
9. Strengthen relational constraints within each storage boundary and add explicit links across independently stored contexts.
10. Extend numbered migrations, upgrade fixtures and migration integrity checks across all stores.

Each increment requires its own failing regression tests, compatible migration strategy and measured CI results before it is considered complete.

## Document availability policy

A publication date is not proof that today's retrieved content existed at that date. Unproven Fed versions become usable at their capture time, bounded below by publication. Proven immutable archive captures and explicitly supplied provider timestamps keep their defensible availability. Collection time and public availability are different facts.

Legacy rows are retained. Their capture timestamps provide conservative availability; malformed or absent timestamps must never be guessed. Incomplete extractions do not become research evidence. Versions remain identifiable in stored inputs and input hashes so walk-forward folds can filter availability independently.

This first increment does not claim to complete the remaining instrument, market, training and ingestion migrations.

## Delivered catalog, calendar and price foundations

- Domain records distinguish stable instrument identity, research assets, explicit proxy bindings, dated provider mappings and universe membership. Effective periods use inclusive starts and exclusive ends. Ambiguous overlaps, reused provider symbols, missing references, invalid currencies/time zones and unjustified proxies are rejected.
- Immutable catalog snapshots have deterministic configuration IDs and are retained in SQLite with relational projections and foreign keys. The default ETF observations are explicitly modeled as approximations; exact index tracking is not asserted. Legacy configurations remain supported with an explicitly unverified identity.
- Historical requests are partitioned when aliases, bindings or membership change. New imported observations retain stable instrument ID, actual requested provider symbol and catalog version in the revision journal.
- Research inputs and input hashes include the catalog and the immutable reference calendars used. Changing the catalog changes the input hash without overwriting prior reports.
- `POST /api/calendars/snapshots` accepts a complete declared calendar: every date must be represented as a session or a closure with a reason. Sessions include UTC opening/closing times, including half days, and must belong to the declared local date. `GET /api/calendars/{calendarId}?from=YYYY-MM-DD&to=YYYY-MM-DD` returns a covering version. Same-day sessions are supported; overnight session calendars require a subsequent extension.
- Two peer series with the same missing date no longer establish a verified reference calendar. Strict stored research requires a separately supplied covering calendar. The explicit `AllowIncompleteCoverage` option remains available for exploration. No exchange holiday calendar is synthesized or claimed as authoritative from observed prices.
- Price corrections, provider disagreements and reversions are appended to `market_bar_revisions` with capture ticks and checksums. Identical consecutive observations are not duplicated. The journal and canonical OHLCV writes share a transaction; conflicting same-key batches and nonfinite OHLCV are rejected before data writes. Explicit market purge clears the journal with the canonical projection.
- New schema components use transactional migrations with component/version/checksum records. Replays are idempotent; changing an applied script is rejected; failed scripts roll back their schema and ledger changes.

## Compatibility and remaining work

Existing `Instruments`, `MarketBars` and close-only historical tables retain their existing keys. Existing data is not silently reidentified, and historical capture timestamps are not invented. The revision journal records new writes; it does not reconstruct unavailable old provider revisions. Adjustment metadata defaults to `Unspecified`, and the canonical writer remains daily-only.

The legacy close-only copy is still separately written; replacing it with a rebuildable projection remains outstanding. A capture timestamp is not proof that a historical adjusted price was available at its bar date. Strict vintage-based price selection and explicit reconstruction/replay policies still need the next validation increment.

Legacy training-row migration, automated feature extraction and numerical outcome provenance, cross-provider ingestion/quarantine, macro-series metadata, remaining storage ports and comprehensive legacy migrations remain outstanding. Versioned datasets and documentary validation lineage are described below.

## Versioned training datasets

`POST /api/ai/datasets` registers an immutable dataset version; `GET /api/ai/datasets/{id}` reloads it. Each version names one instrument in an existing catalog version, one ordered feature schema and one outcome definition with a horizon measured in calendar days. Multiple versions can describe the same event for different instruments, horizons or definitions without overwriting each other. Reusing a dataset, schema or definition ID with different content is rejected; exact replay is idempotent. A correction requires a new version ID.

Feature observations and labels have separate relational tables keyed by dataset, event and observation timestamp. Unlabeled observations are permitted. Features must be available by their observation time; labels cannot mature before their horizon ends or claim availability before their outcome is known. Finite values, feature dimensions, unique keys and label-to-observation references are checked before writing. Catalog foreign keys and one transaction protect the snapshot, definitions and relational projections. Stored payloads are checksummed. Updates, deletes and appends beyond completed relational projections are rejected.

`POST /api/ai/models/train` accepts an optional `DatasetVersionId`. When supplied, training reads only this immutable dataset and never falls back to legacy rows. Both label maturity and label availability must be at or before the UTC cutoff. Temporal embargo uses the label availability timestamp. Models retain the exact dataset ID/hash, ordered schema ID, outcome definition, instrument, catalog and horizon; the training hash incorporates the snapshot hash. For these models, prediction requests must supply the matching `FeatureSchemaId`, including when two schemas have the same number of values.

Legacy `ai_training_rows` and requests without a dataset ID remain compatible and explicitly unversioned. No schema, instrument, horizon or historical availability is inferred from these anonymous arrays. Existing rows are not auto-migrated. Availability timestamps in submitted datasets are caller-declared evidence, not a claim that present-day collection proves historical availability. Features and labels are externally supplied; automated extraction/label construction, raw evidence linkage, code/configuration manifests and vintage-based price selection remain separate work.

## Frozen event evidence and strict training lineage

`POST /api/ai/event-validations` registers an immutable reviewed event classification. The server resolves the exact documentary version, verifies its stored and requested SHA-256 hashes and the verbatim excerpt, and freezes the excerpt, source URL, hash, publication time and availability. Only hashed research snapshots or complete historical text versions are eligible; GDELT metadata and unversioned legacy text are not promoted into documentary validation. The declared review cannot precede source availability or be in the future. The recording timestamp is assigned by the server; it cannot be backdated by the request. Exact request replay returns the original version, including its recording time, even if the source later changes. A revised assessment requires a new validation ID.

A dataset may provide `EvidenceLinks` to opt into strict lineage. Every feature observation then needs documentary evidence available by the feature's availability timestamp. Every outcome label needs a registered validation matching its event, category and outcome, recorded by the label's availability timestamp. The store verifies that embedded validation content matches the immutable registered version. Relational foreign keys retain links to observations, validations and cited documentary versions. Dataset hashes include the frozen validations; model manifests retain the distinct validation IDs.

No existing dataset is silently treated as validated. Omitting links retains explicitly unverified compatibility; old payloads omit the new null field to preserve their original hashes and idempotent replay. Documentary links support auditing of supplied features but do not demonstrate that a numerical feature was computed from its cited excerpt. Reviewer attribution and classification are submitted assertions, not an authenticated signature or automated verification of factual truth. Feature extraction lineage, formal review authorization, code/configuration manifests and reconstruction policies remain separate work. A validation recorded today cannot make a label retrospectively available in an earlier walk-forward training fold.

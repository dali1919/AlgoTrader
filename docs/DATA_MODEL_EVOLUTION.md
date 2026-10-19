# Data model evolution

> Qualification update (19 October 2026): [Lot 1/Lot 2 status](certification/README.md) records the later accepted fixed-basket price/return and Windows WAL reference-recovery campaign. Earlier local-run limitations and open recovery statements below describe their original execution. They do not negate that scoped certificate. The earlier corruption root cause remains unresolved; originals and global qualification limits are preserved.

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

Legacy training-row migration, automated feature extraction and numerical outcome provenance, market/macro ingestion journals, macro-series metadata, remaining storage ports and comprehensive legacy migrations remain outstanding. Versioned datasets and documentary validation lineage are described below; documentary ingestion now has its own additive journal.

## Versioned training datasets

`POST /api/ai/datasets` registers an immutable dataset version; `GET /api/ai/datasets/{id}` reloads it. Each version names one instrument in an existing catalog version, one ordered feature schema and one outcome definition with a horizon measured in calendar days. Multiple versions can describe the same event for different instruments, horizons or definitions without overwriting each other. Reusing a dataset, schema or definition ID with different content is rejected; exact replay is idempotent. A correction requires a new version ID.

Feature observations and labels have separate relational tables keyed by dataset, event and observation timestamp. Unlabeled observations are permitted. Features must be available by their observation time; labels cannot mature before their horizon ends or claim availability before their outcome is known. Finite values, feature dimensions, unique keys and label-to-observation references are checked before writing. Catalog foreign keys and one transaction protect the snapshot, definitions and relational projections. Stored payloads are checksummed. Updates, deletes and appends beyond completed relational projections are rejected.

`POST /api/ai/models/train` accepts an optional `DatasetVersionId`. When supplied, training reads only this immutable dataset and never falls back to legacy rows. Both label maturity and label availability must be at or before the UTC cutoff. Temporal embargo uses the label availability timestamp. Models retain the exact dataset ID/hash, ordered schema ID, outcome definition, instrument, catalog and horizon; the training hash incorporates the snapshot hash. For these models, prediction requests must supply the matching `FeatureSchemaId`, including when two schemas have the same number of values.

Legacy `ai_training_rows` and requests without a dataset ID remain compatible and explicitly unversioned. No schema, instrument, horizon or historical availability is inferred from these anonymous arrays. Existing rows are not auto-migrated. Availability timestamps in submitted datasets are caller-declared evidence, not a claim that present-day collection proves historical availability. Features and labels are externally supplied; automated extraction/label construction, raw evidence linkage, code/configuration manifests and vintage-based price selection remain separate work.

## Frozen event evidence and strict training lineage

`POST /api/ai/event-validations` registers an immutable reviewed event classification. The server resolves the exact documentary version, verifies its stored and requested SHA-256 hashes and the verbatim excerpt, and freezes the excerpt, source URL, hash, publication time and availability. Only hashed research snapshots or complete historical text versions are eligible; GDELT metadata and unversioned legacy text are not promoted into documentary validation. The declared review cannot precede source availability or be in the future. The recording timestamp is assigned by the server; it cannot be backdated by the request. Exact request replay returns the original version, including its recording time, even if the source later changes. A revised assessment requires a new validation ID.

A dataset may provide `EvidenceLinks` to opt into strict lineage. Every feature observation then needs documentary evidence available by the feature's availability timestamp. Every outcome label needs a registered validation matching its event, category and outcome, recorded by the label's availability timestamp. The store verifies that embedded validation content matches the immutable registered version. Relational foreign keys retain links to observations, validations and cited documentary versions. Dataset hashes include the frozen validations; model manifests retain the distinct validation IDs.

No existing dataset is silently treated as validated. Omitting links retains explicitly unverified compatibility; old payloads omit the new null field to preserve their original hashes and idempotent replay. Documentary links support auditing of supplied features but do not demonstrate that a numerical feature was computed from its cited excerpt. Reviewer attribution and classification are submitted assertions, not an authenticated signature or automated verification of factual truth. Feature extraction lineage, formal review authorization, code/configuration manifests and reconstruction policies remain separate work. A validation recorded today cannot make a label retrospectively available in an earlier walk-forward training fold.

## Additive documentary provenance and Fed capture journals

The provenance migration adds tables without dropping, altering or rewriting the historical version store. Existing IDs and payloads remain intact. `legacy_document_version_provenance` freezes currently observed metadata and marks it `migration-observed`; its availability is bounded by the actual observation time, capture and declared publication. Missing or invalid provenance stays unusable for strict historical reads. No old response bytes, extraction attempts or provider publication facts are fabricated.

New Fed extraction states are stored in `document_extraction_versions`, with their own publication, source, publisher, availability, extraction status/version, document type and publication basis. Complete/partial transitions and publication changes create different versions even when the text hash is identical. A→B→A preserves all three states; consecutive identical states reuse the current version. Research IDs distinguish new `:extraction:` versions from retained legacy `:version:` IDs. Reads use frozen version metadata rather than the mutable current-document projection.

`document_raw_blobs` deduplicates bounded exact response bytes by SHA-256. `document_fetch_captures` preserves each fetch separately, including HTTP/media/cache metadata, recording time and whether the received bytes represent a complete response. PDF parsing failures retain their bytes; truncated/206 responses stay partial; 304 responses do not invent a body. Custom text-only fetchers are marked as lacking raw bytes. Fed RSS, archive indexes, articles and attachments are tracked; versions link to the capture that supplied their publication input and identify dates reported by feeds, extracted from content or inferred from archives/URLs.

`document_extraction_attempts` records a durable start; `document_attempt_results` records its immutable outcome and optional output version. Version/current-projection/result writes share a transaction. Captures are retained independently when extraction/persistence fails. Interrupted attempts without a result remain visible for diagnosis; automatic recovery is not enabled. Cached text reprocessing has explicit provenance and a preceding new extraction-version link when available; absent legacy raw inputs remain absent.

Fed, Common Crawl and GDELT documentary adapters now retain bounded raw inputs and ingestion outcomes. Automated recovery, authenticated publication evidence, strict historical reconstruction policies and strict price vintage selection remain outstanding. A migrated metadata snapshot is not proof of the original publication metadata at the old capture time.

## Documentary ingestion, quarantine and explicit replay

The additive `document-ingestion` component links immutable runs, input items, fetch captures, item outcomes and accepted document/version outputs. Runs preserve provider, operation, settings and recording times. A run without a finish record is unfinished, not silently successful. Items without an outcome remain pending across restarts. Completed runs reject new items; incomplete runs cannot be marked complete. Quarantine is an immutable outcome with a reason, not deletion of the original input. Reprocessing creates another run/item with a foreign-key link to the original item.

Fed RSS and archive backfills expose `RunId` in their reports. RSS, index, article and attachment extraction attempts belong to the run. Failed, partial and landing-page extractions retain their versions and capture links but are not accepted research outputs. Publication metadata remains version-local. Existing data, IDs, component checksums and legacy payloads are not rewritten by the new migrations, and unavailable legacy captures are never invented.

GDELT archives are captured before ZIP/row parsing; valid metadata rows have transactional projection/output/outcome checkpoints, while invalid rows retain their ordinal, raw line and containing capture with a quarantine reason. GDELT remains event metadata, not full article text. `DATEADDED` is bounded at the end of its UTC day; the event date is not substituted for a publication date. Conflicting pre-existing IDs are quarantined rather than silently linked to different content. Hitting `MaxRowsPerDay` creates a `capped` outcome; it does not pretend the archive was exhaustively imported.

Common Crawl retains the collection catalog, CDX index responses and the exact compressed WARC range used for extraction. Invalid index descriptors/rows, unsafe paths, incorrect ranges, corrupt gzip and insufficient text have explicit outcomes. WARC extraction versions freeze the source URL, publisher, text and extractor independently of the legacy projection. Blob deduplication never collapses distinct fetches. Historical archive reconstruction is labeled `archive-capture-reconstruction` / `archive-capture-not-publication`: an index capture timestamp is not authenticated publication evidence, nor proof that the current extractor/output existed at that time. A valid WARC range can be HTTP 206 and still be a complete *requested range*, unlike an unexpected partial page response.

Transport/storage bounds remain explicit: document blobs are limited to 20 MB, WARC ranges to 8 MB and expanded WARC to 12 MB. GDELT's compressed ingestion bound is now 20 MB rather than the older 35 MB; larger responses are rejected with incomplete-body provenance, not silently truncated into accepted input. Large-scale streaming/object storage and configurable retention are future extensions.

Operational endpoints:

- `GET /api/document-ingestion/runs?limit=20`
- `GET /api/document-ingestion/runs/{id}`
- `GET /api/document-ingestion/runs/{id}/items?issuesOnly=true&limit=100&offset=0`
- `GET /api/document-ingestion/items/{id}/raw` returns checksummed stored bytes, including diagnostic partial inputs when present.
- `POST /api/document-ingestion/replay` accepts `ItemId`, `ReplayKey`, `MaxRows` and `MaxTextCharacters`.

Offline replay supports GDELT archives, Common Crawl CDX indexes and WARC ranges. A row-level quarantine resolves to its containing archive/index. The original capture and outcome are retained; a repeated successful replay key returns the same finished run, and using the key with different inputs is rejected. Interrupted replay keys require a new explicit key. Missing, partial or unsuccessful transport inputs require a fresh capture. Unsupported collection-discovery and standalone Fed inputs are rejected rather than guessed: use the existing lookup/sync/backfill operations to rediscover/refetch those contexts. No automatic retries, scheduler or in-place quarantine edits are introduced.

Acceptance checks use isolated SQLite databases and mocked external HTTP: legacy preservation, immutable/FK boundaries, pending-run restart, capped replay, invalid payloads, conflicting identities, output-write rollback and offline recovery. Production databases are not migrated or deployed by CI. SEC/DILA corporate-financial feeders remain a separate planned increment.

Before attributing a WARC body to an indexed document, extraction requires one `WARC-Target-URI` and one `WARC-Date`, matching the selected URL and UTC capture second. Missing or conflicting identity headers are quarantined with the compressed bytes retained; matching headers are not an authenticated publication signature. An interrupted captured input can be explicitly replayed offline after restart while its original pending state remains unchanged for audit.

CDX queries use canonical index keys, so returned capture URLs need not have the same spelling as the lookup URL. The actual indexed URL is preserved and later checked against the WARC, rather than substituted with the search input. See the [official Common Crawl CDXJ examples](https://www.commoncrawl.org/cdxj-index).


## GDELT daily archive format and recovery

The `/events/YYYYMMDD.export.CSV.zip` Daily Updates endpoint uses the 58-column GDELT 1.0 layout. `DATEADDED` and `SOURCEURL` are zero-based columns 56 and 57. The daily parser rejects unsupported column counts instead of interpreting a GDELT 2.0 layout; event `SQLDATE` can precede `DATEADDED`, and date-only availability retains the conservative end-of-day bound. See the [official GDELT data format codebook](https://data.gdeltproject.org/documentation/GDELT-Data_Format_Codebook.pdf).

Extractor `gdelt-v1-journal-v2` corrects the previous 61-column mismatch. Captured ZIPs and original `InvalidGdeltRow` outcomes remain immutable. After updating the host, replay the original archive item (or its rejected row) with a new replay key to recover offline. Repeat the same key and parameters to retrieve the completed replay without duplicate documents or network access. Existing synthetic fixtures now use 58 fields; real rejected acceptance rows also cover URL/metadata positions, exact availability boundaries, malformed dates/URLs, unsupported field counts and recovery of the prior quarantined archive.

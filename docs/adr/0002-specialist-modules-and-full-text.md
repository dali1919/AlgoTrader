# Specialist modules and complete document content

## Decision

PR A introduces isolated Macro, Equity, News, Risk and Aggregation libraries with typed contracts. It does not implement their analytical methods or start training. The host rejects enabling a specialist until an implementation is available. One SQLite database remains the initial deployment; each module owns its eventual domain tables.

Reuse the existing instrument identities, prices/vintages, documentary captures, attempts and immutable extraction versions. Shared sources are read through ports. An analysis context freezes its scope, UTC cutoff, horizon/unit, temporal mode/policy, declared version references and algorithm/configuration identities. Declarative source references are not authenticated availability evidence; verified native-source manifests are a later PR B concern. Event evidence continues to resolve and validate actual registered documentary versions.

## Complete content

Retain legacy inline text and raw BLOBs. Add complete UTF-8/Gzip text payloads, immutable raw payloads above the historical 20 MB storage bound, and additive references. Do not edit the provenance version-one migration or rewrite legacy payloads/hashes. External text writes default to disabled and are enabled explicitly only after every existing consumer resolves their contents.

The full-content reader returns an exact immutable version, verifies decoded and stored hashes and lengths, and provides streaming UTF-8. It never substitutes a preview/current projection for a selected historical version. Materialized responses have an explicit byte limit and fail rather than truncate. Large streaming reads use a verified temporary file with bounded buffers; future physical chunk storage is conditional on measured need.

Canonical hash conventions of existing documents, including existing U+FEFF text, are preserved. Compression is storage only, not a normalization. Unsupported codec, incomplete transport, malformed UTF-8, corrupt checksum and resource-limit failures are visible. Scanned PDF/OCR and full WARC extraction profiles are PR B work; PR A does not declare legacy truncated content complete.

## Consumers and compatibility inventory

- `DocumentVersionWriter`: same-text semantic deduplication and reversions remain unchanged; add payload and current-version references transactionally.
- `ArchiveDocumentProjectionStore`, `FedRssDocumentSynchronizer`: do not duplicate external full text into the current projection; cached Fed reads must load the exact current extraction.
- `HistoricalDocumentAdapters.ReadDocumentsAsync`, `ResearchArchive.ReadWindowAsync`: select eligible version descriptors, then hydrate exact text with the common reader.
- `SqliteEventEvidenceStore`: verify the full resolved canonical hash and excerpt; metadata, partial and unavailable versions remain rejected.
- `SqliteDocumentProvenanceStore`, raw inspection and replay: preserve checksummed legacy captures and provide compatible complete raw-payload loading.
- AI filters, dataset/evidence workflows and training: receive hydrated `ResearchDocument` values or exact stored evidence manifests through their existing boundaries. No consumer performs database-codec decoding itself.

## Rollout

Apply transactional additive migrations, keep external writers disabled, verify round-trip/upgrade/temporal/evidence acceptance, then enable only a configured canary. Restart and all legacy suites must pass. An older binary lacking the external reader is not a supported rollback once external versions exist; stop new writes and use a reader-compatible release.

Both blocking 80% coverage gates and the production assembly denominator remain unchanged. No .NET version or external service dependency changes are required.

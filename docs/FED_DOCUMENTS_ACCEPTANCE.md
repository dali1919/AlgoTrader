# Fed documents: BA09 and BA10

## BA09: PDF qualification

Native text plus an embedded image no longer implies OCR automatically. The extractor recognizes only five reviewed decorative image identities from the six official 2026 FOMC minutes used in the acceptance run: the cover background and four seal variants. Identity includes the image content, dimensions, component depth, color-space type, decode settings and recursively fingerprinted masks. Recognition uses exact SHA-256 matches, not image size, apparent page text density or a generic logo heuristic. Unknown images and pages without native text continue to require OCR. Image fingerprinting is bounded in pixel count and mask depth; an unclassifiable image stays unresolved.

The policy identity includes its version and sorted allowlist, and participates in the PDF configuration hash. Changing it creates a different extraction policy. The Fed extractor is now `fed-rss-v6-reviewed-pdf`: when an existing document belongs to an older profile, conditional validators are omitted and a full body is required. A server returning 304 without that body cannot requalify the document. It produces a failed attempt and leaves the existing version unchanged. Existing immutable versions, text hashes and manifests are retained; corrected versions become available at their new observation time, not retroactively at original publication.

### Retained-source replay

All six raw PDF hashes were checked against the retained acceptance captures. Re-extraction processed **98/98 pages**, with zero failed pages and zero truncation. The previous 12 OCR-required page outcomes became zero; all six full-text SHA-256 hashes remained identical. The reviewed images contain the Fed seal or cover artwork, not monetary-policy body text. See [machine-readable replay evidence](evidence/fed-ba09-pdf-replay.json) for the source URLs, raw hashes, text hashes, byte counts and configuration identity. This was an offline replay of retained captures, not a fresh upstream fetch or a certification of arbitrary future Fed PDFs.

## BA10: discovering documents and versions

Use `GET /api/fed/documents` to discover Fed versions in the selected **Macro** store without knowing an internal document ID. It fixes `scope=macro` and `provider=fed-rss`.

Use `GET /api/archive/document-versions` for the federated version catalog. Supported filters:

| Parameter | Contract |
| --- | --- |
| `scope` | Optional `macro`, `news` or `equity`; omitted means all registered document scopes |
| `provider` | Optional exact provider, e.g. `fed-rss` |
| `sourceUrl` | Optional exact external document URL |
| `asOfUtc` | Availability cutoff; defaults to request time |
| `publishedFromUtc`, `publishedToUtc` | Inclusive publication bounds; supply explicit UTC timestamps |
| `status` | `complete`, `partial`, `landing_page_only` or `failed` |
| `includeHistory` | Defaults to false; true includes older eligible versions |
| `offset`, `limit` | Offset 0–10000; page size 1–200, default 50 |
| `cursor` | Opaque continuation from `nextCursor`; use offset zero and retain the same filters |

Invalid filters return HTTP 400. The response contains `documents`, `total`, `offset`, `limit`, `hasMore`, `nextCursor` and durable `qualityCounts`. Follow `nextCursor` to traverse catalogs beyond the offset bound. Continuation retains the original availability cutoff, including when `asOfUtc` is omitted on later requests; total and quality counts still describe the whole filtered catalog at that cutoff. Equal availability dates and colliding version IDs across scopes remain ordered without skipping entries. Every document exposes its `scope`, provider, source URL, document/version IDs, publication/capture/availability timestamps and their provenance bases, extraction status, policy, text hash and quality reasons. The catalog reads immutable extraction versions and does not load full document bodies. It does not include unversioned legacy projections or research snapshots.

Availability uses the maximum of publication time, stored first-availability time and recorded version capture time. With `includeHistory=false`, the latest available version is selected **before** applying quality filters: a newer partial revision cannot cause an older complete version to reappear as current. Pages are ordered by descending availability, then scope and exact version ID. The availability/publication bases distinguish live captures from archival reconstruction; catalog discovery is not proof of strict-observed research eligibility. Fed re-extraction is not backdated. Counts and rows share a local read transaction per owner; federation does not assert a distributed transaction across databases.

### Durable quality and exact reads

`qualityCounts` distinguishes landing pages from partial and failed extractions, including on unchanged documents and after restart. Per-version reasons include `LandingPageOnly`, `OcrRequired`, `FailedPages`, `Truncated`, `IncompleteSourceCapture`, `MissingCompletenessManifest` and `PartialExtraction`. `hasCompleteExtraction` reports classification from this retained metadata; full content/manifest reads and the research input verifier remain authoritative for integrity and research acceptance. An empty synchronization `errors` array does not erase these quality reservations.

Use the returned exact `versionId` and `scope` to read the retained source:

```text
GET /api/document-versions/{versionId}/text?scope=macro
GET /api/document-versions/{versionId}/manifest?scope=macro
```

Specifying scope selects that store directly, so colliding local version IDs in different modules cannot return a different owner's text. Omitting scope preserves the existing federated read behavior and conflict checks. All routes retain the existing API authentication requirements.

The existing `GET /api/archive/documents` remains the News research-document list for compatibility and now returns `X-Document-Scope: news`. Use the new Fed/federated catalog for discovery, quality inspection and history. No source data is copied between Macro, News and Equity.

## Acceptance checks

NUnit tests use real isolated SQLite stores and fake external HTTP. They cover known-decoration native extraction, unresolved mixed/empty pages, profile upgrades and unexpected 304, retained old partial versions, unchanged-version idempotence, source/date/quality filters, global pagination, selected Macro DI, matching version IDs across stores, exact scoped text/manifest reads and public page bounds. Red checks reproduced the logo/OCR false positive, missing discovery route, profile-upgrade bypass and selected-reader page-limit bypass before their fixes.

After merging, rerun `POST /api/fed/backfill?startYear=2026` for the tested cohort, then inspect `GET /api/fed/documents`. Older versions are requalified only by actual new extraction; startup does not bulk-promote stored partial PDFs.

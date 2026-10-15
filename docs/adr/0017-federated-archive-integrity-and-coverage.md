# ADR 0017: Federated archive integrity, sampling and coverage

## Problem

PR #22 review reproduced three defects: duplicate IDs with contradictory metadata were accepted according to reader order; merging monthly samples discarded month stratification; and coverage subtracted only visible duplicates, overcounting identities beyond a local page limit.

## Decisions

- Duplicate research documents must agree on URL, publication and availability instants, text, publisher, verification, kind, symbols and structured claims. Arrays compare by value. Timestamp offsets normalize to UTC; null arrays normalize to empty arrays.
- Global sampling ranks documents within each UTC month by availability and ordinal ID, then selects round-robin by rank and month. Results are returned chronologically. EmptyMonths describes the final selected documents, matching the standalone archive contract.
- IResearchArchive exposes an asynchronous complete-window identity enumeration and batched exact document reads. ArchiveDocumentIdentity contains only ID, availability, a canonical metadata/content fingerprint and a metadata-only flag. Alternate backends implement these provider-independent methods; no default truncated fallback is permitted.
- Federation enumerates all selected owners, checks identity conflicts before sampling, and counts unique eligible and excluded metadata IDs. Available and MetadataExcluded no longer derive from truncated per-owner totals. Nested federation uses the same contracts.
- Only the global sample is hydrated, in owner batches. SQLite binds exact IDs in bounded parameter batches and indexes retained hashes without decompressing unselected external text. Legacy unversioned text is hashed during streaming identity enumeration. Existing eligibility rules, version precedence and tick-accurate cutoffs are retained.
- Hydrated documents must match the selected fingerprint and every selected ID must still exist. Changed or missing content fails closed. Exact reads return retained requested IDs in request order and omit absent IDs.

## Verification and boundaries

TDD first reproduced seven metadata conflicts, lost February sampling with a two-document cap, inflated unique/excluded counts and an unobserved conflict beyond the first page. Real isolated SQLite tests cover both owner orders, identical copies, nested federation, inline/external text, exact cutoff ticks and UTC month boundaries, SQL-like ID values, cancellation, content materialization limits and changed/deleted storage between indexing and hydration. Legacy temporal fixtures compare local and federated reads.

No schema, migration, package, database path or HTTP shape changes. A complete identity index uses memory proportional to unique window IDs; full-text materialization remains limited to the requested sample and existing byte limits. There is no global database transaction across owners: concurrently appended identities may be observed in a later request. Coordinated cross-owner snapshots and measured memory limits remain separate work.

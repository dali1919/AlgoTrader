# Archive ingestion corrections

## Behavior

- Common Crawl lookup accepts historical HTTP and HTTPS target URLs. Only the target query changes: collection/index/range requests still go to the fixed HTTPS Common Crawl endpoints. Invalid URLs, credentials, loopback targets and index limits return HTTP 400 before starting a run.
- `commoncrawl-warc-v3` parses the HTML tree with HtmlAgilityPack 1.12.4, selects main/article/content, removes structural navigation, banners, sharing controls and hidden nodes, and preserves article headers. Cleanup does not blacklist words in prose. The existing generic HTML extractor and Fed pipeline remain unchanged.
- GDELT Daily Updates remain structured event metadata, not article content. `gdelt-v1-journal-v3` writes hashed complete extraction versions linked to the captured ZIP and attempt. Both research reads and archive reads retain `gdelt-metadata`; these versions cannot satisfy article evidence validation.
- Accepted archive writes update the current document projection's text, hash, type, extractor, status and actual retrieval time in the same transaction as the version/output. Conflicting GDELT identities are still quarantined. Each GDELT archive extraction attempt is completed once, rather than once per row.
- If a GDELT row transaction fails, its retained journal item is quarantined before the archive failure is reported. It cannot leave a hidden pending row that prevents run closure. Cancellation still preserves an unfinished attempt for explicit recovery.

## Historical dates and compatibility

`published_at` is non-null in the existing schema. For GDELT it retains the existing DATEADDED end-of-day proxy, with explicit `publication_basis=gdelt-dateadded-not-publication` and `availability_basis=gdelt-dateadded-end-of-day-reconstruction`. Neither DATEADDED nor the event date proves article publication. The proxy must not be consumed as an authenticated publication timestamp. Common Crawl remains `archive-capture-not-publication`. Strict observed-at-time reconstruction policy is still separate work.

GDELT primary document IDs remain unchanged in storage. Research and archive readers now expose their immutable `:extraction:<id>` version identities. Existing captures, outcomes and extraction versions are not rewritten or deleted. No schema migration or automatic data repair is required by this change.

## Explicit repair of stored inputs

After updating the host, replay a complete captured GDELT archive or WARC input through the existing `POST /api/document-ingestion/replay` endpoint with a **new** replay key. This appends corrected versions and updates the current projection without network access. The old run, its outcomes, raw capture and prior version hashes remain available. Replay is explicit; deploying the code does not repair a user's local database automatically.

For unchanged metadata, consecutive identical imports reuse the same extraction version. Repeating the same completed replay returns its original result; changing parameters under a reused key remains a conflict. Completed keys from v2 are not silently repurposed for v3.

## Validation

Regression coverage exercises historical HTTP lookup, invalid request HTTP 400, Fed-style and nested HTML chrome, article headers, BOM/whitespace and length boundaries, immutable offline WARC cleanup, GDELT metadata hashes/classification/evidence refusal, repeated imports and transactional output-failure rollback.

TDD red run on `835985793af10b2f07ed37fb113ebf1cdc8143df`: https://github.com/dali1919/AlgoTrader/actions/runs/38525032339. Both builds and existing suites pass; 11 new correction regressions fail, with 186 existing integration tests passing. Additional offline replay/hidden-node cases were committed separately before the implementation.

Additional red run on `602633764d695a1613969a1ef0686c36a6c7740b`: https://github.com/dali1919/AlgoTrader/actions/runs/38525484881. It exposes hidden-node/null input handling, immutable cleanup replay and the pre-existing pending-row failure on output rollback.

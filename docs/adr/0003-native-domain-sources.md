# Native domain sources and verified analysis inputs

Status: PR B, following ADR 0002. No specialist analysis worker is enabled by this change.

## Persistence and ownership

The existing industrial SQLite database remains the physical database. SEC text writes honor the existing `DocumentContent:EnableExternalTextWrites` and storage profile; payload writes remain disabled by default. Each domain has its own immutable source model and Application reader port:

| Consumer | Native source | Reader |
| --- | --- | --- |
| Macro | `macro_source_versions`, with release/vintage availability and first local observation | `IMacroVintageReader` |
| Equity | `equity_filing_versions`, `equity_fact_values`, SEC submissions and companyfacts captures, exact report text version | `ICorporateReportReader` |
| News | `news_event_versions`, shared article identities and immutable event/article/text links | `INewsEventReader`, `INewsArticleReader` |
| Risk | Existing immutable `market_bar_revisions`, instrument and catalog version | `IMarketObservationReader` |
| All specialists | Exact immutable extraction versions and full UTF-8 text, inline or compressed payload | `IDocumentContentReader`, `IDocumentManifestReader` |
| Analysis orchestration | `agent_input_manifests` bound to `analysis_workflows` | `IInputSnapshotStore` |

Legacy tables remain compatible projections. They are not a substitute for verified source versions. In particular, old macro rows have no trustworthy first-observation time; migration does not invent one. They become native inputs only when collected again. The existing feed writes the native macro version and its legacy projections in the same transaction. A conservative ALFRED eligibility embargo can be later than first observation; the source remains stored but hidden until its availability bound.

`HistoricalReconstruction` bounds inputs by their native availability date and explicitly allows later local collection. `StrictObservedAsOf` also bounds the first local observation. Fiscal periods, filing publication, archive capture and database recording are separate dates. A forecast using reconstructed data must retain that temporal mode in its snapshot and output.

## Complete text and gaps

PDF extraction processes every page within the configured resource profile (default 2,000 pages and 512 MiB decoded text). It preserves the extracted text and records every processed page's UTF-8 offsets, hash, outcome and method. It does not stop at 500 pages. An image or unverified empty page requires OCR proof, even when native text exists on that page. `IPdfPageOcr` is an optional provider capability: there is no OCR engine enabled by default. Without an engine, affected pages remain `ocr_required`, their available native text remains readable, and the version is partial. A provider must return complete page text and its matching engine version; failures, cancellation and resource ceilings remain explicit.

The extraction header, page map and full-text hash are sealed transactionally. Published manifests and pages cannot be modified or extended. The manifest reader verifies the seal and streams the entire text through its integrity-checked reader. Partial text remains accessible for inspection but is rejected as a complete verified analysis input.

Common Crawl extraction stores the entire readable article, independent of the old preview-length argument. Compressed/range and decompressed resource ceilings remain explicit rejection limits. WARC block length and any declared HTTP body length must match the retained bytes. Unsupported transfer/content encodings and charsets are rejected instead of decoded with replacement characters. This is bounded archive support, not support for every possible WARC response.

A GDELT row is an event source, not article text or authenticated article publication. All 58 columns are retained in the native row. Several events can link to one article URL and to the same exact text version. Archive absence returns an unavailable result; a current live body is never substituted for an old missing capture. Use the existing Common Crawl lookup and extract operations to populate article versions. Its bounded index search is not an exhaustive historical archive. Current pages can continue to be collected through the existing explicit live-document ingestion workflow; their availability cannot be backdated to an event date.

## Official corporate scope

SEC EDGAR is the first adapter. Import is manual and requires `SecSources:ContactUserAgent` containing an actual contact address; no invented contact, API key or background import is used. `SecSources:MaximumReports` defaults to 3 and accepts 1–25. A process-wide import gate and 150 ms spacing bound SEC request traffic. The dedicated HTTP client disables redirects.

The adapter uses official submissions and companyfacts JSON plus the official primary report. It supports recent 10-K, 10-Q, 20-F, 40-F filings and their amendments for the requested ten-digit CIK. It does not download older submissions-history files or claim global corporate coverage. Publication uses the acceptance timestamp with a proven UTC offset, or conservatively the end of the filed date. Facts preserve taxonomy, concept, unit, nullable decimal, fiscal period, accession and original JSON evidence pointer. Later accession/restatement values do not overwrite an original filing. Missing facts or unresolved text extraction yields partial coverage. HTTP failures, parse errors and media failures remain visible in the import journal.

## Shared analysis contract

Freeze an `AnalysisContext` before a specialist consumes inputs. The snapshot verifies native identities, hashes, scope and temporal bounds, then registers the workflow and immutable manifest in one transaction. Reusing its request key with different inputs is rejected. Reads and retries use the frozen versions, never a current projection. Native-source analysis results must reference a previously frozen matching context; legacy result contracts remain readable for compatibility.

The snapshot validator rejects metadata-only GDELT documents, partial/unsealed text, unknown versions, falsely declared availability dates and future observations. News verification also checks the exact event row against its retained ZIP capture, scanning a shared capture once per freeze and keeping only requested row hashes. Market verification requires the actual catalog/provider mapping. A derived specialist result can be computed after the analysis cutoff. It is usable by aggregation only with a matching verified frozen context; its computation timestamp is preserved but is not treated as a new external observation. The aggregation contract remains separate from domain storage; specialist results continue to carry evidence and explicit completeness states.

## Operational validation

Use mocked HTTP services and real isolated SQLite databases. The focused acceptance workflow covers full PDF/WARC text, manifests, GDELT events, shared articles, official filings, both temporal modes, immutable replay and snapshots. The full CI retains the existing 80% global and 80% changed-production coverage gates, architecture checks, production formatting and real offline Debug/Release startup and restart checks. No production project is removed from coverage.

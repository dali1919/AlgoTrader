# Archives News initial loads

This contract covers GDELT daily metadata and Common Crawl index/WARC imports. Completion describes the requested source scope, not financial relevance, original publication time, or universal historical coverage. GDELT metadata is not archived article text.

## GDELT daily archives

`POST /api/archive/gdelt/daily` accepts:

```json
{"from":"2020-03-12","to":"2020-03-12","maxDays":1,"maxRowsPerDay":10000,"refreshArchive":false}
```

`maxRowsPerDay` is a **batch budget**, not a total file cap. Repeat the same request until `hasMore=false`. The response adds `progress` with a day, raw `captureId`, `nextRow` (number of durably classified lines), cumulative `rejected`, and `complete`. `imported` and `skipped` count this invocation; the cursor and rejected count survive process restarts. `errors=[]` alone does not imply completion.

A successful initial download is retained and reused on subsequent batches. `refreshArchive=true` explicitly checks the remote archive again. Identical bytes preserve progress; different bytes reset that day's cursor. Original fetches and ingestion outcomes remain in the audit journal. Revisions that conflict with an existing immutable GDELT event are quarantined.

A row outcome commits before its cursor advances. An interruption between those commits can replay the row safely; a storage failure stops at the failed row. Invalid source rows are quarantined and allow the suffix to progress. Oversized rows retain their length and SHA-256 in the row journal and their original bytes in the ZIP. A per-source/extractor lease prevents simultaneous imports; an abandoned lease can be reclaimed after 30 minutes and is renewed on progress.

Dates before 2013-04-01, future dates, reversed intervals, ranges larger than `maxDays`, `maxDays` outside 1–31 and batch sizes outside 1–100000 return HTTP 400. Compressed and expanded archive safety bounds still apply; an oversized or incomplete source is not certified complete.

## Common Crawl discovery

`POST /api/archive/commoncrawl/lookup` now returns a **response object instead of a capture array**. Clients must read `captures` and inspect `indexes`, `runId`, `retrievalStatus`, `usabilityStatus`, `errors` and `hasMore`.

```json
{"url":"https://example.org/policy","fromYear":2010,"toYear":2020,"maxIndexes":4,"indexOffset":0,"page":0,"maxPagesPerIndex":1}
```

Select historical collections with `fromYear`/`toYear` or exact `crawlIds`. Collection intervals are matched by overlap, including legacy multi-year collections. Indexes are ordered by descending collection ID. Persist the returned `selectedIndexes` and use them as `crawlIds` when following `nextIndexOffset`, so new monthly collections cannot shift the selection. Within each index, continue with that single crawl ID and its `nextPage`. `page` is zero based; the same starting page applies to each selected index, so follow per-index continuations independently. Unknown/excluded IDs and invalid offsets remain explicit diagnostics.

Each diagnostic includes the collection, first page, total pages, next page, number of captures and outcome/reason. A complete 404 response or a complete valid zero-page count establishes `empty` for that queried index. Incomplete bodies, malformed metadata, and upstream failures remain failed/partial. Transport errors, HTTP 429 and 5xx receive at most one automatic retry; every attempt is retained. A successful recovery may complete the request while the original failed attempt stays auditable.

The CDX page count and data queries use `pageSize=1` consistently. This is a compressed-block count, not a 100-row cap. Every row in a retained, bounded page is classified; invalid rows stay in quarantine. Byte limits remain enforced. See the provider's [CDXJ index](https://commoncrawl.org/cdxj-index) and [pagination reference](https://github.com/webrecorder/pywb/wiki/CDX-Server-API#pagination-api).

Legacy ARC files are not supported by the WARC extractor; matching rows remain quarantined and usability remains partial. This change does not add an ARC parser.

A complete lookup applies only to the selected catalog collections and queried pages. It does not prove that a URL has no capture in every archive or that a collection exists for every requested year since 2006.

## Common Crawl extraction

`POST /api/archive/commoncrawl/extract` processes a durable queue keyed by capture identity and extractor profile. Successful captures are excluded from subsequent batches, including after restart. A versioned migration restores completed work from pre-upgrade accepted journal outputs only when the full capture identity and extractor profile match. Separate workers claim different captures. Failed captures do not block new work, wait at least one minute between attempts, and stop automatic retry after three claims. `remaining` includes unresolved/in-flight work and `retryExhausted` identifies exhausted captures. `hasMore` indicates incomplete work, not immediate retry eligibility. An abandoned active claim expires after 30 minutes.

```json
{"maxCaptures":20,"maxTextCharacters":40000,"retryFailures":false}
```

`retryFailures=true` explicitly resets exhausted, expired claims for another bounded round. It does not reset completed work or steal an active lease. Original failures remain in the ingestion journal. The existing raw-replay endpoint can reprocess complete retained successful inputs without network access. A successful replay acknowledges the queue so that the repaired capture is not downloaded again.

`maxTextCharacters` remains accepted and validated for compatibility, but **does not truncate persisted or returned text**. `textPolicy="full-text"` makes that policy explicit. The compressed and expanded byte safety bounds remain in effect. Invalid extraction limits return HTTP 400.

## Quality states

`retrievalStatus` distinguishes `complete`, `empty`, `partial` and `failed` where applicable. `usabilityStatus=partial` prevents an unfinished scope or known quarantine from being presented as complete usable data. Read the scope, per-index/day diagnostics and remaining work alongside these aggregate states. WARC capture time bounds archive availability; it is not authenticated original publication time. No live-page fetch substitutes for missing historical article evidence.

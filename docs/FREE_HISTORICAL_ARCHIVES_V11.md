# AlgoTrader v11 — free documentary archives

> Earlier feature-increment guide. Use the [documentation index](README.md), [current data model](PROJECT_ARCHITECTURE_AND_DATA_MODEL.md) and [accepted Lot 1/Lot 2 status](certification/README.md) for current scope. Historical implementation/validation statements below are limited to this increment; they do not establish predictive-model qualification.

Historical version guide. Current topology, validation status and limitations are maintained in [Architecture and data model](PROJECT_ARCHITECTURE_AND_DATA_MODEL.md) and [the dated audit](ARCHITECTURE_AUDIT_2026-10-14.md).

## Sources and semantics

* GDELT 1.0 daily event exports: `https://data.gdeltproject.org/events/YYYYMMDD.export.CSV.zip` (April 2013 onward). This is **event metadata, not article text**. Event `SQLDATE` is **not** the news availability timestamp. We conservatively use `DATEADDED` at the *end* of its UTC day as `FirstSeenAt` and `PublishedAt` for downstream training. The stored document text is a synthetic string of actor names, event code, Goldstein score, mentions, and tone. It is **not** a quotation or a verified event. Events may be misclassified. Daily archives may be missing or revised.
* Common Crawl: query `https://index.commoncrawl.org/collinfo.json`, then per-crawl CDXJ endpoint for a **known URL**. We persist capture metadata (`timestamp`, digest, WARC file, offset, length), **not article bodies**. A capture proves the page was present at capture time, not when it was first published. Retrieval and extraction of WARC body are intentionally not implemented; respect copyright and terms.
* Existing GDELT DOC v6 adapter remains for recent discovery; it cannot be treated as a complete historical backfill.

## Endpoints (all require existing admin authorization)

`POST /api/archive/gdelt/daily` body:

```json
{"from":"2021-01-01","to":"2021-01-03","maxDays":7,"maxRowsPerDay":10000}
```

`POST /api/archive/commoncrawl/lookup` body:

```json
{"url":"https://www.example.org/article","maxIndexes":4}
```

`GET /api/archive/documents?asOf=2021-01-04T00:00:00Z&limit=1000`

Returned GDELT records conform to `AlgoTrader.Prediction.ResearchDocument` and can be serialized as the `documents.json` input for the existing `AlgoTrader.DiscoveryRunner` phase A/B. Market observations are a **separate input**; archive import alone does not train or validate a model.

## Safety and reproducibility

* Import is bounded to 31 days per call, 100,000 rows per day, 35 MB compressed and 400 MB uncompressed per archive; requests are serialized.
* SQL is parameterized, writes are idempotent and committed per day; failures are reported by date.
* URL lookup is restricted to external HTTPS URLs; outbound calls only target fixed Common Crawl hosts.
* Common Crawl lookups can return no captures. No fabricated publication dates or article bodies are generated.
* For strict historical replay, retain source ZIP checksums, ingestion timestamps, and archive versions. Current schema does not yet store the original compressed archive or provenance checksum, so full reproducibility is **not** established.
* GDELT features must be filtered by `first_available_at <= decision timestamp`. Discovery v10 performs fold-wise temporal checks, but using a retrospectively rebuilt GDELT export still requires a revision audit.
* `ResearchSignalExtractor` uses simple lexical features. Structured GDELT tokens should eventually have a dedicated categorical feature encoder.

## Run

```
dotnet restore AlgoTrader.sln
dotnet build AlgoTrader.sln -c Release
dotnet run --project src/AlgoTrader.Host
```

No external API key is needed for these two public sources. Network access and license restrictions still apply. No historical API requests or .NET compilation were executed in the build environment used to prepare this archive.

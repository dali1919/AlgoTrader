# AlgoTrader v13 — Configurable document budget and 20-asset universe

Historical version guide. Current topology, validation status and limitations are maintained in [Architecture and data model](PROJECT_ARCHITECTURE_AND_DATA_MODEL.md) and [the dated audit](ARCHITECTURE_AUDIT_2026-10-14.md).

## Configuration
Edit `src/AlgoTrader.Host/appsettings.json` or override with environment variables (e.g. `DocumentFilter__MaximumDocumentsPerMonth=10000`, `DataHub__MaxAssets=20`). Restart the host after changing settings. `GET /api/config/limits` (admin token) shows the effective limits and current monthly consumption. Configuration is **not editable live** through a UI/API in v13.

## OpenAI prefilter
Before an OpenAI request, both the scheduled ResearchPipeline and the AutonomousResearchAgent perform: document storage deduplication, HTML stripping/whitespace normalization, minimum text length, finance/macro keyword matching, and input truncation. Filtered documents never call OpenAI. This is a deterministic lexical filter, not an LLM or semantic model. The 10,000 monthly cap is enforced by a SQLite atomic reservation before the OpenAI request and survives process restarts. Attempts count even if the provider call fails, intentionally conservative. Existing dollar budget guard remains in place.

The quota is for **OpenAI document-analysis attempts**, not the number of archived GDELT/Common Crawl records, not the discovery pipeline's historical document reads, and not a total token quota. No API key is required for the local prefilter. UTC calendar months. The quota is per configured SQLite database; use one shared DB if multiple workers share the same cap. The existing URL-based dedup may allow a re-ingested same-content article from a different URL; a content hash is available for future cross-URL dedup.

## Assets
`DataHub:StooqSymbols` contains a configurable initial list of five popular indices and fifteen large-cap stocks. The identifiers are proposed Stooq symbols and **must be checked against provider availability** before live ingestion. `DataHub:MaxAssets=20` limits Stooq imports and the discovery orchestrator. This is a configured universe cap, not a global restriction on all legacy quant endpoints. Some Stooq feeds may not support every index/equity or may impose access limitations.

## Limitations
There is no built-in browser-based settings editor; use JSON or environment variables and restart. The 10,000 cap is enforced only in the two research paths that send documents to OpenAI; other future integrations must use the same quota service. This source was packaged and statically inspected, but not compiled or integration-tested because the .NET SDK is not installed in the packaging environment.

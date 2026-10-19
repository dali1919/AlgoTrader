# v12 — archive extraction, evidence clustering, phase A/B orchestration

> Earlier feature-increment guide. Use the [documentation index](README.md), [current data model](PROJECT_ARCHITECTURE_AND_DATA_MODEL.md) and [accepted Lot 1/Lot 2 status](certification/README.md) for current scope. Historical implementation/validation statements below are limited to this increment; they do not establish predictive-model qualification.

Historical version guide. Current topology, validation status and limitations are maintained in [Architecture and data model](PROJECT_ARCHITECTURE_AND_DATA_MODEL.md) and [the dated audit](ARCHITECTURE_AUDIT_2026-10-14.md).

## Operations
1. POST `/api/archive/gdelt/daily` to load structured event metadata (not article bodies).
2. POST `/api/archive/commoncrawl/lookup` with `{ "url":"https://example.org/article", "maxIndexes":4 }` to record capture offsets.
3. POST `/api/archive/commoncrawl/extract` with `{ "maxCaptures":20,"maxTextCharacters":40000 }` to download byte ranges and extract archived HTML text.
4. POST `/api/discovery/train-validate` with `{ "market":[{"symbol":"ABC","at":"2020-01-01T00:00:00Z","adjustedClose":100.0}],"cutoff":"2025-01-01T00:00:00Z" }` and sufficient real data to run Phase A/B.
5. GET `/api/discovery/reports/{id}` to retrieve the persisted report.

All endpoints use the existing admin token. No automatic live trading or model promotion.

## Important scientific limitations
- Common Crawl capture time is **not** the original article publication time. Snapshot text must not be treated as known before capture.
- WARC parser handles a single compressed HTTP 200 HTML response; nested compressed HTTP payloads are rejected. Text extraction is heuristic and may include page boilerplate. The importer is bounded and rejects malformed ranges.
- SemanticEvidenceClustering uses **hashed character trigrams**, not pretrained semantic embeddings; similarity is lexical and multilingual coverage is limited. Independent publisher labels are not independent source verification; syndication is not resolved. No automated causal proof or rumor truth detection.
- DiscoveryLearningPipeline phase B refits vocabulary and models per cutoff; this orchestrator does not automatically trigger after imports and does not implement champion/challenger promotion. Outcomes can overlap.
- Max 500 unique financial instruments; request cap 500,000 price observations. Backtests require adjusted, point-in-time valid market data.
- Licensing and robots / reuse restrictions must be checked for individual captured sites before storing or training on full text.
- No .NET compilation or external HTTP integration tests have been executed in the build environment.

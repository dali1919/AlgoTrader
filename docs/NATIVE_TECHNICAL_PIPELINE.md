# Native technical research pipeline

The authenticated Analysis API and composite Host now own the complete technical research path: native collection, version selection, 50 features, native multiclass training, explicit-model inference, immutable persistence and readback. No validation runner or JSON price relabeling is required.

This is research infrastructure. `PredictiveValidation=NotEstablished` and `Usage=ResearchOnly` remain explicit. Training stages a candidate; it never promotes a model, sends orders or changes the aggregation registry.

## Execution

Supply `X-Admin-Token` through the existing authorization mechanism. Configure catalog assets and provider credentials through the existing environment configuration. Keep credentials out of requests retained as evidence.

1. Collect through `POST /api/data/market/bootstrap` on the Data API or composite Host. Resolve native coverage/provider errors before fitting. The Analysis API reads the same configured specialist Risk database.
2. Call `POST /api/technical/models/train` with the request below. Use the returned `id` as the explicit **artifact** ID (the bundle also contains individual per-horizon model IDs).
3. Call `POST /api/technical/predictions` with that artifact ID and a unique request ID.
4. Read `GET /api/technical/predictions/{requestId}`. Repeating the same POST returns the original persisted result, including after restart or a later source revision. Rebinding the ID to different parameters returns 409.
5. Inspect `GET /api/technical/models/{artifactId}` for the fitted native artifacts and retained training-source evidence.

Example training request (replace symbols and cutoffs with the configured, fully collected scope):

```json
{
  "symbols": ["ORCL", "CSCO"],
  "from": "2020-01-01T00:00:00Z",
  "dataThrough": "2026-10-28T00:00:00Z",
  "calibrationStart": "2024-01-01T00:00:00Z",
  "validationStart": "2026-01-01T00:00:00Z",
  "horizons": [
    {"name":"Short", "horizonSessions":5, "boundaries":[-0.03,-0.01,0.01,0.03]},
    {"name":"Medium", "horizonSessions":63, "boundaries":[-0.15,-0.05,0.05,0.15]},
    {"name":"Long", "horizonSessions":252, "boundaries":[-0.30,-0.10,0.10,0.30]}
  ],
  "algorithm": 0,
  "temporalMode": "HistoricalReconstruction"
}
```

Algorithms use the existing enum: 0 = LogisticRegression, 1 = LightGbm. The existing trainer's class support, purging and calibration guards remain intact. The final temporal partition is reserved, **not scored or used to establish predictive validity by this endpoint**. A training request can fail when any class lacks required support.

Prediction request:

```json
{
  "requestId": "orcl-research-20261028-001",
  "modelArtifactId": "REPLACE_WITH_TRAIN_RESPONSE_ID",
  "symbol": "ORCL",
  "from": "2020-01-01T00:00:00Z",
  "decisionAt": "REPLACE_WITH_CURRENT_NONFUTURE_UTC_TIMESTAMP_AFTER_TRAINING",
  "temporalMode": "StrictObservedAsOf"
}
```

## Financial and temporal contracts

- Only native daily `SplitAdjusted` OHLC with a known close convention is admitted. Raw/unspecified adjustment is refused. Dividends remain excluded. Currency, targets, thresholds, costs and model IDs remain in the forecast contract.
- Provider preference, revision chronology, configured price reconciliation and dated catalog resolution reuse the production selector. A configured independent-provider quorum is enforced; this endpoint does not invent one for single-provider configurations.
- Every expected completed reference-calendar session must be present. No interpolation, omitted issuer or silent stale-feature fallback is introduced. Features keep volume **unqualified**.
- `StrictObservedAsOf` admits only source versions captured by `decisionAt`, and requires eligible published/captured calendar references. This can reject older unqualified calendar installations. Import eligible reference evidence before claiming strict availability.
- `HistoricalReconstruction` uses currently observed versions while retaining their actual recording times. It cannot prove that those versions, adjusted factors or the selected universe were available historically. A prediction retains the training mode separately from its inference-input mode.
- `forecast.asOf` is the latest admitted market-bar timestamp. `request.decisionAt`, source `availableAtUtc`, source `recordedAtUtc` and inference `recordedAt` are separate. A model stored after the requested decision is refused.
- The immutable inference envelope retains the exact request, selected source versions and hashes, catalog/calendar identities, feature values/hash, artifact ID, per-horizon model IDs and probabilities. Reads verify storage integrity. The complete envelope is inserted atomically; repeated concurrent requests keep the first committed result.

## Persistence and boundaries

Native model bundles use the existing engine-scoped `SqliteMlResearchStore`. Inferences use the additive `ml_inferences` table in the selected Risk database. Database triggers prohibit update/delete, and payload checksums detect altered storage. This remains replaceable through `IMlResearchStore`, `IMlInferenceStore` and native source/calendar ports.

Invalid request parameters return 400 through the existing sanitized problem handler. Unqualified/corrupt native evidence returns 422, missing models/results return 404, and request-ID conflicts return 409. All routes retain the existing admin authentication.

## Acceptance and limits

NUnit integration tests start from empty isolated SQLite databases, replace only the external history provider, call real native collection and training HTTP routes, exercise both algorithms and the three native default horizons, verify finite five-class distributions, reopen the application and compare exact persisted JSON after a source revision. Additional tests cover empty sources, temporal/financial boundary refusals, request-ID collisions and immutable storage/checksum protection.

Synthetic provider fixtures prove application integration and guards, **not predictive performance on real securities**. Financial acceptance still requires frozen temporal evaluation against frequency/momentum references, calibration analysis and out-of-sample evidence. Macro, equity, event experts and aggregation remain separate workflows.

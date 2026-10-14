# Deterministic Macro and Equity analysis (PR C)

Execution is explicitly requested through `POST /api/agents/macro/run` or `POST /api/agents/equity/run`. Both modules default to disabled. Set `Agents:Macro:Enabled` or `Agents:Equity:Enabled` to true to permit the corresponding manual operation. No ingestion worker, model training, trading or network access is started by these agents.

Read the current method identifiers and configuration hashes from `GET /api/agents/macro/profile` and `GET /api/agents/equity/profile`. Supply these exact values in an `AnalysisContext`, with `native-source-v1`, an explicit cutoff/mode/scope, and exact source references obtained from the source APIs. Source references include immutable version IDs, retained payload hashes and real availability timestamps. Run endpoints freeze and verify the context before loading exact native versions. A later correction does not replace a frozen source. Replaying the same context returns the original persisted envelope and observation time; changing a request key's context conflicts.

## Macro/2

The initial metadata profile explicitly supports monthly FEDFUNDS (percent), UNRATE (percent) and CPIAUCSL (1982–1984=100 index). GDP and other frequencies are unavailable under this profile. Each observation must be at the first day of its month. Publication availability is separate from its economic observation month. Strict mode also requires the vintage to have been observed by the cutoff; historical reconstruction is labeled explicitly.

For each economic month, choose the latest admissible frozen vintage, with deterministic ID selection for identical values. Conflicting values at the same latest vintage availability are explicitly unavailable; ingestion order cannot establish the true external revision order. Rate/unemployment changes require adjacent months and are measured in percentage points. CPI year-over-year inflation requires all thirteen consecutive monthly observations and a positive base index. No interpolated values, consensus forecasts or economic surprise are fabricated. `Regime` is a declared rate-direction proxy (`tightening`, `easing`, `stable`) derived from changes in the monthly average effective federal funds rate. FEDFUNDS is not the FOMC target rate: this proxy cannot establish an official policy decision, forecast or general business-cycle classification.

Every metric includes its unit/method and exact source-version evidence. Missing, unsupported or invalid observations produce explicit nullable metrics and reasons.

## Equity/2

Scope is one SEC issuer ID. The payload preserves this exact `IssuerId`; `InstrumentId` remains null until a tradable instrument mapping is proven. Use only complete admissible official annual filings and their exact retained facts. The initial method supports US GAAP annual duration facts (330–380 inclusive calendar days), selecting the latest annual fiscal period and then the latest admissible publication/amendment. A newer quarterly filing does not replace an admissible annual filing for this annual method. Fiscal ranking uses admissible annual duration metadata, including nullable current-period facts; later cover-page instants and earlier comparative periods cannot replace the latest annual reporting period. Quarterly and TTM calculations are explicitly unavailable. Non-US-GAAP taxonomy coverage is not claimed.

Computed metrics are reported net margin, reported diluted earnings per share and reported book value per common share. Numerator and denominator must share exact fiscal start/end boundaries; monetary units must match for net margin, while per-share denominators must use `shares`. Denominators must be positive. Multiple incompatible facts, missing values, zero/negative denominators or currency mismatches yield unavailable metrics. No currency conversion or dilution assumptions are introduced. Each computed metric links the exact filing version and retained JSON fact paths.

Price/earnings is explicitly unavailable until native price currency, issuer and share-class mappings are proven. An instrument ticker alone cannot establish those relationships. The first method does not invent market valuation for uncovered issuers or substitute current prices into historical requests.

## Persistence and reproducibility

Typed `Macro/2` and `Equity/2` payloads use the existing immutable `agent_results` store, with frozen context, configuration hash, method version, source evidence, checksums and server-recorded timestamps. No existing source migration is rewritten. A partial result cannot be silently treated as a complete result. Returned statuses distinguish complete, partial and unavailable computations. Input integrity or policy failures return explicit validation errors.

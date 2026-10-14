# ADR 0009: Versioned aggregation and explainable event scoring

PR E aggregates persisted Macro, Equity, News and Risk results, never arbitrary unverified payloads. Specialist source databases remain independent; aggregation retains immutable parent envelopes and configuration in its own database. Explicit result IDs avoid selecting later revisions implicitly.

Each parameter declares its exact metric/unit, reference, normalization scale, weight and pressure direction. Amplitude is abs(value-reference)/scale; change is abs(value-baseline)/scale. With equally spaced current and two baseline cutoffs, trend shift is abs((value-baseline)-(baseline-previous))/scale. Components are capped at 100; intensity is their maximum, not their sum. Signed pressure is a policy orientation, not a forecast or trade recommendation.

Optional event probability is accepted only from an explicitly configured probability metric in a verified specialist result. Probability scales intensity; absent probability makes that parameter unavailable. Lexical sentiment is not geopolitical crisis probability. Scale defaults are transparent uncalibrated research thresholds, not learned probabilities.

Aggregation exposes parameter and domain scores, fixed-weight coverage, missing agents, incompatible contexts and opposed signed pressures. Missing values are not neutral and weights are not silently renormalized. High Risk intensity remains visible through a separate Risk guardrail. No execution, training or autonomous specialist invocation is introduced.

Current parents must match cutoff, horizon and temporal policy. Their domain scopes remain explicit and are retained; aggregation scope is their union, not an invented asset mapping. Historical baselines must precede the cutoff and match the specialist scope, algorithm and configuration. Verified frozen input snapshots are required even when computation happened after cutoff. Historical reconstruction remains explicitly labeled.

Acceptance includes amplitude/caps, sign reversal, probability/missingness, invalid units/numerics, temporal compatibility, real isolated SQLite persistence, idempotency, conflicting keys, checksum corruption, restart and HTTP enablement. Global and changed-source coverage gates remain at 80%.

## Manual API and persistence

Use the authenticated Analysis API (or compatibility Host) with `X-Admin-Token`:

1. Read `GET /api/agents/aggregation/configuration` for the exact algorithm, configuration hash and normalization rules.
2. Enable `Agents:Aggregation:Enabled` explicitly (default false).
3. Submit `POST /api/agents/aggregation/run` with `Context`, `ResultIds` (one per specialist, maximum four) and optional `BaselineResultIds` (maximum two earlier results per specialist). Context uses the returned algorithm/hash, an explicit request key, cutoff, horizon, temporal mode, `native-source-v1`, the union of current specialist scopes and an empty `Inputs` array. Parent proofs are constructed by the server.
4. Read `GET /api/agents/aggregation/results/{requestKey}` to retrieve the result and retained source envelopes/snapshots.

The same request key replays the exact retained result; changing its policy or parent IDs returns HTTP 409. Missing, incompatible or unverified parents return HTTP 422. Execution while disabled returns HTTP 409. Cancellation propagates.

`Persistence:Aggregation:DatabasePath` defaults to `aggregation.db` next to the research database and must differ from all specialist, platform and research databases. `IAggregationStore` keeps the aggregation module provider-independent; the composition root injects the SQLite implementation. Migration component `aggregation`, version 1 creates checksummed immutable results; update/delete triggers prevent mutation. Each score payload retains its full `ScoringPolicy` (rules, scales, references, weights and guardrail threshold), rather than only the configuration hash. Each row atomically retains the full parent envelopes, frozen native-input snapshots and source hashes, so reading an aggregation does not require the specialist databases. Current and baseline IDs remain separately bound into the request hash; `ResultIds` in the score lists current specialists and `ParentResultIds` includes all baseline dependencies.

## Normalization policy

Defaults cover FEDFUNDS monthly change (scale 1 percentage point), CPI annual change relative to 2% (scale 4 percentage points), unemployment monthly change (scale 1 percentage point), net margin relative to 15% (scale 15 percentage points), document-weighted news sentiment (scale 1), and annualized volatility relative to 0.2 (scale 0.2). Configure exact metric names and units under `Agents:Aggregation:Scoring:Parameters`; weights apply within each domain, and the four domains keep equal fixed weights globally. These defaults describe unusual intensity, including unusually low volatility, rather than a calibrated loss measure.

A complete global score requires all four domains and all configured parameters. Partial results expose observed contributions and coverage without filling unknowns with zero. Failed/unavailable parents contribute no metric. Optional model probability requires an exact probability metric, unit `probability[0,1]`, and nonempty method provenance. The system does not derive geopolitical likelihood from lexical sentiment. Risk uses the maximum verified per-asset annualized volatility when the generic volatility metric is configured; baselines must retain identical specialist scope. Different baseline intervals suppress trend acceleration rather than mixing incompatible time steps.

## Validation record

The initial draft commit contains the red scoring contract. Additional regression checks first reproduced acceptance of an unretained parent proof and an unsupported probability lacking method provenance; both fail before the integrity corrections and pass afterward. Unit coverage exercises scoring boundaries, missingness, temporal compatibility, conflicts, document weighting and multi-asset Risk. Integration checks use real isolated native-source and aggregation SQLite databases, covering restart, immutable identity, retained lineage, checksum corruption and manual controller responses. Full solution builds, global/changed-source coverage and authenticated host startup remain enforced by the existing CI workflow.

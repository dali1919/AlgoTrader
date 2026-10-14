# ADR 0009: Versioned aggregation and explainable event scoring

PR E aggregates persisted Macro, Equity, News and Risk results, never arbitrary unverified payloads. Specialist source databases remain independent; aggregation retains immutable parent envelopes and configuration in its own database. Explicit result IDs avoid selecting later revisions implicitly.

Each parameter declares its exact metric/unit, reference, normalization scale, weight and pressure direction. Amplitude is abs(value-reference)/scale; change is abs(value-baseline)/scale. With equally spaced current and two baseline cutoffs, trend shift is abs((value-baseline)-(baseline-previous))/scale. Components are capped at 100; intensity is their maximum, not their sum. Signed pressure is a policy orientation, not a forecast or trade recommendation.

Optional event probability is accepted only from an explicitly configured probability metric in a verified specialist result. Probability scales intensity; absent probability makes that parameter unavailable. Lexical sentiment is not geopolitical crisis probability. Scale defaults are transparent uncalibrated research thresholds, not learned probabilities.

Aggregation exposes parameter and domain scores, fixed-weight coverage, missing agents, incompatible contexts and opposed signed pressures. Missing values are not neutral and weights are not silently renormalized. High Risk intensity remains visible through a separate Risk guardrail. No execution, training or autonomous specialist invocation is introduced.

Current parents must match cutoff, horizon and temporal policy. Their domain scopes remain explicit and are retained; aggregation scope is their union, not an invented asset mapping. Historical baselines must precede the cutoff and match the specialist scope, algorithm and configuration. Verified frozen input snapshots are required even when computation happened after cutoff. Historical reconstruction remains explicitly labeled.

Acceptance includes amplitude/caps, sign reversal, probability/missingness, invalid units/numerics, temporal compatibility, real isolated SQLite persistence, idempotency, conflicting keys, checksum corruption, restart and HTTP enablement. Global and changed-source coverage gates remain at 80%.

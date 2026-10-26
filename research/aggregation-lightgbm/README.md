# Aggregation LightGBM examples

`context-profile.example.json` and `mixed-horizon-profile.example.json` describe schema only: they are not validated training inputs or deployment approvals. Target IDs must come from the actual declared output protocols. No historical data, model, score or regime is fabricated by these examples.

`frozen-corporate-options.json` contains the options frozen before the executed comparison. It intentionally declares no additional context. The real-data comparison cannot qualify VIX, Macro, Sentiment or regime learning.

See `docs/AGGREGATION_LIGHTGBM_META.md` for operator commands, target/horizon semantics, temporal policy, prerequisites, actual results and limitations.

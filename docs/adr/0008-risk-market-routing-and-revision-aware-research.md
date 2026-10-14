# Canonical Risk market routing and revision-aware stored research

## Decision

The shared AdoMarketBarRepository now uses the configured Risk connection. Data API bulk writes, market bootstrap/synchronization and stored research therefore use the same market owner as native Risk analysis. EF order/outbox metadata remains on the industrial connection.

Startup performs an additive market-history transfer after Risk schemas are initialized. Existing legacy immutable revisions are copied with their IDs, hashes, payloads and captured times, plus missing catalog dependencies. Conflicting identities/checksums or unresolved foreign keys block the transfer. The source is attached by its canonical filesystem path and only queried; every persistent write explicitly targets Risk. Repeated transfers are idempotent. Missing current-projection rows are copied, while existing Risk projection rows are not overwritten. A legacy projection without an immutable revision remains a compatibility projection; no historical observed timestamp is invented for it.

The previous deployment's writers must be stopped for transition. This correction does not implement a distributed migration lease or solve all shared-bootstrap concerns from audit A03/A04.

## Stored research contract

StoredDiscoveryTrainRequest defaults MarketTemporalMode to StrictObservedAsOf. It selects only immutable market versions whose bar time and recorded time are no later than Cutoff. MarketKnownByUtc, if provided in this mode, must equal Cutoff. No eligible revisions produces a clear validation failure; AllowIncompleteCoverage does not bypass the temporal rule or fall back to the mutable projection.

Historical backfills ingested later require an explicit HistoricalReconstruction mode. MarketKnownByUtc can pin the knowledge bound; otherwise it is the run's current time. Future knowledge bounds and unknown modes are rejected. Example:

```json
{
  "symbols": ["SPX"],
  "from": "2015-01-01",
  "cutoff": "2020-01-01T00:00:00Z",
  "marketTemporalMode": "HistoricalReconstruction",
  "allowIncompleteCoverage": false
}
```

Selection retains the latest known revision within a provider. Configured provider order takes precedence when histories overlap; without a declared preference, the first observed provider is retained. Adjustment/bar-size profile mixtures are rejected. Coverage is computed from the selected revisions, not current projection bounds.

The persisted Inputs.MarketInputSnapshot contains the mode, knowledge bound, versioned selection policy, provider preferences and complete selected NativeMarketObservation records (including IDs, hashes, recorded/available times and catalog references). It is part of InputHash. API responses and persisted reports expose MarketTemporalMode. Caller-supplied market arrays remain labeled CallerSupplied and do not acquire database availability guarantees.

StrictObservedAsOf here describes market-version selection. It does not certify every document, calendar or catalog path in legacy discovery as a complete strict observed-as-of workflow.

## Verification

TDD red on GitHub reproduced three failures before implementation: both default/custom Risk-path cases returned no native observations after a Data API write, and a later correction changed an earlier stored-discovery InputHash.

Regression coverage checks Data-to-Risk native identity/hash visibility and restart, idempotent legacy version transfer/conflict rejection, old-versus-later cutoffs, pinned reconstruction, no-observation/invalid/future bounds, provider priority and profile compatibility. Existing backfill fixtures explicitly request reconstruction rather than silently bypassing the new default. Normal CI and both blocking coverage gates remain required.

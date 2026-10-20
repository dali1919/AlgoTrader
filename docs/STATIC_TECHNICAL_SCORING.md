# Deterministic technical scoring

This increment adds an offline, explainable `[-1,1]` scoring service. It is separate from the existing learned directional research classifier. No predictive advantage is established, no issued certificate changes, and no trade is executed.

## Run with configurable coefficients

From the repository root with .NET 8:

```sh
dotnet run --project tools/AlgoTrader.ResearchBaselineRunner -- --static-config configuration.json
dotnet run --project tools/AlgoTrader.ResearchBaselineRunner -- --static request.json configuration.json result.json
```

`--static-config` writes the COMPLETE default configuration, including regime weights, internal indicator weights, normalization scales, risk, confidence and regime thresholds. Edit the generated JSON before scoring. Every weight set must contain exactly its declared keys, finite nonnegative values and sum to one. Invalid values are rejected, never silently normalized. Existing output/configuration files are not overwritten.

Request shape (supply sufficient ordered history, not just the illustrative bar below):

```json
{
  "AssetId": "AAPL",
  "DecisionAt": "2026-10-16T21:00:00Z",
  "Bars": [
    {
      "Session": "2026-10-16T00:00:00Z",
      "AvailableAt": "2026-10-16T20:05:00Z",
      "Close": 100,
      "High": 102,
      "Low": 99,
      "Volume": 1000000,
      "VolumeQualified": true,
      "PriceConvention": "SplitAdjustedOhlcAsOfDecision-v1",
      "Feed": "qualified-provider-scope",
      "SourceSha256": "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
      "OhlcQualified": true
    }
  ]
}
```

The displayed prices, volume and hash are synthetic schema examples, not live AAPL observations. `Session` is the session identity timestamp, `AvailableAt` the time the observation became known. Both must be at or before the decision to enter the calculation. Input arrays must have unique increasing session identities, a single feed and convention, valid prices/provenance and an externally qualified trading calendar. Do not compress absent expected sessions into apparently complete history. The engine does not invent sessions, verify a vendor's declared qualification or rebuild corporate actions.

For the OHLC mode, the caller must supply coherent split-adjusted OHLC at the decision vintage, confirm `OhlcQualified`, and use the exact supported convention identifier. It asserts that high/low/close are on the same split basis; it does not claim point-in-time qualification on its own. Cash-dividend adjustments are not mixed into only one OHLC column. Supply genuine historical-as-known snapshots where available; otherwise label the campaign retrospective reconstruction. Missing high/low are allowed under `CloseOnlyQualified-v1`, with `OhlcQualified=false`; ATR-dependent trend and the overall actionable signal then remain unavailable/abstaining. Unqualified volume remains null, not neutral. A zero volume is retained, but all-zero comparison windows cannot produce a volume score.

At least 520 closes are needed for SMA500 and its 20-session slope. Regime classification starts after that warm-up and changes only after three matching closes by default; the first full trend score can still use Transition weights. Risk requires 252 prior valid indicator observations by default. Structure needs two strictly confirmed highs and lows; pivots are known only after their configured right-hand sessions (three by default). Price history outside the decision's information set is ignored.

The result retains raw variables, directional/context scores, factor weights and effective contributions, coverage, strength, agreement, contradiction, confidence, risk regime, confirmed pivot availability and exclusion/abstention reasons. A complete immutable weight snapshot is included, with source version, knowledge timestamp and SHA-256 content identity. The runner also retains the original request/configuration and byte hashes for replay. Use the archived request/configuration to replay; the result object is evidence, not a model training artifact.

## Configuration and future dynamic weights

Factor weights default to:

| Regime | Trend | Momentum | Volume | Structure |
| --- | ---: | ---: | ---: | ---: |
| Bull/Bear | .40 | .30 | .10 | .20 |
| Sideways | .15 | .25 | .15 | .45 |
| Transition | .30 | .30 | .15 | .25 |

Internal weights: Trend distances SMA50/SMA500 `.25/.25`, slopes `.30/.20`; Momentum RSI/MACD/ROC20/ROC60 `.30/.30/.20/.20`; Volume OBV/volume trend `.60/.40`; Structure high/low `.50/.50`; Volatility context ATR/HV/Bollinger `.40/.35/.25`. All are editable in the generated JSON. Indicator periods and schema identifiers are versioned fixed features in v1, not arbitrary dynamically sized arrays.

Composition root:

```csharp
services.AddStaticTechnicalScoring(configuration);
```

`StaticTechnicalScoringService` depends on `IStaticTechnicalWeightProvider`. The configured implementation deep-copies configuration at construction. Register another provider BEFORE this extension to preserve a custom implementation (`TryAddSingleton`); it may resolve coefficients from additional information using `AssetId`, `AsOf` and `Regime`. It must return a validated immutable `StaticTechnicalWeightSnapshot` with the version and latest availability of ALL information used. A snapshot known after the decision is rejected. Source feature provenance for a future dynamic provider remains that provider's responsibility. Parameters must stay identical during the preliminary Transition and final regime resolution for one decision; only weights may vary by regime. No silent fallback occurs on invalid coefficients.

The `Parameters` object contains distance/slope scales, RSI/MACD/ROC scales, pivot radius/age/scale, risk history/penalty, stress thresholds, minimum coverage/confidence and maximum data age. Session counts are observed, qualified trading sessions; stale-data age is calendar days from the latest session identity, not refreshed by revisions to old observations. The code's fixed 50/500 SMA and 20/60 ROC periods intentionally match the approved requirement.

## Financial interpretation

Directional variables are clipped normalized measures. RSI is momentum-centred at 50, not an automatic reversal trade. MACD uses SMA-seeded EMA12/26 and EMA9 signal; ATR14 and RSI14 use Wilder smoothing. Historical volatility uses sample variance of log returns; Bollinger width uses population variance of 20 closes. SMA50/SMA500 slopes look back 10/20 sessions.

ATR, historical volatility, Bollinger width and average volume have directional score zero when available: amplitude/participation alone does not determine bullishness. Each volatility variable also exposes `ContextScore=2*historicalPercentile-1`, using only the preceding risk-history observations. Volatility has no additive directional weight; its risk context modulates confidence. `VolumeTrend` is explicitly price-signed participation and therefore not an independent price-free observation.

Missing directional factors are excluded and weights renormalized; original-weight coverage remains visible. Trend and momentum are mandatory, and coverage must reach 70% by default. All four groups are computed even when their configured weight is zero; a partial factor is not silently rebuilt from a different subset. Confidence is `100*coverage*dataQuality*weightedAbsoluteStrength*(1-weightedStdDeviation)*volatilityReliability`. Contradiction reports opposing directional mass. These are diagnostic heuristics, NOT calibrated probabilities. No risk-context history, stale data, crash stress, low confidence or insufficient factors causes abstention.

## Verification

Tests cover exact Wilder RSI/ATR references, SMA500 slope and changed internal coefficients, bullish/bearish paths, signed volume arithmetic, flat/close-only/short histories, future perturbation and price rescaling, pivot confirmation delay, immutable configuration snapshots, invalid/future weights, JSON replay, DI override and output preservation. The implementation leaves all existing research/certificate protocols untouched. CLI/solution checks and coverage must be reported on the actual published revision; local compilation alone is not certification or evidence of profitability.

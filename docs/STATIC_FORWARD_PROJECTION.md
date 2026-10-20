# Technical state, five-session projection and historical reliability

The deterministic [technical score](STATIC_TECHNICAL_SCORING.md) describes the state of an instrument. It is not an expected five-session return. Its existing `Confidence` field describes data coverage, factor strength and coherence; it is not a measured probability of future success. This increment preserves that engine and adds a separate, auditable historical projection layer.

## Separate outputs

| Output | Meaning |
| --- | --- |
| `TechnicalStateScore` | Current descriptive score in [-1,1]; no direct target-class conversion |
| `ExpectedLogReturn` | Conditional historical mean of normalized outcomes, rescaled to today's frozen target band |
| `Probabilities` | Historical conditional estimates in [Down, Stable, Up] order, with explicit shrinkage |
| `ExpectedClass` | Class of the projected mean relative to the unchanged target band |
| `MostLikelyClass` | Argmax of the three class probabilities; it can disagree with ExpectedClass |
| `ProjectedClass` | MostLikelyClass only when support and required-input gates pass; otherwise null |
| `HistoricalReliability` | Past inner-validation Brier/log-loss/coverage and reference Brier; null if not evaluated |
| `CellSupport`, `AssetSupport`, `GlobalSupport` | Actual numbers of mature historical observations, never pseudo-counts from shrinkage |
| `DispersionNormalizedReturn` | Historical standard deviation of normalized outcomes, not probability of success |
| `ForwardBias` | P(Up)-P(Down); distinct from the descriptive state score |

A strong descriptive bullish state can coexist with a predominantly Stable five-session forecast. Neutral bounds remain centred on the original reference level. Neither trend nor the expected return changes the label definition.

## Financial target and tables

For the retained target `directional-adaptive-stability-v1`, horizon=5 source sessions, the already frozen log half-width b(t) defines Down for forward log return r<-b, Up for r>b, and Stable inclusively between. The target protocol retains Lookback90, Trend20, MinimumMove0.005, VolatilityMultiplier0.5 and TrendMultiplier0.5. Corporate-action/price conventions remain those of the accepted reconstruction.

Each mature training row stores z=r/b(t). Tables retain class counts, sum(z) and sum(z²). Forecast mean=mean(z)*b(new); dispersion bounds=(mean(z)±std(z))*b(new). These bounds are dispersion diagnostics with NO nominal coverage guarantee. They are not calibrated 68%/95% intervals. The expectation of log return does not by itself equal an expected terminal currency price.

Five candidate families are declared before evaluation:

1. `AssetFrequency`: asset prior shrunk toward the global prior.
2. `StateScore`: five fixed score bins, shrunk toward the asset/global prior.
3. `StateScoreAndRegime`: the same bins plus Bull/Bear/Sideways/Transition.
4. `Momentum`: the same bins on the momentum factor.
5. `MomentumChange`: the same bins on (momentum[t]-momentum[t-5])/2, supplied already normalized to [-1,1]. The fitter does not divide it again.

Bins are [-1,-.6), [-.6,-.2), [-.2,.2], (.2,.6], (.6,1]. They are fixed rather than fitted to the evaluation outcomes. For an observed group with N samples and a parent distribution, blend by N/(N+alpha). The SAME mixture applies to class probabilities, mean(z) and second moment(z); the variance includes between-parent/local differences. Defaults: bin prior strength50, asset prior strength100, minimum cell25, minimum asset50, minimum global25. Class weights are never artificially balanced.

Below the cell support threshold or with an unavailable conditional feature, expose the asset/global frequency forecast as an explicit fallback and abstain from a conditional decision. Unknown assets use the global prior but retain zero real asset support and abstain. A missing descriptive core input is not silently neutralized. Descriptive coherence is not multiplied into the forecast probabilities and is not used as a forecast gate.

## Pure APIs

`StaticForwardTableFitter.Fit(observations, knowledgeLimits, trainingAsOf, options, validationEvidence)` builds a versioned read-only `StaticForwardModel`. Complete labels must be target-consistent and strictly mature before each EXPLICIT asset knowledge limit. Unlabelled rows must have all outcome fields null; they are excluded and counted. A protocol fingerprint binds the target, input convention and static-weight configuration. The artifact also records ordered mature-dataset SHA-256, knowledge limits/through time, options, cell/asset/global statistics, optional validation evidence and content identity. Statistical hierarchy, counts and moments are checked on construction/reload.

`StaticForwardProjector.Project(model, request)` requires the SAME protocol fingerprint and a decision strictly after model training/knowledge time. It returns prior probabilities, the used family, actual support, separate mean/modal decisions, abstention reasons and available reliability evidence. Missing reliability evidence is `NotEvaluated`, not an invented confidence percentage.

The pure fitter cannot infer a trading calendar from feature rows. Its caller must prove the target horizon/session membership. The campaign below performs that check with explicit source sessions. It also refuses unknown JSON fields, mismatched fingerprints, malformed artifacts and attempts to overwrite existing output.

## JSON runner

```sh
dotnet run --project tools/AlgoTrader.ResearchBaselineRunner -- --static-forward-fit fit-request.json new-model.json
dotnet run --project tools/AlgoTrader.ResearchBaselineRunner -- --static-forward-project projection-request.json model.json new-projection.json
dotnet run --project tools/AlgoTrader.ResearchBaselineRunner -- --static-forward-campaign campaign-request.json new-output-directory
```

`StaticForwardFitRequest` contains `Observations`, `KnowledgeLimits`, `TrainingAsOf`, `Options`, and optional `ValidationEvidence`. `StaticForwardRequest` contains AssetId, AsOf, StateScore, MomentumScore, Regime, LogHalfWidth, CoreFactorsAvailable, optional MomentumChangeScore and REQUIRED ProtocolFingerprint. All score inputs use [-1,1]. Options contain TargetId, HorizonSessions, Feature, shrinkage/support parameters and ProtocolFingerprint. Generate the fingerprint from a frozen target/input/configuration manifest; an arbitrary example hash is not evidence of provenance.

The reusable campaign request contains:

- `Observations`: the complete per-asset feature/target rows, including explicitly null unknown tails.
- `Sessions`: each asset's strictly ordered unique source decision timestamps, including required history before the feature warm-up.
- `Folds`: Id, TrainingAsOf, exact KnowledgeLimits, explicit EvaluationKeys(AssetId,AsOf), and optional IsLatest.
- `Options`, `SourceFingerprint`, `InnerTrainingFraction` (default .8) and `InnerEmbargoSessions` (default5, at least the horizon).

Every observation must belong to its source sessions. Every mature OutcomeKnownAt must equal sourceSessions[index+HorizonSessions]; changing the declared horizon without rebuilding labels is rejected. Knowledge-limit timestamps must themselves belong to the source sessions. Evaluation keys are unique across folds, strictly after training, and must refer to known labelled evaluation rows or explicitly unlabelled latest rows according to IsLatest.

For each fold, the campaign selects only rows with feature time AND complete outcome knowledge time strictly before the external asset cutoff. The first80% of unique retained training dates form the inner training area; the final20% form inner validation. Five prior SOURCE SESSIONS establish the inner embargo boundary. Inner fit labels must mature before that boundary. Every candidate is evaluated on identical inner-validation rows; the lowest Brier wins with the declared candidate order as tie-break. No strict improvement over AssetFrequency means an explicit frequency fallback. Refit all predeclared families on the mature outer training set, retain their inner-validation evidence, and expose ablations separately from the selected forecast. Evaluation outcomes never choose the deployed candidate.

The fresh output directory archives request.json and its SHA-256 plan BEFORE fitting, all selected/ablation model artifacts, trials.json, selection.json, predictions.jsonl and latest.jsonl. It reloads every artifact before use. It does not fetch market data, infer missing calendar sessions, add instruments, train a boosted-tree model or execute trades. A failed run preserves its partial evidence; use a fresh directory to retry.

## Validation boundary

The retained campaign remains retrospective development on current-vintage reconstructed inputs. Statistical tables learn from historical labels; calling them deterministic does not make them free from overfitting, regime change or data limitations. Inner validation measures selection behaviour and is not an independent guarantee of future calibration. Support and dispersion do not replace validation. No supplied probability is promoted to production merely because it is high.

See [executed comparison and independent replay](STATIC_FORWARD_VALIDATION.md). The observed correction resolves the semantic mismatch between state and horizon, but does not establish a directional trading advantage.

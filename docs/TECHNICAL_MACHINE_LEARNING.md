# Technical machine learning research engine

The ML branch implements a technical engine with fifty unweighted causal features, real ML.NET LightGBM and regularized logistic regression, separately fitted past calibration, a versioned feature store and a candidate/current research lifecycle. [Target architecture, feature definitions and operational contracts](ML_TARGET_ARCHITECTURE.md) describe the implementation.

Features and generic contracts are independent of ML.NET and SQLite. The SQLite adapter uses a separate ML database behind `IMlResearchStore`. Historical feature availability and actual recording time remain distinct. Stored vectors are reopened and verified before training; labels remain separate.

The legacy default target remains net price return above5% over63 sessions. The target architecture adds explicit benchmark-relative return over63 sessions; five-session direction is another explicit protocol. Target IDs bind the economic definition independently of model schemas and seeds. The API does not silently switch among these objectives. Old fourteen-feature model artifacts are rejected by the new fifty-feature schema; source-revision replay remains available.

`TechnicalScore=100*Probability` estimates the named target. Separate Trend/Momentum/Volatility/Volume/Structure context is descriptive, not model attribution or proof of future reliability. Unqualified volume remains unavailable, with an explicit model input mask.

## Run

```sh
dotnet run --project tools/AlgoTrader.Technical.ML.Runner -- campaign.json new-output-directory
dotnet run --project tools/AlgoTrader.Technical.ML.Runner -- --pipeline campaign.json new-pipeline-directory /absolute/path/ml-research.db
```

The pipeline archives its fixed plan before fitting, uses monthly retraining eligibility, trains both declared models, stages the LightGBM candidate and applies paired session-block validation before any research-current replacement. A failed or incompatible candidate cannot replace current. Model promotion/rollback and lifecycle journaling are transactional. An optional cancellable hosted worker can consume newly qualified jobs from an explicitly registered `ITechnicalMlJobSource`; no worker or provider download is activated by default.

Inputs require qualified split-adjusted daily OHLC in the declared currency, exact session identity and a complete benchmark series for relative targets. Provider qualification, dividend-inclusive total returns, a broader survivorship-free universe, economic trading validation and prospective confirmation are outside this implementation's established evidence.

Generic target/signal/meta-input contracts prepare Fundamental, Macro and Sentiment integration. Their trainers and the learned investment meta-model require separate point-in-time datasets and genuinely out-of-sample base outputs; they are not fabricated here.

`PredictiveValidation=NotEstablished` remains explicit. Native-training and synthetic pipeline tests validate implementation, not real-market advantage. Full solution CI and both unchanged80% coverage gates remain blocking. See the PR for exact executed local and source-bound checks.
## Multiclass and simultaneous horizons

See [configurable multiclass forecasts](TECHNICAL_MULTICLASS_FORECASTS.md) for separate class distributions at short, medium and long horizons, editable JSON settings, native trainers and simultaneous inference. The existing binary objective and lifecycle remain separate contracts.

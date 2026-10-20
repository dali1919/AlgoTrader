# Price-only Down / Stable / Up probabilities

The directional research increment estimates three probabilities over the next five trading sessions from historical prices only. [ADR 0020](adr/0020-price-only-directional-probabilities.md) defines the financial target, price-relative neutral band and model. The original downside-shock experiment and [qualified price reference](PRICE_RESEARCH_STABILITY.md) remain unchanged.

## Use

From the repository root, use .NET 8 and a new output directory:

```sh
dotnet build AlgoTrader.sln -c Release --warnaserror
dotnet test tests/Unit/AlgoTrader.UnitTests -c Release --no-build --filter FullyQualifiedName~DirectionalResearch
dotnet run --project tools/AlgoTrader.ResearchBaselineRunner -c Release --no-build -- . TestResults/DirectionalResearch --directional
python3 scripts/verify-directional-research.py --output TestResults/DirectionalResearch
```

The runner writes source.json and protocol.json before fitting, ten *.directional.json datasets, report.json and latest.json. The independent verifier writes independent-replay.json. An existing output path is rejected. The Research baseline acceptance workflow runs the original frozen experiment, its integrity gate, the directional campaign and both independent verifiers; its artifact includes both experiment directories.

## Read the output

Every probability vector uses the order **[Down, Stable, Up]**, sums to one, and refers to the same five-session horizon and frozen stability interval. LowerLevel/UpperLevel are normalized gross-wealth levels, not dollar price targets or prediction confidence intervals. Crossing them at the terminal session defines the observed class. An intermediate crossing followed by recovery does not alone determine the terminal class.

For each report model, inspect the training class counts, KnowledgeLimits, training hash, classifier means/scales/weights and both prevalence baselines. Models train across the accepted instruments. The 28 evaluation models are successive quarterly versions; LatestModel is a separate final fit for the ten LatestForecasts. The last five dataset rows have no outcome and must not enter scoring/training before maturity.

latest.json records GeneratedAtUtc, the last retained session and RetrospectiveReconstructionNotProspectivelyRegistered. The qualified corpus currently ends on 16 October 2026. Running the command later does not create fresh market data or establish that the forecast was registered on that historical date.

## First executed result

The initial fixed protocol produced 28 evaluation models, 17,020 scored predictions, one final model and ten latest estimates. The class inventory is 3,233 Down, 9,797 Stable and 3,990 Up. No hyperparameter was changed after inspecting this result.

| Metric | Observed |
| --- | --- |
| Multiclass Brier | 0.5759969153 |
| Global train-frequency Brier | 0.5785174503 |
| Per-asset train-frequency Brier | 0.5554873569 |
| Log-loss | 0.9724641797 |
| Accuracy | 57.2033% |

The model improves slightly on pooled-frequency Brier and performs worse than the per-asset frequency reference. These exploratory scores do not establish predictive advantage. PredictiveValidation remains NotEstablished. Accuracy alone is particularly limited because Stable is the largest observed class.

The independent oracle verifies 26,180 mature directional labels, all 29 models' training normalizers and inference, 17,020 evaluated probability vectors, ten latest estimates and the aggregate/year/asset scores. [Execution evidence](certification/evidence/directional-research/) retains the local TDD receipts and independent replay. Current standard-build, complete-suite and coverage results are linked from the PR.

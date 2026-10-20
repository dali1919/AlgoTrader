# Static forward projection: retrospective validation

## Scope and result

The descriptive static score is preserved. A separately versioned historical conditional-table projection maps technical information to the original five-session target, expected normalized/log return, three-class probabilities and support/dispersion diagnostics. Its inner-validation evidence is distinct from technical coherence. This is deterministic statistical estimation, not a LightGBM or logistic classifier and not proof of predictive reliability.

The corrected projection removes most false directional classifications from the direct score-threshold approach. It does not establish superiority over the previous probabilistic technical v2 model and remains strongly dominated by the Stable decision. PredictiveValidation remains NotEstablished.

## Frozen comparison

- Ten retained daily USD instruments: AAPL, EWH, EWJ, GLD, QQQ, SHY, SPY, TLT, VGK and XOM.
- Source history 2016-01-04 through 2026-10-16. Static features begin after the 519-session SMA500/slope warm-up; 21,940 observations, including 21,890 mature outcomes and 50 unlabelled tail observations.
- Exactly 17,020 labelled evaluation keys from 2020-01-02 through 2026-10-09, plus ten latest unlabelled estimates. Existing outcomes, knowledge timestamps, neutral bands and static state scores were verified unchanged.
- Target: directional-adaptive-stability-v1, five sessions, minimum move .005, volatility multiplier .5, trend multiplier .5, trend window20 and lookback90. The current neutral band remains centred on the current gross-return level. No switch to the ML challenger 63-session target.
- Split-adjusted OHLC through each decision for features, no dividend reinvestment in those features. Frozen gross-reinvestment labels are retained. Volume is disabled. Input snapshots and availability are retrospective current-vintage reconstruction, not strict historical-as-known evidence.
- Historical support counts are overlapping observations, not independent observations. This benchmark was already inspected during development and is not an untouched prospective test.

## Predeclared fitting and selection

Fixed candidates: AssetFrequency, StateScore, StateScoreAndRegime, Momentum and MomentumChange. Five bins use fixed boundaries -.6/-.2/.2/.6. MomentumChange=(momentum[t]-momentum[t-5])/2 is already normalized. Asset/global and cell/asset shrinkage strengths remain100 and50; minimum global/asset/cell support is25/50/25. No coefficient is selected from outer-test outcomes.

For each original quarter, training requires decision and outcome-knowledge timestamps strictly before the original per-asset knowledge limits. Candidate tables fit on the earlier training prefix; the final20% of eligible training dates supplies validation, with a five-session boundary determined from the original session calendar. The candidate with the lowest validation multiclass Brier is selected, using predeclared order for ties; it must strictly improve the AssetFrequency candidate or frequency is retained. The selected family is refitted on all eligible training rows.

The selected family was Momentum in26 of28 scored quarters and StateScore in2. All five full outer-test ablations are archived, but their observed ranking was not used to replace the sequentially selected procedure. The latest, unlabelled estimate is a separate29th fit.

## Main metrics

| Method | Accuracy | Balanced accuracy | Macro F1 | Brier | Log loss |
|---|---:|---:|---:|---:|---:|
| Direct static score classes | 29.412% | 32.345% | 0.284645 | Not a probability | Not a probability |
| Corrected selected projection | 57.538% | 33.369% | 0.245117 | 0.549599053 | 0.929292907 |
| Previous technical v2 OHLC | 57.650% | 33.783% | 0.256759 | 0.549507351 | 0.930412402 |
| Frozen per-asset frequency reference | 57.562% | 33.333% | 0.243552 | 0.555487357 | 0.945530663 |

New modal decisions:0 Down,16,992 Stable and28 Up. Down/Stable/Up recalls are0%,99.857% and0.251%. All expected-amplitude classes are Stable. ExpectedClass and MostLikelyClass remain explicitly distinct; neither is silently replaced to favour a metric. The corrected classifier is therefore not a useful validated detector of rare directional movements.

Operational projection coverage is16,921/17,020 (99.418%);99 cases abstain for insufficient conditional support. Probabilities on all keys remain available through the declared frequency fallback. Eligibility means evaluable inputs/support, not trading authorization or proof of performance. The old80.61% coherence-based abstention was not used to gate forecast reliability.

## Probability uncertainty and ablations

Paired circular20-session block bootstrap, all instruments within a session kept together,2,000 replicates,seed1919:

- Brier corrected minus previous technical v2: +0.000091702;95% exploratory interval[-0.003746519,+0.003598656]. No improvement demonstrated.
- Brier corrected minus frozen asset-frequency reference: -0.005888304;95% exploratory interval[-0.008926594,-0.002791701]. Retrospective probability scoring improves against frequency on this corpus.
- Balanced-accuracy difference versus previous v2: about -0.414 percentage point; interval[-0.748,-0.134] points. Do not claim stronger directional detection.

| Predeclared outer ablation | Brier | Accuracy | Balanced accuracy |
|---|---:|---:|---:|
| AssetFrequency | 0.555644614 | 57.562% | 33.333% |
| StateScore | 0.555254144 | 57.550% | 33.381% |
| StateScoreAndRegime | 0.555657944 | 57.556% | 33.335% |
| Momentum | 0.549106737 | 57.538% | 33.369% |
| MomentumChange | 0.555509082 | 57.550% | 33.331% |

The fixed Momentum ablation happens to score better on the already observed outer period; adopting it after seeing this table would be post-selection. The published selected procedure retains its original inner-only decisions. Its AssetFrequency ablation differs slightly from the frozen old frequency comparator because the static warm-up shortens eligible fitting history and uses declared shrinkage.

## Independent numerical verification

An independent Python oracle reconstructed29 selected issued tables from raw observations and each exact asset cutoff: global, asset and cell class counts, normalized-return sums and second moments. It then independently reproduced probabilities, mean amplitudes and dispersions for all17,030 forecasts, including latest. The existing17,020 targets and score values were also paired exactly. JSON artifacts were reopened through the production model constructor before inference.

The arithmetic oracle verifies table construction and inference, not prospective accuracy or the selection algorithm from external market data. Separate inner/outer assertions verify selection chronology and prohibit future model use. Model/request protocol fingerprints bind target conventions and the static-feature configuration; artifact identity binds the table, training dataset, cutoffs and validation evidence.

## Interpretation and remaining limits

The correction repairs the state-to-forecast semantics and makes uncertainty/support explicit. It does not create information that the input indicators lack. Very common Stable outcomes and conditional means within the neutral band explain the predominance of neutral forecasts. Strong current trend and high technical coherence are not relabelled as evidence of a future threshold crossing.

The current release should remain a research baseline. A materially better directional model requires a newly predeclared hypothesis and future/out-of-time validation. No retuning of the current benchmark, certificate promotion, capital allocation, fee-adjusted trade backtest, or automatic trading is claimed. The initial scoped implementation supports a fingerprinted target/horizon supplied by the caller; other horizons need separately built labels and validation, not just a renamed option.

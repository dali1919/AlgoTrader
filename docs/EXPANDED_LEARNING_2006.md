# Expanded learning universe beginning in 2006

## Frozen experiment

The registered plan is in `research/expanded-learning-2006/`. The declared observation start is 2006-01-01. Prices beginning 2004-10-01 provide indicator warm-up only: pre-2006 decisions are excluded from feature snapshots and fitting/calibration/OOF observations. All available qualified history after the start is used; the fundamental history grid is frozen to `[0]` rather than selecting a rolling five-year window.

The universe is a fixed current large-cap convenience sample, with survivorship bias. It is not a reconstructed historical investable universe. Twenty US USD equities represent eight sectors. Financials and real estate remain excluded pending feature-semantics review; communication services are not represented.

| Role | Symbols |
| --- | --- |
| Development (12) | AAPL, XOM, MSFT, CVX, JNJ, PG, CAT, HD, ABT, PEP, HON, NEM |
| Previously examined external (6) | ABBV, KO, UNP, LOW, NEE, DUK |
| Newly introduced external (2) | IBM, APD |

MSFT, CVX, JNJ, PG, CAT and HD move explicitly from the former external population into development. Their earlier external results are not independent confirmation of this experiment. IBM/APD are held out from fitting, calibration, OOF stacking and parameter selection. They form a small additional external asset sample, not an extensive independent validation.

The declared universe does not imply full fundamental coverage for every issuer/date. Actual coverage and unavailable rows must be reported. ABBV's price series starts in 2013; no synthetic pre-listing prices are generated. Other collected prices cover the requested warm-up period. SEC XBRL financial data become available later than 2006; reporting-period dates are never substituted for actual filing availability. Technical and Macro can learn early history, including the 2008 period, while Fundamental and paired aggregation require real admissible financial data.

## Source capture and learning boundaries

`collect-expanded-learning.py` retains new long price captures and validates symbol/currency, OHLC, sessions, listing date and end coverage. Old 2016-only price series cannot pass the new coverage requirement. Existing SEC captures are reused only with verified checksums and original observation times. When a cache manifest is absent, official identity/facts are captured for each issuer. Raw captures, timestamps, hashes and the frozen universe are retained.

`collect-fundamental-research.py` now accepts an explicit macro observation start and a macro-only mode; legacy defaults retain their original URLs. Early 2006–2014 monthly ALFRED snapshots begin observations in 2004 to support lagged features at the first 2006 decisions. These are combined with existing 2015–2026 captures. No current revised FRED series is substituted for a historical vintage. The additional 324 snapshots all captured successfully; the combined corpus contains 750 snapshots and 90,262 native vintage rows.

`prepare-expanded-macro.py` verifies source checksums, exact vintage headers, monthly dates and actual capture times. It converts to `NativeMacroVintage[]` with the same conservative next-source-day availability rule as the C# parser. Earlier 65,458 native vintages retain identical values, source identities and timestamp instants. The mode remains HistoricalReconstruction because collection occurred after the research dates.

`FundamentalStudyRequest.ObservationStart` is optional for backward compatibility. It filters decisions after price indicators are computed, preserving warm-up. Technical fitting/calibration now use their own qualified price observations rather than requiring fundamental coverage. Fundamental fitting remains restricted to genuinely covered source rows. Paired OOF and evaluation comparisons retain the common population; missing Fundamental still appears as explicit Technical-only fallback evidence.

## Historical OOF preparation and final evaluation

Eight annual source folds, 2016–2023, are registered with `IsOofHistoryOnly=true`. They generate mature development-only expert OOF observations beginning in 2015. Together with the later folds these supply a longer chronological stacking history. Every source model's fitting and calibration precede its predictions, and labels reaching each fitting/calibration/test boundary are purged.

Historical preparation folds are excluded from the reported final metrics. The legacy learned-fusion, LightGBM meta comparison and Macro three-expert comparison all merge their qualified OOF history and skip evaluating preparation folds. The final five evaluation folds remain 2024H1–2026H1, preserving the previous medium-term test window and target definition.

The source campaign retains preparation predictions for native replay. Its summary excludes preparation folds. In the Macro experiment the first meta-model receives historical OOF evidence, not in-sample expert scores or external issuer outcomes. Two- and three-expert meta-models fit on identical covered OOF rows. The Macro outer-fold model remains frozen throughout its test. Model capacity, seeds, label thresholds, costs and calibration policies are frozen before opening expanded results. News/Sentiment remains excluded. No model promotion or trading execution is requested.

## Reproduction

```bash
python scripts/collect-expanded-learning.py research/expanded-learning-2006/universe.v1.json prior-data research/expanded-learning-2006/data
python scripts/collect-fundamental-research.py early-macro --start-year 2006 --end-year 2014 --observation-start 2004-01-01 --macro-only
python scripts/prepare-expanded-macro.py native-vintages.json early-macro retained-macro-corpus
```

Use the request template after binding its two data paths. The source campaign command is `study request.json new-base-output` using the existing Fundamental ML runner. Then run:

```text
macro-meta-study new-base-output native-vintages.json macro-options.v1.json meta-options.v1.json assets.v1.json new-meta-output
```

Keep all parameters and cohorts frozen. Use new output directories; retain unavailable dates rather than imputing data or silently lowering coverage requirements. The original experiment remains immutable in its previous evidence archive. The expanded source campaign is a new experiment with a broader universe, longer history, independent Technical coverage and historical stacking preparation; its differences cannot be attributed to the universe change alone.

## Verification and results

TDD covers the declared observation start and excluding OOF preparation folds from final metrics; both tests failed before the changes. Additional Python checks cover disjoint cohorts, warm-up, late listings, rejection of shortened histories, macro URL windows, provenance conversion and source tampering. The full local Fundamental/Ensemble/Macro suite and unchanged Technical suite are run, alongside native source compilation. Repository CI retains both blocking 80% coverage gates and full solution verification.

Expanded forecast results, module-specific date/issuer coverage, effective fitting dates and fresh versus previously examined external metrics are retained in the new evidence archive. Predictive improvement is not assumed from the larger dataset.

## Executed results

All thirteen source folds completed: 25,379 paired historical preparation forecasts and 9,951 paired final evaluation forecasts. The first final fold has 44,556 Technical fitting observations and 17,505 covered Fundamental fitting observations. Meta fitting grows from 9,383 rows/1,209 unique dates on 2024H1 to 13,630 rows/1,586 dates on 2026H1, starting in January 2015; all twelve development issuers occur in the meta fitting history. The previous experiment had 154–906 meta fitting rows.

On the common Macro-covered external population (2,865 rows):

| Model | Log loss | Brier | Accuracy |
| --- | ---: | ---: | ---: |
| Technical | 1.101555 | 0.666655 | 40.66% |
| Fundamental | 1.093168 | 0.662682 | 40.73% |
| Macro | 1.089622 | 0.661157 | 29.60% |
| Two experts | 1.092497 | 0.662516 | 38.22% |
| Three experts | 1.096110 | 0.664727 | 37.80% |

Three experts improve log loss 0.4943% versus Technical but deteriorate 0.3307% versus two experts. The date-block bootstrap interval for mean NLL improvement versus two is approximately [-0.01136,+0.00407], including zero. Development three-expert log loss is 1.085008 versus 1.089057 for two experts. More training evidence has not established incremental external superiority.

Coverage must be interpreted against the entire registered price population. Of 5,000 external price-test rows, 3,125 have Fundamental coverage and 2,865 have all three experts: end-to-end coverage is 57.3%. The 91.68% Macro figure is conditional on already having paired Technical/Fundamental coverage. APD, NEE and DUK have no fully covered final Fundamental rows under the unchanged six-feature profile. Their missing financial data are not imputed; the source campaign retains their Technical-only fallback evidence.

The newly introduced external pair IBM/APD therefore yields only IBM in the paired experiment: 573 fully covered rows out of 1,250 registered price rows. Its log losses are Technical 1.115468, two experts 1.100795 and three experts 1.109423. This is one issuer and cannot establish broad external generalization. Previously examined external paired issuers are ABBV, KO, UNP and LOW.

The independent analyzer checks native metrics, reports registered versus paired versus three-expert coverage, audits actual fitting rows/dates/symbols, and streams the large Fundamental snapshot file to report first/last genuine coverage by issuer. It also separates newly introduced externals from previously examined assets. All model and feature parameters remain unchanged after viewing these results. Decision: retain an inactive research candidate; do not promote based on dataset expansion alone.

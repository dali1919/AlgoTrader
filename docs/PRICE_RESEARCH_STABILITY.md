# Frozen equity/ETF price research reference

The current price module enters maintenance for the qualified research reference. [The machine-readable maintenance policy](certification/PRICE_RESEARCH_STABILITY.json) fixes its scope and the original market-only comparison protocol. This policy is a regression guard, not a new market-data certificate.

See the [stabilization execution report](certification/PRICE_STABILITY_REPORT.md) for the red/green evidence and independent replay.

| Boundary | Maintained reference |
| --- | --- |
| Basket | AAPL, XOM, SPY, QQQ, VGK, EWJ, EWH, SHY, TLT, GLD |
| Period | 1 January 2016–16 October 2026; 2,713 trading sessions per instrument |
| Prices | Daily USD; qualified Twelve Data prices with retained Yahoo comparison captures; retained Alpaca observations remain in the source corpus |
| Returns | ReinvestGrossAtEventClose-v1; gross dividends and splits; zero fees and taxes |
| Time semantics | HistoricalReconstruction, FixedExPostResearchBasket, CaptureTimeOnly |
| Comparison | lot6-market-baseline-v1; unchanged labels, features, quarterly folds, purge/embargo and fitting parameters |

The basket includes bond and gold ETFs. It does not qualify direct bonds, a direct index feed, historical index membership or a broader survivorship-free universe. The source remains a current-vintage retrospective reconstruction; its end-of-day decision timestamps are modelling conventions, not proof of historical receipt of vendor data or adjustment factors.

## Blocking controls

The retained-source loader accepts only the approved compressed and decoded corpus anchors. Updating a caller-supplied manifest cannot authorize a replacement corpus. This pins the native observations, corporate actions, calendar, instrument catalogs, Yahoo captures and reference package together. Case differences in hexadecimal checksums remain accepted.

`scripts/verify-price-research-stability.py` verifies the corpus, its manifest and all four issued certificate files against the retained hashes. After the baseline campaign it also checks the entire captured protocol against the approved market-only comparator and writes `price-stability.json` into the campaign evidence. Missing or changed inputs fail the gate. The Research baseline acceptance workflow runs these controls on pull requests alongside the independent numerical replay. General CI runs the Python mutation tests; certification tests exercise the actual corpus, replacement anchors and byte corruption.

Run from the repository root:

```sh
python3 scripts/verify-price-research-stability.py
python3 -m unittest discover -s scripts/tests -p test_price_research_stability.py -v
dotnet test tests/Certification/AlgoTrader.Tests.DataCertification --filter FullyQualifiedName~ResearchBaselineSourceTests
# After executing the baseline into a fresh directory:
python3 scripts/verify-research-baseline.py --output TestResults/ResearchBaseline
python3 scripts/verify-price-research-stability.py --output TestResults/ResearchBaseline
```

## Maintenance and future changes

Price fixes require a reproducible failing case, the correction, passing financial/integrity regressions and independent replay of affected returns, labels and scores. Preserve original inputs and issued certificates; publish new execution evidence with its source revision and limitations. A policy update requires explicit review with supporting execution evidence. A green checksum guard alone does not certify financial correctness.

New instruments, earlier history, new captures, providers, conventions or model parameters require a separately versioned dataset/protocol and qualification. Preserve this reference and its negative learning result for comparison. Current configurable collection services are not restricted by the research-reference lock; newly collected data do not inherit this reference's qualification.

For the macro increment, retain the market-only comparator and compare on identical eligible evaluation rows and labels. Archive any reduced common sample and rerun both arms on that sample. Do not reuse changed labels, folds or fitting settings under the frozen protocol identifier. Prospective validation and predictive improvement remain separate decisions.

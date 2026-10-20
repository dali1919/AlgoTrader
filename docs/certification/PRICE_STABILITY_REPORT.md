# Equity/ETF price-reference stabilization — execution report

Date: 20 October 2026. Scope: maintenance of the existing qualified daily USD reference, 1 January 2016–16 October 2026, ten instruments. See [maintenance policy](../PRICE_RESEARCH_STABILITY.md) and [machine-readable anchors](PRICE_RESEARCH_STABILITY.json).

## Decision

Local controls executed: FrozenPriceReferenceUnchanged. The approved corpus and four issued certificates remain byte-for-byte unchanged. This report records added regression controls and their execution; it neither replaces nor extends an issued certificate. PredictiveValidation remains NotEstablished.

The retained-source loader now rejects replacement trust anchors even when a caller supplies internally consistent new hashes. The maintenance CI gate preserves the corpus, manifest, issued certificates and complete market-only experiment protocol. Routine collection configuration remains independent of this research reference.

## Executed evidence

Receipts are under [evidence/price-stability](evidence/price-stability/).

| Check | Result | Receipt |
| --- | --- | --- |
| Before correction: recompressed corpus with matching new hashes, with/without decoded whitespace change | Both replacement cases were wrongly accepted; two meaningful test failures; original-corpus control passed | retained-source-red.xml |
| After correction: replacement cases, approved corpus, exact basket/session bounds, original-byte corruption, incorrect anchors and unavailable reference knowledge | 3 NUnit cases pass | retained-source-green.xml |
| Python policy regressions, including resealed corpus/manifest, missing inputs, all four certificates and protocol/fold drift | 220 total policy tests pass, including 6 new tests | python-tests.log |
| Existing full unit suite | 327 cases pass; zero failures/skips | unit-green.log |
| Fresh market-only training and independent Decimal replay | 26,180 labels, 28 models and 17,020 prediction probabilities verified | independent-replay.json |
| Exact price/protocol preservation | Corpus, manifest, certificates and complete captured protocol pass | price-stability.json |

The fresh complete report equals the previous report byte-for-byte: SHA-256 `669d950f770269ca99a07daaf7461416018b7c0463b248b9216b123f7c49c513`. Model Brier remains 0.0329567670, compared with 0.0326468320 for global prevalence. No fitting parameter, feature, label or fold was tuned in response to the observed result.

The runtime and affected certification assembly compiled through the .NET 8.0.422 SDK Roslyn compiler with warnings as errors. NUnitLite executed the local C# checks; targeted whitespace verification passed. Standard local `dotnet build` failed (exit 1) without diagnostic errors, and `dotnet test` aborted in Process.GetStat/StartTime before test discovery. Their raw output is retained as local-build.log and local-dotnet-test.log. These attempts are not counted as successful standard builds/tests. The PR's GitHub Actions results provide the standard builds, analyzers, complete integration/certification suites and both unchanged 80% coverage gates for the published revision.

## Remaining boundaries

HistoricalReconstruction and current-vintage factor knowledge remain explicit. This work does not establish historical-as-known availability, a broader universe, pre-2008 coverage or a predictive advantage. Extensions require separate versioning, qualification and evidence while preserving this comparison reference. Macro comparisons must evaluate both arms on the same eligible rows and labels.

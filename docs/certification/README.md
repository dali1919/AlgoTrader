# Data qualification status

Lots 1–4 are integrated in master as of 19 October 2026 (merge `dd15b054f52c630d2e7fd032236c79ba6dae8d84`). Lot 5 is implemented and qualified on PR #36 source `d4e4d192de7d6fb2b79bf4a048d8a5b5040dfafd`; the PR remains separate from the merge decision. The original Lot 2 evidence retains its identity, while the [issued Quant Research data dossier](LOT5_RESEARCH_DATA.md) binds the combined executable source and current execution receipts.

## Decisions

| Qualification | Decision | What it establishes |
| --- | --- | --- |
| Lot 1 certification foundation | Completed | Explicit requirements, source/schema audit, test/proof mapping and owned follow-ups |
| Lot 2 reference scope | `CertifiedForDeclaredReferenceScope`; `ScopedReleaseEligible=true` | Fixed-basket current-vintage historical reconstruction and the tested Windows reference deployment |
| Global Lot 2 | `GlobalLot2Certified=false` | The separate 44-requirement global gate is not satisfied |
| Lot 3 temporal safety | `CertifiedForDeclaredTemporalSafetyScope` | Declared reconstruction-safety controls; PR #35 merged |
| Lot 4 operational reference | `CertifiedForDeclaredReferenceScope` | Exercised API/storage/replay/recovery controls; PR #34 merged |
| Lot 5 research data | Issued `CertifiedForDeclaredResearchDataScope`; `ScopedDataBacktestReady=true` | Frozen dataset transport, purge/embargo, independent ten-asset/four-window replay and composed scoped decision |
| Full Data Backtest-Ready release | `FullGlobalReleaseEligible=false` | No certification of the entire data module or every later campaign |

The issued scoped certificate already supports the declared retrospective R&D use with retained free-provider captures. No new R&D standard, relabelled global verdict or repeat of accepted evidence collection is needed.

## Current combined qualification evidence

The qualified executable source is `d4e4d192de7d6fb2b79bf4a048d8a5b5040dfafd`. All 13 executions pass: six `push` and seven `pull_request` workflows, including both Windows campaigns. Both main runs actually issue the Lot 5 certificate and retain the generated artifact.

| Check | Verified result |
| --- | --- |
| Clean builds | Release and Debug, warnings treated as errors |
| NUnit | 1,236 passed, zero failed/skipped: 1,206 coverage-tracked plus 30 architecture cases |
| Python | 202 passed |
| Global C# line coverage | 12,688/13,823 (91.8%); blocking minimum 80% |
| Changed C# line coverage | 67/67 (100%); blocking minimum 80% |
| Temporal qualification | 43 mandatory methods; inherited Lot 3 scope retained |
| Operational qualification | 32 requirements accounted for, 33 mandatory methods; inherited Lot 4 scope retained |
| Research-data qualification | 18 requirements accounted for, 21 mandatory methods, 54,260 independently compared series points and forty frozen asset/window identities |
| Portable archive | Independent envelope/source/feature/label validation after fresh isolated SQLite replay |

- [Push CI](https://github.com/dali1919/AlgoTrader/actions/runs/39312795147) and [pull-request CI](https://github.com/dali1919/AlgoTrader/actions/runs/39312804044).
- [Issued dossier artifact](https://github.com/dali1919/AlgoTrader/actions/runs/39312795147/artifacts/12216977936), ZIP SHA-256 `87de096b838d9000d9836b8ab837cb74b897a196906c4473febb1dbebc5fac45`.
- The downloaded artifact was independently checked against the source fingerprint, recomputed market/window oracle and decoded portable archive. See [Lot 5 reproduction and boundaries](LOT5_RESEARCH_DATA.md).

These are combined source results, not an assertion that every original global requirement passed. `GlobalLot3Certified`, `GlobalLot4Certified`, `GlobalLot5Certified`, `FullGlobalReleaseEligible` and `ExecutionReady` remain false. Documentation-only changes preserve the distinction between the identified executable proof and the later documentation commit.

## Lot 1: accepted foundation

[Closure](LOT1_CLOSURE.md) and [baseline](LOT1_BASELINE.md) record 124 explicit requirements across 14 campaigns, the source/schema audit, retained executions and a traceable follow-up register. At closure, 70 requirements were VerifiedOffline, eight Partial, 12 NotRun and 34 Gap, producing 54 follow-ups including 32 P0 entries.

Those are the Lot 1 baseline dispositions. They are not a current aggregate count after Lot 2, and completion does not imply 124 financial requirements passed. The closure retained 72 certification cases, 97 additional regression instances and 19 Python tests; later complete CI is reported separately below. The canonical specification, [matrix](LOT1_TRACEABILITY.csv), [audit](SOURCE_SCHEMA_AUDIT.md) and [gap register](LOT1_GAPS.json) retain their original evidence identities.

## Lot 2: accepted R&D reference scope

Contract: [LOT2_REFERENCE_CERTIFICATION.json](LOT2_REFERENCE_CERTIFICATION.json).

- Fixed ex-post basket: AAPL, XOM, SPY, QQQ, VGK, EWJ, EWH, SHY, TLT, GLD.
- Daily USD data, 2016-01-01 through 2026-10-16, `HistoricalReconstruction`.
- Current retained captures; factor knowledge is `CaptureTimeOnly`.
- Twelve Data primary raw-close rule corroborated by independent retained Yahoo captures after split-basis normalization; Alpaca consolidated close remains a distinct diagnostic.
- 27,130 accepted closes; all 933 original differences adjudicated under this rule; one off-session EWJ row remains quarantined.
- Production .NET split-only and gross event-close reinvestment arithmetic checked independently in Python across 54,240 intervals. Gross reinvestment excludes taxes/fees and foreign-currency cash.
- 54,260 actual native observations reimported and verified. Original observations/captures and hashes remain retained.

The isolated Windows Server 2022 reference deployment inventories seven databases and retained external inputs, uses WAL for market storage on a local single-machine filesystem, backs up/restores them, restarts four actual business APIs and performs authenticated native reads. Three committed probe writes survive forced termination. Controlled corruption is rejected and original damaged files are preserved.

The contract allows backup age up to 900 seconds and recovery including startup/native verification up to 300 seconds. The accepted measured recovery was 15.9988112 seconds. These budgets and receipts apply to this deployment, not every installation.

## Certificate and execution evidence

Certificate ID: `Lot2-HistoricalReconstruction-FixedBasket-CurrentVintage-v1`.

| Evidence | Accepted execution |
| --- | --- |
| Source PR head | `b79e13dcfd9ff380c3650c5951b1988a0f093afd` |
| Windows tested merge commit | `c214439955f8d58ee59b65f850a84fa1bbcd8aaa` |
| Windows workflow | [39229664145](https://github.com/dali1919/AlgoTrader/actions/runs/39229664145) |
| Full CI | [39229664101](https://github.com/dali1919/AlgoTrader/actions/runs/39229664101) |
| Complete certificate/evidence package | [lot2-reference-deployment-certificate](https://github.com/dali1919/AlgoTrader/actions/runs/39229664145/artifacts/12176033597) |
| Package SHA-256 | `0f4e4f7b77ed18559c203aa3972bfae589c9d7634eb4b4fe677bb345c658e7e0` |

All six workflows passed on the accepted source. Full CI passed 1,157 NUnit cases across ten projects, including 249 certification and 566 integration cases; 157 Python tests passed on Linux and Windows. Global C# coverage was 12,583/13,724 lines (91.7%); changed-source coverage was 475/487 (97.5%). The two 80% gates remain blocking. Counts apply to that execution and are not a fresh run of subsequent documentation edits.

The artifact has 90-day retention (scheduled expiry 17 January 2027). Archive the complete downloaded package for longer retention; a workflow link is not permanent evidence storage. See [reproduction](LOT2_REFERENCE_CERTIFICATE.md).

## Boundaries and remaining qualification

The fixed basket has ex-post selection bias. It does not establish historical index composition, a survivorship-free universe or complete listing/delisting histories. Current captures do not prove historically observed factor vintages. Vendor corroboration does not establish complete original issuer/exchange publication coverage.

The nonmarket stores in the recovery reference start empty. Real macro, filing, news and documentary corpus qualification is separate. The certificate does not establish the earlier corruption's root cause, recovery of the user's unobserved installation, high availability, model predictive quality, profitability or live trading safety.

For Phase A, use the declared reconstruction scope and retain these limits. For Phase B, qualify every input's historical availability, including macro revisions, documents, labels and training boundaries; the market certificate alone cannot establish leakage-free predictive evaluation.

The global [44-requirement assessment](LOT2_INTEGRITY.md) and [ten operational evidence contracts](LOT2_QUALIFICATION.md) remain separate. Their strict/global open dispositions must not be presented as reasons to repeat the accepted scoped campaign. Lots 3–5 preserve those exclusions. The final dossier qualifies only the declared research-data scope; broader certification requires evidence for its intended use.

## Reading earlier reports

Earlier acquisition, supplier, discrepancy and readiness reports describe intermediate stages. Their `NotCertified` decisions remain valid for their global or historical context. The Yahoo reference increment supersedes the earlier absence of an accepted raw-price reference; the successful Windows campaign supersedes the earlier absence of reference-deployment recovery evidence. Neither change grants the global certificate.

Generated Lot 1/Lot 2 reports, canonical JSON, original raw bytes, historical execution logs and hash-bound manifests are preserved. New status documentation links those records rather than rewriting their verdicts or evidence.

## Additional Quant QA controls

See the [Lots 3–4 P0/P1 supplement](QUANT_SUPPLEMENT_REPORT.md) for requirement-level scenarios, execution evidence and explicit remaining gaps. These controls do not promote historical certificates or global certification.

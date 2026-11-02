# Retained 37-candidate debt scope audit — 2 November 2026

## Decision

Do not enable a general `LongTermDebt + ShortTermBorrowings` substitution. A native candidate replay suggested 2,200 additional complete issuer/sessions from 2014, but filing review invalidated that interpretation. It is **rejected coverage**, not accepted capacity. GE HealthCare includes current long-term maturities in its short-term borrowing line; Best Buy's reported long-term total includes lease obligations. Standard taxonomy names alone do not establish disjoint components or the intended lease boundary.

The implemented fallback requires explicitly reviewed accessions and remains disabled by default. The retained input checksum, issuer CIK, exact period/accession grouping, instant USD context, conservative filing availability and observation cutoff still apply. Missing short-term borrowings remain unknown. Commercial paper, fair values and debt-and-lease aggregates are not substitutes. Complete existing component calculations remain unchanged; this compatibility guarantee is **not** a financial endorsement of those calculations.

## Measured scope and accepted result

Baseline commit: `79418221a1e08be51ad3f3d70e83664b788dd3d2`. Replayed the existing native parser/builder on the same 37 retained SEC captures and 5,490 decision sessions. All 203,130 issuer/session records reproduce retained completeness, ratio values and interval-start snapshot identities exactly. The new default policy also reproduces that baseline exactly.

The fixed 2014-01-02 through 2026-10-28 grid contains 3,225 sessions and 119,325 issuer/sessions. It includes dates before some securities existed and is not a historical investable-universe denominator.

| Measure | Baseline | Explicit reviewed policy |
| --- | ---: | ---: |
| Complete nine-ratio issuer/sessions | 54,952 | 55,031 |
| Only DebtToAssets missing | 45,317 | 45,238 |
| Median complete names per session | 17 | 17 |
| Complete names on final session | 14 | 14 |
| Prepared historical technical/fundamental decision-key capacity | 63,191 | 63,270 |
| New forecasts / newly admitted securities | 0 / 0 | 0 / 0 |

The **79 additional complete observations** are HSY, 2019-10-28 through 2020-02-20, under accession `0000047111-19-000059`. The filing reconciles current debt of USD 352,954,000 plus noncurrent debt of USD 2,892,296,000 to the carrying total USD 3,245,250,000; short-term debt of USD 1,275,430,000 is separately reported. The resulting debt numerator is USD 4,520,680,000. Use the carrying-value column, not fair value. See the [carrying-value table](https://www.sec.gov/Archives/edgar/data/47111/000004711119000059/R33.htm) and [balance sheet](https://www.sec.gov/Archives/edgar/data/47111/000004711119000059/R4.htm).

Nine additional HSY filings from 2013–2015 were reviewed and recorded, including disclosed rounding; their debt repairs do not recover otherwise complete nine-ratio rows. Other missing factors remain binding. The registry is [reviewed-debt-totals.json](reviewed-debt-totals.json), bound to the retained HSY source checksum. Approval is accession-specific, not issuer-wide authorization for future filings.

The joint-capacity calculation intersects complete native fundamental intervals with the retained event-separated technical decision support, preserving the 219-bar warmup per segment. Its baseline reproduces **all 63,191 previously prepared keys**, with no duplicates. This is a date-key capacity diagnostic, not a new numeric dataset export or training admission. No return or model metric was used to select repairs.

No previously known ratio value or previously complete snapshot identity changes in the reviewed replay. No complete session is lost. All original captures, forecasts, models, labels and measurement-closure artifacts remain unchanged.

## Material unresolved finding: complete can still be wrong

For GEHC's 2023-12-31 balance in accession `0001932393-24-000034`, retained facts report current long-term debt USD 1,002m, noncurrent debt USD 8,436m and short-term borrowings USD 1,006m. The existing component formula yields USD 10,444m. The issuer's borrowing disclosure totals USD 9,442m because the short-term line already contains USD 1,002m of current long-term maturities. This is an inherited financial overlap, not merely missing data. The [2024 quarterly table](https://www.sec.gov/Archives/edgar/data/1932393/000193239324000034/R35.htm) explicitly describes that inclusion; the [annual table](https://www.sec.gov/Archives/edgar/data/1932393/000193239325000005/R41.htm) corroborates it.

The opt-in total fallback does not repair or endorse existing full-component GEHC values. **Block GEHC from a new research admission until its actual filing/period-specific debt rule is qualified and replayed.** No new study or admission is executed by this change. Existing exploratory results retain their historical identity, with this newly identified limitation; they must not be relabelled as financially requalified.

For BBY, the [2014 debt note](https://www.sec.gov/Archives/edgar/data/764478/000076447814000011/R32.htm) includes USD 95m of financing leases and USD 63m of capital leases in the USD 1,657m long-term total. Its fallback is not approved. Lease-inclusive and lease-exclusive leverage require an explicit consistent definition; mixing them to increase coverage is unacceptable.

All 37 sources received inventory and native completeness replay. Filing-level semantic review covers the declared HSY accessions and these counterexamples; it is **not** a line-by-line accounting certification of every filing for all 37 issuers. Preserve that distinction in subsequent research.

## Reproduce and consume the review

Use the original private retained diagnostic dossier, including `scope39-inputs-portable.json`, raw captures, `source-segments.json`, calendar and original intervals. Exclude ETR and PCG to retain the original 37. Preserve every source SHA-256 and original `observedAt`; resolve only filesystem paths.

Run the existing fundamental coverage runner with new output files, first on the baseline commit, then on this source without any review field, then with an input copy whose HSY entry includes `reviewedDebtTotalAccessions` from the registry. Before constructing that copy, require its CIK and source SHA-256 to equal the registry; reject an unsupported capture. Pass only the reviewed accession strings, never a wildcard. The runner continues to validate the actual raw input checksum.

```bash
dotnet build research/fundamental-qualification/Runner/FundamentalCoverage.Runner.csproj -c Release --warnaserror
dotnet test tests/Unit/AlgoTrader.Fundamental.ML.Tests/AlgoTrader.Fundamental.ML.Tests.csproj -c Release
dotnet research/fundamental-qualification/Runner/bin/Release/net8.0/FundamentalCoverage.Runner.dll \
  reviewed-inputs37.json sessions.json new-reviewed-intervals.jsonl
```

The private evidence package retains the comparison script, exact run inputs/output intervals, per-issuer CSV, raw-tag inventory, input/output hashes and local test receipts. Source code remains Git-owned. The current-source migration checksum is updated explicitly; historical archived producer bytes and receipts are untouched.

## Validation and remaining acceptance work

- TDD: four missing-total failures before the initial implementation; a further failing overlap test before adding the explicit-review guard.
- Local affected source project and isolated NUnit build passed with warnings treated as errors; **59 source/identity/income/debt NUnit cases passed** via NUnitLite, including 26 new debt cases.
- **Eight interval controls and six frozen-source migration tests passed**. Frozen/current producer hash verification passed.
- Native real-capture replay and the exhaustive comparisons above passed. Local VSTest/MSBuild subprocess discovery encountered the workspace PID/proc namespace mismatch; use retained build/test receipts to distinguish successful isolated checks from attempted full project runs. The research runner was also compiled directly with the .NET 8 C# compiler and executed against real retained inputs. Full repository build, NUnit discovery and both unchanged 80% production coverage gates remain the PR CI checks; local component results do not establish global coverage.

Before a new model comparison or universe pilot: review overlapping definitions among already complete observations, qualify GEHC or exclude it explicitly with reported impact, and acquire filing-instance/context/calculation evidence where CompanyFacts omits the required disaggregation. Then replay the full numeric dataset and freeze a new input identity. Prioritize missing short-term components and lease-boundary changes; do not substitute zeros or remove DebtToAssets. Only after those gates should the planned 25–50 additional-issuer pilot measure marginal eligible names, sector concentration and effective independent support. No new reliability or predictive advantage is claimed here.

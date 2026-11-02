# Generic debt qualification — interrupted implementation checkpoint

**WIP, not ready to merge or use for a new study.** This branch preserves the recovered core implementation after the execution environment became unavailable on 2 November 2026. PR #68 remains unchanged at 6da50c3b6a679f2750766c7557765c8425c24da7. Its earlier successful CI does not validate this checkpoint.

## Requested acceptance

Correct GEHC's current-maturity double count and use one accounting rule for all issuers and project entry points. Qualify or explicitly quarantine every affected case before a new model study. Do not replace absent debt with zero, impute unqualified debt, weaken freshness, alter old models or run a new study.

## Recovered implementation

- Resolve the reported debt partition from retained SEC balance-sheet calculation networks, not a ticker branch or a configured sum of tag names.
- Select disjoint reported components, excluding note-level maturities already contained in a current balance-sheet aggregate.
- Keep XBRL 2.1 and Calculation 1.1 networks separate. Handle prohibited/highest-priority arcs and reject conflicting/cyclic/overlapping partitions.
- Bind issuer, accession, bytes/checksums, URL, period, entity, currency and observation time. Reject external XML entities.
- Read consolidated instant USD facts from XBRL instances; exclude subsidiary/dimensional contexts. Use source-declared decimals for rounded numeric reconciliations. A CompanyFacts-only binding uses exact arithmetic.
- Decompose mixed debt/lease aggregates only when the network proves their children. Unknown monetary custom leaves and unproven scopes remain quarantined.
- Unbound non-debt captions do not provide a numerical value. Their presence produces an explicit partial-binding warning; qualification concerns the reported debt partition, not certification of the whole statement. No residual debt or absent monetary value is inferred.
- Publish binary DebtQualification markers for both accepted and rejected filing/periods. A newer rejection prevents reuse of an older accepted debt.
- CorporateFeatureBuilder and HasQualifiedDebt require matching debt qualification/provenance. The latter also checks the actual debt/assets ratio.
- Preprocessing/training guards reject selected unqualified debt rather than imputing it.

## Executions observed before the outage

These observations concern the pre-outage development files. The recovered checkpoint has not been recompiled/retested after reconstruction.

- Initial TDD: three financial tests failed against the former implementation (unproven sum, legacy debt, revoked qualification).
- The later targeted native NUnit suite reached 107 passed, zero failed. A subsequent full-project .NET build succeeded; local VSTest execution then failed inside TestEngine.ShouldRunInProcess, before assertions.
- Native retained-source GEHC replay qualified 30 filing/period pairs from 15 retained filings without an issuer-specific rule.
- For 2023-12-31 in accession 0001932393-24-000034: reported noncurrent debt USD 8,436m plus the current borrowing aggregate USD 1,006m gives USD 9,442m. The old formula added current maturities USD 1,002m again and yielded USD 10,444m.
- For 2024-03-31 in that accession: the qualified numerator was USD 9,255m.
- The native receipts explicitly warned of unbound non-debt captions (commitments and dimensioned other current liabilities). They did not claim complete numeric binding of all liabilities.
- The original diagnostic captures remain in Library dossier libfile_d996582ead808191ba3a2d2bf437fd56. The new 37-company filing collection/replay was interrupted. Its full evidence and final coverage totals have not been delivered.

Primary GEHC accounting reference:
https://www.sec.gov/Archives/edgar/data/1932393/000193239324000034/R35.htm

## Remaining work before acceptance

1. Restore a usable execution environment and materialize/verify the original 37-candidate raw inputs.
2. Recover/recreate the remaining collection adapter, runner/consumer wiring and complete generic regression tests from the implementation session. The checkpoint contains the recovered core and initial regression cases, not every pre-outage edit.
3. Retain calculation XML and XBRL instances for each accession with exact source hashes and observedAt. The collector must reuse verified captures, preserve failures and respect the SEC rate limit. The pre-outage collector used at most four requests/sec per process.
4. Replace superseded accession-only debt tests and add real isolated file-loader, context/unit, rounding, duplicate fact, mixed lease, disjoint/overlap and ambiguous-network controls. Preserve stronger old identity/temporal assertions.
5. Complete all consumers: FundamentalComparisonStudy, native CorporateStudy, new-panel replay and coverage runner. Include proof-manifest identity in source cache keys.
6. Enforce the same no-imputation rule in all native research transforms and flat Scope37 input admission. Flat prepared rows need a policy/proof identity from the qualified native interval producer; old numeric v2 rows must not become newly admissible merely because they are nonmissing. Preserve original artifacts for historical verification.
7. Update frozen/current source migration fingerprints and archive the original FundamentalFeatureSnapshot source before registering its method-only extension. Do not overwrite old producer archives/receipts. Existing migration fingerprints deliberately do not certify this WIP.
8. Rebuild and run focused and complete affected tests; verify formatting and unchanged blocking global/changed-production C# coverage gates at 80%. Address significant-precision accuracy and bounded arithmetic edge cases. Revalidate recovered bytes.
9. Replay all 37 on the original calendar: prove other eight ratio values unchanged; list every changed debt value, accepted/rejected period, reason and effect on complete/joint support. Reduced coverage is an acceptable quality finding and must not be hidden.
10. Deliver the French report and durable raw/new replay evidence, update PR #68 once after local checks, and inspect full CI. Merge is a separate decision.

No new predictive experiment, training campaign or production activation is authorized by this checkpoint.

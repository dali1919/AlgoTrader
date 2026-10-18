> Historical increment record. The completed specification/audit baseline and current disposition are in LOT1_CLOSURE.md and LOT1_TRACEABILITY.csv.

# Lot 1 execution — 2026-10-18

Source commit: `404b79c37d588e0f3a23825a51cdb5bed71e968b` (master snapshot retrieved through GitHub). No Git working-copy history was imported. All imported production source blobs were checked against their Git object hashes; no production behavior change was made.

Environment: Ubuntu 24.04, .NET SDK 8.0.426, runtime 8.0.32, NUnit/NUnitLite 3.14.0.

| Check | Observed outcome |
| --- | --- |
| Dependency restore for certification project | Succeeded |
| Release build of certification project with warnings as errors | Succeeded; 0 warnings; 0 errors |
| Release solution build using SDK MSBuild entry point | Succeeded; 0 warnings; 0 errors |
| Certification assembly through NUnitLite | 36 passed; 0 failed; 0 skipped |
| Acceptance subset within certification | 33 test instances; 19 distinct LC scenarios |
| Original catalogue checks within certification | 3 passed |
| Existing integration regression subset through NUnitLite | 43 passed; 0 failed; 0 skipped |
| VSTest / standard dotnet test | Runner initialization failed before assertions; not a successful run |
| Full existing test suite and global coverage gates | Not executed/qualified in this increment |

The 43 existing regression cases are from `StoredMarketRevisionSelectionTests`, `AdjustedClosePersistenceTests` and `PartialCalendarRegressionTests`. They are a targeted subset, not the entire repository suite.

## Runner environment limitation

Standard CLI invocations intermittently failed retrieving process start time (`System.Diagnostics.Process.GetStat`); VSTest failed initializing its platform/test host in this isolated process environment. The SDK MSBuild entry point and an in-process NUnitLite runner allowed the actual compiled NUnit test assemblies to execute without modifying assertions, production code or coverage gates. NUnit XML and console logs are included. There is no successful TRX result and no claim that VSTest passed.

The SDK installer also reported ownership-preservation errors while extracting. The SDK subsequently ran, restored dependencies, and compiled the complete solution; these are the observed verification outcomes.

NUnitLite is a temporary execution tool, not a production or certification-project dependency. For a normal .NET environment, use the standard project commands in `LOT1_IMPLEMENTATION.md`. For the alternate runner, create a net8.0 console app referencing the certification project plus `NUnitLite` 3.14.0, and execute:

```csharp
using NUnitLite;
return new AutoRun(typeof(AlgoTrader.Tests.DataCertification.Tests.MarketPointInTimeCertificationTests).Assembly).Execute(args);
```

Use `--workers=0 --result=lot1.nunit.xml`. For the existing regression assembly, reference its project and use `typeof(AlgoTrader.IntegrationTests.StoredMarketRevisionSelectionTests).Assembly` with the exact class filter in `existing-regression.log`.

## Evidence

Raw build and runner logs are supplied in the downloadable Lot 1 archive; compact NUnit evidence is also committed below.

- `artifacts/data-certification/build.log`: certification Release build.
- `artifacts/data-certification/solution-build.log`: solution Release build.
- `evidence/lot1/lot1.nunit.xml`: all 36 certification test outcomes.
- `evidence/lot1/existing-regression.nunit.xml`: all 43 existing regression outcomes.
- `evidence/lot1/traceability-results.csv`: scenario to executed-case mapping.
- `evidence/lot1/summary.json`: machine-readable results.
- `fixture-manifest.json`: synthetic fixture definitions and test-source SHA256 hashes.
- `source-blob-hashes.json`: pinned repository blob identities.

## Decision

**Lot 1 started and locally verified for the implemented scope. Data Backtest-Ready certification is not granted.** The original 124 generic DBR inventory rows remain NotRun; LC evidence does not certify a whole campaign. No live providers, real price truth, global coverage, complete PIT corpus, survival-bias controls or crash/restore acceptance are claimed.

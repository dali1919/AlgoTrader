> Historical preparation note. Its environment blockers have since been investigated; see LOT1_EXECUTION.md for the current observed results.

# Data Backtest-Ready — Lot 1 baseline (2026-10-18)

## Scope and evidence status
This is a preliminary repository-document review, not a source-code audit or executed certification. The local runtime does not contain the AlgoTrader checkout or the .NET SDK. The NUnit project and catalog were created as a portable integration patch, but no build/test was executed. No certification case is marked passed.

## Verified repository artifacts (GitHub default branch, reviewed via connector)
- `AGENTS.md`: .NET 8, NUnit, TDD, 80% global/changed-source coverage gates, naming and isolation requirements.
- `tests/Integration/AlgoTrader.IntegrationTests/AlgoTrader.IntegrationTests.csproj`: NUnit 3.14.0, Microsoft.NET.Test.Sdk 17.8.0, NUnit3TestAdapter 4.5.0, coverlet 6.0.0; tests split under tests/Integration and tests/Unit.
- `docs/OPTIONAL_ADJUSTED_CLOSE.md`: optional AdjustedClose + basis, paired fields, existing Close remains unchanged, no certified adjustment vintages, no automatic raw/adjusted pairing.
- `docs/DATA_QA_STORAGE_RECOVERY_COUNTS.md`: atomic inserted/updated/unchanged/affected counters, crash rollback tests, known SQLite physical-corruption origin unproven.
- `docs/INDUSTRIAL_ARCHITECTURE.md`: independent business APIs, specialist stores, strict-observed-as-of for market data only; does not claim all research sources PIT-safe.
- PR #28: partial market calendars and quarantine, reported 838 tests.
- PR #29: integrity preflight and corruption rejection, reported 846 tests.
- PR #30: hot-journal recovery and precise counters, reported 852 tests.
- PR #31: optional adjusted close, reported 883 local tests.
These are prior author-reported validations, not fresh evidence for the certification candidate.

## Lot 1 traceability coverage
Catalog has 124 requirements, grouped in 14 campaigns. All statuses start NotRun and existing evidence is Unmapped pending inspection of full code, tests and CI logs. Campaign-level candidate artifacts are recorded in `TRACEABILITY_BASELINE.csv`.

## Preliminary gaps / release blockers to investigate
- GAP-01 (P0): adjustment vintage and point-in-time treatment of historical corporate actions is not certified (AdjustedClose documentation).
- GAP-02 (P0): all-source (macro + documents + market) consistent PIT availability is not proven (architecture documentation).
- GAP-03 (P0): independent historical instrument universe, delistings, proxy identity and survivorship checks require evidence.
- GAP-04 (P0): financial cross-provider reconciliation and explicit raw/adjusted semantics need independent qualification.
- GAP-05 (P0): reproducible research dataset manifest / historical source-version freeze must be demonstrated end-to-end.
- GAP-06 (P1): physical corruption root cause remains unproven; operational restore/backup acceptance needed.
- GAP-07 (P1): live source authentication, quotas, outages and incomplete coverage need bounded qualification.

## Next implementation actions
1. Obtain full repository checkout at a pinned commit, record commit SHA, branch, build environment, schema versions and CI run IDs.
2. Inspect solution/project graph, provider adapters, native revisions, archive and macro schemas, API contracts, all NUnit fixtures and workflow gates.
3. Map each DBR case to an existing test by file/method and link immutable run evidence; retain NotRun if no direct evidence.
4. Implement missing red tests starting with PIT leakage, adjusted-price conventions, source-version provenance, universe membership and provider conflicts.
5. Run `dotnet restore`, `dotnet build -warnaserror`, `dotnet test` and offline fixture acceptance in an isolated database; publish machine-readable artifacts.

## Integration instructions
Copy `tests/Certification/AlgoTrader.Tests.DataCertification` into the repository and add its `.csproj` to the actual `.sln`/`.slnx` with `dotnet sln <solution> add <project>`. Do not change the existing CI coverage gates. Tests in this Lot 1 package validate catalog structure only, not market data quality.

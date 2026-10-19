# Lots 3–4 Quant QA supplement

Baseline: merged master `59a74112aab79138cc9355bd95c4c815f65b6f38` (19 October 2026). This report supplements the accepted R&D reconstruction scope. It does not replace or promote an issued certificate. The four retained certificate JSON files are bound by `QUANT_SUPPLEMENT_BASELINE.json`; the qualification script rejects changed bytes.

## Acceptance and traceability

All tests are in `tests/Certification/AlgoTrader.Tests.DataCertification`, category `QuantSupplement`. External HTTP boundaries use deterministic handlers; persistence uses real isolated SQLite databases. Synthetic references below are authored acceptance oracles, not independently acquired historical observations.

| Priority | Requirement | Added scenario / fixture | Qualification boundary |
|---|---|---|---|
| P0 | DBR-033 | `MacroReferenceSupplementTests`: persisted FEDFUNDS/UNRATE revisions, percent versus percentage-point changes, CPI index/YoY arithmetic, missing months, unsupported quarterly frequency | Synthetic reference controls; authoritative real-series profile/corpus qualification remains open |
| P0 | DBR-034 | ALFRED date-only parser → immutable SQLite store → cutoff checks before eligibility and before/at actual capture | Conservative eligibility is not the provider publication/accessibility instant; remains partial |
| P0 | DBR-044 | `MultilingualExtractionSupplementTests`: manually annotated English, French, German, Arabic and Japanese HTML; exact normalized text and raw UTF-8 bytes, financial numbers, punctuation, Unicode and boilerplate removal | Five synthetic documents; natural corpus, independently reviewed annotations, PDF/OCR quality remain open |
| P0 | DBR-063 | `FinancialConventionSupplementTests`: equal-price observations with different instrument/catalog/currency/bar-size/split/dividend/close metadata rejected in both input orders | No independent provider product/calendar/price adjudication is inferred |
| P1 | DBR-092 | `ResourceMeasurementSupplementTests`: 100,000 rows, exact readback, elapsed time and resource observations | Local bounded workload; no deployment SLA |
| P1 | DBR-095 | Two profiles with eight readers/two writers released together; each has 400 reads/100 writes, p50/p95/p99/max and exact rows/revisions | Zero failed operations required; production singleton steady-state read p95 < 500 ms; cold-owner storms, write latencies and p99 remain observations without a registered SLA |
| P1 | DBR-097 | Three complete replays of the 100k corpus; all revision IDs and rows retained, zero inserted/updated rows on replay; 10ms managed/native peak sampling | Sampling is not a long-duration leak proof; virtualized CPU/RSS is explicitly unqualified |
| P1 | DBR-110 | `SecretLeakageSupplementTests`: query keys, bearer tokens and nested exceptions in GDELT/Fed failure paths; report JSON and logger capture checked | Other importers, outbound HttpClient diagnostics and deployed artifact leakage remain open |
| P1 | DBR-111 | `NetworkBoundarySupplementTests`: alternate IPv4 forms, IPv4-mapped IPv6, link-local/ULA/CGNAT/metadata targets, authority confusion; initial, redirect chain and redirect loop checks | URL/redirect policy only; no DNS/address pinning or deployed egress proof |
| P1 | DBR-114 | `RecoveryApiSupplementTests`: four production stores, verified backup, controlled header corruption, new-directory restore, fresh HTTP read of identical native version, tampered backup rejection | HTTP harness uses production persistence; full deployed host/operator/production-corpus incident qualification remains open |

## Behavior correction and TDD

The first executed NUnitLite supplement run contained 33 cases: 30 passed and three failed. All failures demonstrated that `ExternalDataHub` exported GDELT exception messages containing synthetic credentials. Inspection also confirmed that GDELT and Fed exception objects were passed to the logger. The minimal fix keeps provider/query context and exception type, while omitting exception messages/inner exceptions from those two failure paths. No parser, financial tolerance, schema, provider dependency or architecture changed.

After correction the 36-case suite passed without skips. Raw red/green receipts and source-bound final verification are retained under `evidence/quant-supplement/`. The local harness uses .NET 8.0.28, NUnitLite 3.14.0 and Roslyn 8.0.422 compilation with warnings as errors. This supplements standard SDK/adapter CI; it is not a substitute for its build/analyzer/coverage gates.

## Executed local validation

- Full Release solution restore/build via SDK MSBuild, warnings as errors: passed. Final changed certification and integration projects were also rebuilt successfully.
- WAL correction supplement through NUnitLite after direct SDK Roslyn compilation with warnings as errors: **39/39 passed**, no skipped cases. The deterministic configuration tests first failed 0/2 against DELETE mode, then passed for both production initialization paths. The SDK MSBuild retry for this final test-only increment hit the documented process-metadata environment failure; normal SDK/analyzer evidence is supplied separately by fresh CI.
- Targeted ingestion/error-boundary/network integration regressions: **38/38 passed**, no skipped cases.
- Python infrastructure and qualification tests: **210/210 passed**, including eight new adverse evidence-policy cases.
- Lot 1 traceability and retained Lot 2 integrity checks: passed; historical requirement dispositions and certificate bytes remain unchanged.
- Broader 307-case local certification run: 305 passed and two process-counter environment errors (one legacy benchmark and the new benchmark before its explicit unavailable-telemetry handling). This run is not represented as fully passing evidence. The earlier 36-case rerun passed with corrected telemetry reporting; the latest retained receipt covers 57 passing cases including 39 mandatory supplement cases. Standard adapter execution aborted in VSTest before test execution; normal adapter results and coverage require GitHub CI.

After the write-budget correction, the supplement was rebuilt with SDK warnings as errors and all 36 cases passed again. The lifecycle separation adds one parameter case; the subsequent WAL configuration controls add two more. Fresh retained proof contains **57/57 passing cases**: all 39 supplement cases plus 18 targeted persistence/schema/recovery regressions, with no skips (22.50 s). Native process metadata failures are explicitly recorded as unavailable telemetry; the sampler owns its own Process object.

The source-bound `evidence/quant-supplement/report.json` proves the final 39-case controls, while the raw red receipt retains the three credential leaks before correction. It makes no global certificate decision.

## Measured observations

The first complete local run ingested 100,000 rows in 5.56 s, then replayed them in 4.14/4.16/4.09 s including native revision and exact canonical readback. No revision identity drift occurred. Managed peak samples were approximately 115/145/139/162 MB. Native process counters returned zero CPU and an implausible 2.1 MB RSS; these are **not qualified resource evidence**. Subsequent runs report raw observations plus `NativeTelemetryAvailable`; the managed heap bound remains checked. Neither sampled peaks nor these four runs prove absence of a memory leak.

The same run measured read p50/p95/p99 at 1.02/152.26/1052.70 ms and write p50/p95/p99 at 4.11/7.59/17.60 ms, with no failed operations. Read maximum reached 2109.77 ms. The local p95 gate passed, but the tail shows SQLite read contention worth monitoring. Restore plus HTTP restart/readback took 0.132 s on the tiny synthetic fixture; this is not a production RTO claim. Use raw final receipts and fresh CI observations for the exact current measurements.

## Windows acceptance-contract correction

The first Windows pull-request campaign on `bf402da` executed all 307 certification cases: 306 passed and the new contention test failed on **write** p95 554.23 ms (read p95 was 337.07 ms). The retained `LOT4_REFERENCE_CERTIFICATION.json` registers `MaximumReadP95Milliseconds=500`, not a write-latency SLA. Applying that read-only bound to writes was a supplement test-specification mistake. The corrected supplement preserves the 500 ms read assertion and all row/revision/operation checks, while reporting write p50/p95/p99 without inventing a new threshold. Historical certificate bytes and the registered read limit are unchanged. Fresh execution is required for the corrected test; the earlier CI proof below remains explicitly bound to its original source.

## Lifecycle diagnosis retained from the Windows stress failure

The later Windows push campaign on `4669cdf` observed cold-owner read p95 **843.864 ms** (p99 3455.98 ms), with 306/307 certification cases passing and zero lost rows. This is retained as an adverse observation, not promoted to a passing latency measurement. The synchronized fixture was constructing a fresh repository for every read/write, repeatedly executing migration transactions. Production instead registers `IMarketBarRepository` as a singleton in `HostServiceRegistration.cs`, and `SqliteSpecialistPersistenceProvider.Resolve` returns the retained store instance. `MarketRevisionJournal` and `MarketAdjustedCloseSchema` cache initialization per owner.

The final test therefore keeps **both** profiles: the registered sustained workload uses the production singleton lifecycle and retains the read p95 < 500 ms gate; a second 400-read/100-write cold-owner storm still executes all integrity/operation checks and publishes its full latency distribution, explicitly without a latency qualification. No database mocks, smaller workloads, raised read limits or production locking changes are used. The added parameter made that intermediate supplement **37 cases**; older 36-case CI evidence below retains its original identity. Cold-owner performance remains an explicit limit rather than being hidden by retries.

## WAL initialization correction

The Windows PR run on `655586e` still exceeded the steady-state read gate (p95 **746.207 ms**, 307/308 certification cases passed). Lifecycle separation alone was insufficient; the read limit was kept unchanged. A deterministic two-case test then proved that both direct `DatabaseBootstrap` and specialist Risk initialization left file databases in **DELETE** mode. The legacy `SqliteTradingStoreInitializer` enabled WAL separately, but specialist Risk did not call it.

The production fix enables `PRAGMA journal_mode=WAL` in the shared bootstrap after schema transactions complete. It introduces no schema migration and does not change prices, temporal rules or SQLite FULL synchronous durability. New controls require WAL, FULL (`synchronous=2`) and `integrity_check=ok` for both initialization paths. The two configuration cases failed before the change and passed afterwards, bringing the supplement to **39 cases / 14 mandatory methods**. Both workload profiles remain in the final test and the original read-p95 gate remains unchanged.

WAL creates/checkpoints sidecar files and requires the existing local SQLite storage assumptions. The recovery CLI already copies through SQLite's backup API; targeted controlled-corruption, restore, HTTP readback and schema/persistence regressions are rerun against the WAL configuration. New evidence does not grant deployment or cold-owner latency qualification. Earlier Windows failures and their source identities remain part of the dossier.

## GitHub SDK execution proof

The dedicated [push campaign](https://github.com/dali1919/AlgoTrader/actions/runs/39320812308) on executable source commit `bf402da2f18ebdd3d6001d7cf06a562f62b341cf` successfully built the full solution with zero warnings/errors, executed all **36/36** supplement cases through `dotnet test` with no skips, passed the eight evidence-policy tests, and issued `AdditionalOfflineControlsExecuted` from its fresh TRX/source receipt. The [retained artifact](https://github.com/dali1919/AlgoTrader/actions/runs/39320812308/artifacts/12220615251) has ZIP SHA-256 `79343f0392c684c5c7f8a24c82368f28758e179b35e48e3959443e92fa8c8519` and 90-day retention. Later documentation/evidence commits do not change the bound executable sources.

The full Linux pull-request [main campaign](https://github.com/dali1919/AlgoTrader/actions/runs/39320884517) on that executable source also passed Release/Debug builds, 1,272 NUnit cases (including 599 integration and 307 certification cases), and both blocking coverage gates: 12,688/13,823 production lines (91.8%) and 3/3 changed production lines (100%). This successful earlier source proof is distinct from the Windows test-contract correction; the production source is unchanged by that correction.

On this Ubuntu/.NET 8.0.32 runner (two logical CPUs), CPU/RSS telemetry was available for all four passes. The 100k ingest/replays took 11.30/5.05/4.14/4.28 s, with sampled RSS peaks 284/324/346/366 MB and zero revision drift. Read p50/p95/p99 was 1.74/152.05/604.73 ms; write p50/p95/p99 was 5.67/17.36/1214.57 ms. This confirms the local observation that long-tail SQLite contention remains relevant even when p95 passes. Restore plus HTTP restart/readback took 0.189 s on the synthetic fixture. These observations do not expand the financial/deployment qualification scope.

## Reproduction and evidence policy

Before building/executing, capture the current sources:

```bash
python3 scripts/qualify-quant-supplement.py --capture-source TestResults/QuantSupplement/pre-execution-source.json
dotnet build AlgoTrader.sln -c Release --warnaserror
dotnet test tests/Certification/AlgoTrader.Tests.DataCertification/AlgoTrader.Tests.DataCertification.csproj -c Release --no-build --results-directory TestResults/DataCertification --logger 'trx;LogFileName=DataCertification.trx' --collect:'XPlat Code Coverage'
python3 scripts/qualify-quant-supplement.py --source-receipt TestResults/QuantSupplement/pre-execution-source.json --results TestResults/DataCertification/DataCertification.trx --output TestResults/QuantSupplement/report.json
```

CI runs the supplement as part of the complete certification project, retains the source receipt, TRX and machine report for 90 days, and keeps the existing global/changed-production C# 80% coverage gates. The qualifier requires all 14 mandatory methods / 39 cases, rejects missing/duplicate/failed/skipped results, stale source and altered historical certificates, and records every source hash and execution receipt hash. Its decision is only `AdditionalOfflineControlsExecuted`, with `GlobalCertificationPromoted=false`. Evidence-policy tests exercise both NUnit XML and TRX parsing, adverse execution cases, source drift and certificate mutation.

The full Release solution was restored and built with the SDK MSBuild 17.11 entry point and warnings as errors. The `dotnet` CLI launcher reports process/thread metadata errors here; invoking SDK MSBuild directly works. A direct standard VSTest execution was also attempted and aborted in `TestEngine.ShouldRunInProcess` before test execution. Local NUnitLite receipts and GitHub adapter/coverage CI are therefore reported separately. Historical certificate bytes, requirement dispositions and the global gaps are unchanged. No new global or financial corpus certification is granted by these tests.

# Lot 4 operational certification — not validated

PR: https://github.com/dali1919/AlgoTrader/pull/34. Baseline: `dfde5963352261094e062d8df61c18b10ece3a9e`. Master was not merged or modified.

**The acceptance criterion is not reached.** Independent financial provider qualification (DBR-063, dependent on PR #33) remains blocked. Broader credential-path capture, resolver/deployment network controls, complete deployed recovery evidence, physical SSD equivalence and numerical coverage gates remain qualification limits. Passing scoped fixtures does not close them.

## Implementation and executed evidence

The validated implementation is commit `ece5abe13d79b0bec98ddecb2818516d1518ff0f`, exactly equivalent to local `cf31bff4b855f20af99d4e88b877d714e389a178`, Git tree `f12c4c20ed367639830f30a68c01e2377d861b32`.

Local final execution: **577 integration + 281 unit + 79 certification = 937 NUnit tests passed**, zero failed or skipped. **24 Python tests passed**, including five retention/recovery drill cases. Full Release solution build: zero warnings/errors. Production whitespace verification passed. Coverage was collected for all three complete NUnit projects; this is not an all-project global threshold claim.

GitHub CI on ece5abe passed all four specialist acceptance workflows. The main run [39188708733](https://github.com/dali1919/AlgoTrader/actions/runs/39188708733) exposed an additional old ingestion-test expectation of a raw provider error message. Commit `78b0db05f80b6c29b67753c1a1780001db44294e` aligns it with the safe exception-type contract and explicitly rejects the raw message. Its CI and the final PR-head CI must be checked; no pending run is reported as green.

The raw TRX/Cobertura archive, source checksum manifest and detailed normalized XML were generated locally. Their final upload became blocked when the local command service stopped responding even to a read-only `pwd`. This report preserves the completed results and exact reproduction commands, but does not pretend the raw artifact export succeeded. The implementation, tests and portable recovery utility are versioned in this PR.

## Iterative BA and quant-development review

1. BA: credential-bearing exception messages reached HTTP 400 responses and generic/framework logs; market provider errors also exported raw exception text. Impact: exposed provider credentials and contaminated operational evidence. Dev: observed failing synthetic-secret cases, sanitized exception type/trace metadata and static safe problem details, and sanitized market-provider logs/errors. Four HTTP status cases and captured provider logging pass. This closes those demonstrated paths, not the whole logging estate.
2. BA: oversized macro source reads failed closed without an actionable narrowing instruction. Dev: observed a 100001-version boundary failure, added a safe narrowing message, and verified actual market/native and macro limits against real SQLite. 100001-row writes reject without any partial canonical/revision data.
3. BA: exact operational workloads lacked retained qualification. Dev/QA: implemented 20 assets over 30 years, 100000-bar ingestion/replay, eight-reader/two-writer contention, cancellation, 200 mid-import interruptions with restart, and alternating outage/quota/transient recovery. An exact-type harness assertion was corrected to accept TaskCanceledException as the required OperationCanceledException subtype; no production defect was invented from that harness mismatch.
4. BA: HTTP bulk writes updated canonical/native data while leaving the historical projection empty or stale. Financial impact: research and API consumers could observe different closes. Dev: observed red dual-projection assertions, serialized coordinated writes, and tested explicit 500 failure plus exact-replay repair without another revision. A final lowercase-symbol/offset-timestamp regression requires identical uppercase/UTC identities in both projections. Cross-database atomicity is not claimed.
5. BA: purge counters did not disclose source-evidence destruction or the retention scope. Dev: observed missing metadata, added operation ID, scope, structured success logging and explicit native-revision deletion consequences. Real unrelated Macro/News/Equity source-store hashes remain unchanged.
6. BA: an unexecuted recovery runbook was insufficient. Dev: implemented conservative SQLite backup/retention/restore, with red/green cases for protected references, tampering, unexpected files/symlinks, stale protections, aliases, path traversal and overwrite refusal. Reference completeness and production deployment remain separate gates.

## Measurements and bounds

The isolated profile used CPU affinity 0-3 (four effective .NET CPUs), an 8 GiB memory cgroup, and a container overlay volume. Physical local SSD equivalence is unproven.

- 100000 canonical rows and native revisions:2.504487 seconds; peak RSS238768128 bytes.
- Eight readers/two writers, 400 reads/100 writes: p95 read 1.2252 ms, zero lock failures.
- Cancellation: 601.3879 ms to stop; zero partial canonical/native rows. This sampled validation/initialization cancellation, not hard-kill durability.
- 20 assets, 1996-01-01 through 2025-12-31: 156560 expected fixture rows in each projection, four bounded provider calls, 7.785288 seconds initial load, zero new rows after restart. Weekday fixtures include holidays; production coverage correctly stays partial.
- 100000 bars replayed plus 1000 retained document rows from a 9128-byte archive: 219303936-byte peak RSS, 12.199978 seconds, one initial fixture HTTP call and zero replay calls.
- 200 actual mid-import cancellations and 200 recovery runs retained every immutable identity/payload; gaps stayed visible.
- 20 alternating outage/quota/transient/cancellation/recovery cycles used 140 bounded fixture attempts and retained 21 macro vintages. Announced cooling intervals were 3600 seconds; no real provider outage duration is inferred.

The detailed isolated profile precedes only the last HTTP normalization edge fix, which does not alter the benchmark import/replay paths. All measured workload methods passed again during the complete final-source 937-test execution with coverage. These measurements remain scoped performance evidence rather than certification of a physical deployment profile.

## Exact 32-requirement disposition

The complete versioned Given/When/Then definitions and scenario mapping are copied into `LOT4_REQUIREMENTS.json`. No letters or original plan detail were invented; the canonical plan explicitly expands a former generic inventory. Canonical assessments are not silently promoted.

| ID | Requirement | Disposition | Evidence / limit |
| --- | --- | --- | --- |
| DBR-057 | Configured provider precedence is explicit | VerifiedOffline | Configured precedence retained. |
| DBR-058 | Only temporally eligible fallback is selected | VerifiedOffline | Future-known primary excluded. |
| DBR-059 | Provider end-date conventions preserve request bounds | VerifiedOffline | Provider end-date clipping tested. |
| DBR-060 | Fallback persists the actual provider lineage | VerifiedOffline | Actual fallback lineage in both SQLite projections. |
| DBR-061 | Transient provider retry is bounded | VerifiedOffline | Three attempts maximum. |
| DBR-062 | Caller cancellation stops provider retry | VerifiedOffline | Caller cancellation propagates without retry. |
| DBR-063 | Provider financial conventions are independently qualified | Blocked | Authoritative provider convention adjudication remains unresolved; HTTP 200 is not financial truth. |
| DBR-064 | Long Retry-After is not bypassed | VerifiedOffline | Long upstream cooling interval is not bypassed. |
| DBR-083 | HTTP invalid input contract is stable | VerifiedOperationalFixture | Real HTTP host and isolated durable stores. |
| DBR-084 | HTTP date-only and explicit UTC boundaries agree | VerifiedOperationalFixture | UTC boundaries agree; unzoned timestamp rejected. |
| DBR-085 | Readiness exposes selected-store failure | VerifiedOperationalFixture | Four specialist failure/recovery cases. |
| DBR-086 | Concurrent bootstrap HTTP contract is explicit | VerifiedOperationalFixture | Competing bootstrap and bulk mutation return 409; later operation succeeds. |
| DBR-087 | Data purge is scoped and auditable | VerifiedOperationalFixture | Operation ID, scope and native-revision destruction disclosed; unrelated Macro/News/Equity source-store hashes preserved. |
| DBR-088 | HTTP mutation counters match persisted changes | VerifiedOperationalFixture | Both projections checked after replay/correction/duplicate batches; explicit 500 on historical failure; exact replay repairs without another revision. Cross-database atomicity is not claimed. |
| DBR-089 | HTTP authorization cannot be bypassed | VerifiedOperationalFixture | Nine missing/wrong/combined-token and case/encoded-path variants reject before canonical or revision writes. |
| DBR-090 | Controllers expose storage ports only | VerifiedOperationalFixture | Injected provider ports preserved. |
| DBR-091 | Repository batch-size guard rejects oversized work | VerifiedOperationalFixture | 100001 inputs rejected before durable writes. |
| DBR-092 | Baseline bulk-ingestion throughput budget | PartialProfileQualification | 100000 canonical rows/revisions; 2.504487 seconds; four-CPU affinity and 8 GiB cgroup. Physical SSD equivalence is unproven. |
| DBR-093 | Twenty-asset long-history performance budget | VerifiedBoundedFixture | 1996-2025; 20 assets; 156560 rows in each projection; four bounded calls; 7.785288 seconds initial load. Weekday fixture includes holidays; production coverage remains partial. |
| DBR-094 | Provider history-window saturation is complete | VerifiedOperationalFixture | All four bounded windows retained; restart adds no rows. |
| DBR-095 | Read/write contention has a measured latency bound | PartialProfileQualification | Eight readers/two writers; 400 reads/100 writes; p95 1.2252 ms; zero lock failures. Physical storage profile unverified. |
| DBR-096 | Cancellation latency is bounded under large load | VerifiedMeasuredFixture | 100000-row request stops 601.3879 ms after cancellation; zero partial rows/revisions. Cancellation observed during validation/initialization, not a process-kill campaign. |
| DBR-097 | Memory remains bounded during bulk replay | PartialProfileQualification | 100000 initial/replayed bars plus 1000 retained document rows: peak RSS 219303936 bytes, 12.199978 seconds; no replay network call. Physical storage profile remains unverified. |
| DBR-098 | Oversized source-version reads fail explicitly | VerifiedOperationalFixture | 100001 checksum-valid market/native and macro source versions fail explicitly with narrowing instructions. |
| DBR-099 | Repeated restart stress does not drift state | VerifiedOperationalFixture | 200 mid-import cancellations after a completed provider window; 200 recovery imports; 400 identity/payload comparisons. Intentional missing coverage remains partial. |
| DBR-100 | Outage and quota stress remains bounded | VerifiedOperationalFixture | 20 alternating outage/quota/transient/cancel/recovery cycles; 3600-second announced cooling; 140 fixture requests; 21 retained vintages. Real elapsed network outages are not asserted. |
| DBR-109 | Configured API token comparison is exact | VerifiedOffline | Exact UTF-8 configured token comparison, including missing/case/Unicode variants. |
| DBR-110 | Secrets are redacted from operational evidence | Partial | Demonstrated HTTP exception and market-provider export/log paths fixed. ExternalDataHub, Fed RSS, Common Crawl/GDELT and outbound client diagnostic captures still need complete credential-bearing qualification. |
| DBR-111 | Document fetching enforces network trust boundaries | Partial | Nineteen direct/redirect forbidden URL cases pass. Resolver/address pinning and deployed DNS/egress qualification remain unproven. |
| DBR-112 | Operational quota accounting survives restart | VerifiedOperationalFixture | Selected owner's persistent usage survives host restart. |
| DBR-113 | Specialist persistence scopes are distinct | VerifiedOffline | Distinct durable stores and integrity/foreign-key/migration checks. |
| DBR-114 | Retention and recovery runbook is executable | PartialDeploymentQualification | Five portable real-SQLite retention/recovery tests pass. Complete deployed reference inventory, Windows/deployment corpus replay and operator qualification are unavailable. |

## Reproduction

Use .NET 8. All provider HTTP traffic in these campaigns is fixture-based; no live provider API call or supplier message was sent. Existing provider priority/configuration was preserved. Restricted sandboxes must allow loopback sockets for VSTest and HTTP test hosts.

```bash
dotnet restore AlgoTrader.sln --disable-parallel -m:1
dotnet build AlgoTrader.sln -c Release --no-restore -m:1 --warnaserror
python3 -m unittest discover -s scripts/tests -v
python3 scripts/verify-data-certification.py
dotnet test tests/Integration/AlgoTrader.IntegrationTests/AlgoTrader.IntegrationTests.csproj -c Release --no-build --collect:"XPlat Code Coverage"
dotnet test tests/Unit/AlgoTrader.UnitTests/AlgoTrader.UnitTests.csproj -c Release --no-build --collect:"XPlat Code Coverage"
dotnet test tests/Certification/AlgoTrader.Tests.DataCertification/AlgoTrader.Tests.DataCertification.csproj -c Release --no-build --collect:"XPlat Code Coverage"
```

For isolated measurements, stop other builds/tests and run sequentially:

```bash
taskset -c 0-3 dotnet test tests/Certification/AlgoTrader.Tests.DataCertification/AlgoTrader.Tests.DataCertification.csproj -c Release --no-build --filter TestCategory=Lot4Measured
taskset -c 0-3 dotnet test tests/Integration/AlgoTrader.IntegrationTests/AlgoTrader.IntegrationTests.csproj -c Release --no-build --filter "FullyQualifiedName~LongHistoryOperationalCertificationTests&TestCategory=Lot4Measured"
```

AGENTS requires 80% global and 80% changed-source line coverage with blocking gates. The baseline workflows collect/upload reports without an explicit numerical threshold step. The coordinator must verify or restore this control; no denominator is narrowed and no missing check is declared passed. The canonical 124-row verdict remains DataBacktestReady=false.


> Historical preparation note. Its environment blockers have since been investigated; see LOT1_EXECUTION.md for the current observed results.

# Lot 1 — Source-level candidate mapping (2026-10-18)

Repository: dali1919/AlgoTrader. Source paths discovered through the connected GitHub code search on the default branch. This is **candidate evidence**, not an executed test or full audit.

| DBR campaign | Source entry points | Existing test candidate | Remaining verification |
|---|---|---|---|
| B — Prices | `src/AlgoTrader.Domain/NativeMarketObservation.cs`; `src/AlgoTrader.Persistence.Risk.Sqlite/AdoMarketBarRepository.cs` | PR #31 adjusted-close regression description | Read test methods and confirm raw/adjusted semantics and vintage cases |
| C — Calendars | `src/AlgoTrader.MarketData/MarketHistorySynchronizer.cs`; `src/AlgoTrader.MarketData/MarketCoverageEvaluator.cs` | `tests/Integration/AlgoTrader.IntegrationTests/PartialCalendarRegressionTests.cs` | Verify actual exchange calendar oracle and partial coverage |
| F — PIT | `src/AlgoTrader.Research.Runtime/StoredMarketRevisionSelector.cs`; `src/AlgoTrader.Research.Runtime/DiscoveryOrchestrator.cs` | ADR 0008 | Verify cutoff propagation across market, macro and news |
| G — Providers | `src/AlgoTrader.MarketData/MarketHistorySynchronizer.cs` | PR #28 and #31 reports | Compare live source conventions with retained payloads |
| H — Storage | `src/AlgoTrader.Persistence.Risk.Sqlite/AdoMarketBarRepository.cs` | PR #29/#30 regression descriptions | Run crash, integrity and restore tests independently |
| I — Replay | `src/AlgoTrader.Application/MarketBarWriteResult.cs`; `src/AlgoTrader.Application/Ports/IMarketBarRepository.cs` | PR #30 report | Confirm precise per-input counters on current commit |
| L — Reproducibility | `src/AlgoTrader.Research.Runtime/StoredMarketRevisionSelector.cs` | ADR 0008 | Require immutable dataset manifest and independently reproducible hash |

## Runtime environment blocker
- `dotnet` not found on PATH; `/usr/share/dotnet` absent.
- `git ls-remote https://github.com/dali1919/AlgoTrader.git HEAD` failed: DNS resolution of github.com.
- No SDK installation, package restore, solution build, or NUnit execution has occurred.

## Next environment-dependent commands
```bash
# Run on a machine with internet access and .NET 8 SDK installed.
git clone https://github.com/dali1919/AlgoTrader.git
cd AlgoTrader
dotnet --info
mkdir -p tests/Certification
# Copy the packaged AlgoTrader.Tests.DataCertification folder into tests/Certification.
dotnet sln list
# Add the certification csproj to the repository's actual solution file.
dotnet restore
dotnet test tests/Certification/AlgoTrader.Tests.DataCertification/AlgoTrader.Tests.DataCertification.csproj --configuration Release
```

Do not mark any DBR requirement Passed based on these discovery results.

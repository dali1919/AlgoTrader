# Lot 2 reference-scope qualification

Scope: the fixed ten-instrument basket in LOT2_REFERENCE_CERTIFICATION.json, daily USD prices from 2016-01-01 through 2026-10-16, reconstructed with current retained vendor captures. This is not a strict historical-as-known or full global Lot 2 certificate.

The production .NET split-only and gross event-close reinvestment series are compared with the independent Python arithmetic on every interval (54,240 comparisons). Original prices and content hashes are preserved. The actual 54,260 market observations are replayed in native SQLite storage; other specialist stores are initialized empty and are not financially qualified.

Recovery uses WAL for the market store, a 900-second maximum backup age and 300-second recovery/startup budget. All seven reference databases and retained external inputs are inventoried. All four real APIs start, perform authenticated reads, undergo forced termination, then restart after restoration. Three committed probe writes must survive the forced termination. Controlled corruption is rejected without modifying the damaged original. This does not establish the cause of the earlier user incident.

## Execution and verdict

The Windows data certification workflow builds the solution, runs ReferenceDeploymentCertificationTests, then executes `python scripts/qualify-lot2-reference.py --directory <TestResults/ReferenceDeployment/latest.txt contents>`. A Windows certificate is issued only after real Windows receipts pass. `SupportingLinuxEvidenceOnly` is not Windows qualification.

Download `lot2-reference-deployment-certificate` from the successful workflow run. Its `certificate.json` binds the contract, execution commit, exact scope, exclusions and evidence hashes. FullGlobalReleaseEligible remains false; only ScopedReleaseEligible can become true. Evidence is retained for 90 days by GitHub Actions. Keep the downloaded package if longer retention is needed.

## Local verification

Release solution build: zero warnings/errors. All 154 Python tests pass. The actual-corpus end-to-end NUnit test passes through NUnitLite; VSTest initialization fails in this sandbox before test execution. Red/green proofs for financial boundaries and rejection of missing/lost committed-write evidence are retained. Existing global and changed-source 80% coverage gates remain unchanged.

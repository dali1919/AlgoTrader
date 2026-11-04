# Embedded filing-schema calculations — local validation receipt

Some SEC filings publish calculation relationships inside their XML Schema, without a separate `_cal.xml` file. The first collection preserved those cases as blocked. Acquiring the exact schema exposed a second boundary: the native source-binding guard accepted only `.xml` calculation URLs, so an authentic `.xsd` blocked the entire issuer before accounting qualification.

The collector now selects one unambiguous local filing schema only when no standalone calculation linkbase exists, and requires an XML Schema root with explicit calculation relationships. The native calculation guard accepts the exact filing-bound `.xsd`, checks its schema root, then applies the existing calculation networks and borrowing qualification. Instance URLs still require `.xml`. Issuer/accession identity, retained hashes, observation timestamps, reconciliation, disjointness and lease exclusions are unchanged. No issuer-specific rule or absent-as-zero inference was added.

## Local red/green evidence

- Before the correction, 3 new NUnit cases failed with the source-binding rejection; the focused suite had 73 passing and 3 failing cases. The Python collector had one failing test and one error for the new schema path.
- After the correction, all 76 focused NUnit cases and all 11 collector tests passed, with no skipped cases. They include valid `.xml`/`.xsd` calculation containers, incorrect issuer/filing/hash, a forbidden `.xsd` instance URL, an incorrect schema root, missing calculation networks, ambiguous/path-escaping source names and truncated-response handling.
- The host's normal CLI/MSBuild startup is blocked by process-metadata errors. The native production sources and real NUnit cases were compiled with the installed Roslyn compiler and executed via NUnitLite. This local receipt does not claim a standard project build or a new global coverage result; repository CI remains the publication gate.

## Real-source evidence

The retained 25-candidate pilot provided 35 exact embedded schemas across MSFT, ORCL and SLB. All original blocked dispositions and immutable manifest versions remain preserved. The native replay now completes for all 25 issuers, including zero-complete and quarantined cases.

On the retained 5,490-session calendar (2005-01-03 through 2026-10-28), nine candidates have at least one complete nine-factor V2 interval, for 15,684 complete issuer-sessions. MSFT increases from 1,753 complete sessions before the supplemental filing evidence to 2,252 afterward. ORCL still has no complete vector; schema availability does not waive accounting qualification.

These are current-vintage `HistoricalReconstruction` results and measure fundamental support only. They do not certify prices, historical security continuity, corporate events, label maturity, independent sample size or model performance. No new training, backtest, deployment or merge was performed.

The original 37-issuer V1/V2 comparison and the added candidates must remain separate in the consolidated dossier. Existing historical source archives, receipts and models are not relabelled as current-qualified. Raw sources, native intervals/resolutions, calendar hashes, exclusions and replay receipts are retained outside routine Actions artifact storage.

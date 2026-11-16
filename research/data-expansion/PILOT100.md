# Frozen 100-issuer acquisition pilot

This opt-in campaign implements the corpus-expansion feasibility decision. It
does not fit models or promote raw sources to market/joint admission. Keep the
62 inherited diagnostic issuers, add 18 explicitly selected contemporary
nonfinancial issuers, and retain 20 historical lifecycle stress candidates.
Selection does not use forward returns. It is a purposive feasibility sample,
not historical index membership, a size-balanced population or a new holdout.
The [registered roster](pilot100.roster.json) records every selected CIK,
selection group and the full execution protocol's immutable hash.

The protocol and its SHA-256 receipt must be frozen before CompanyFacts and
filing-evidence acquisitions. Official submissions can be captured during
identity discovery: they are metadata, not return targets. Preserve identity
corrections made before registration; never join predecessor and successor CIKs
automatically or use a contemporary ticker to identify a historical company.

## Source sampling and retained controls

Retrieve CompanyFacts for every registered CIK and retain all successes and
failures. The first pass samples at most three eligible financial filings per
issuer: earliest, middle and latest Assets-bearing accession filed by the
registered cutoff. Shared calculation/instance/inline collectors retain the
actual SEC documents. This bounded sample measures capture and qualification
yield; it is **not exhaustive historical debt recovery**. Uncaptured debt
periods remain missing. Later exhaustive collection requires a separately
registered extension, preserving this campaign's receipts.

The existing native parser, borrowing-only v2 proof, nine-factor builder,
publication boundary, 180-day freshness and interval runner are unchanged.
Eight-factor non-debt support is a diagnostic; no new model feature profile or
missing-value imputation is introduced. Preserve the original 62-issuer
baseline rather than replacing its historical evidence with this smaller
filing sample. Current captures are `HistoricalReconstruction`, not strict
historically observed data.

One shared client caps the process at two SEC requests per second. Four
issuer workers share it; filing captures use the existing bounded collector.
Resume verifies hashes and registration, reuses captured bytes and leaves
blocked attempts visible. To retry a blocked acquisition, retain the prior
attempt and use a new explicit capture directory. Do not edit a completed
receipt or silently replace a failed issuer.

## Run and inspect

Materialize the frozen campaign's `protocol.json`, `protocol.receipt.json`,
`sessions.json` and `discovery/` identity captures together. Relative input
paths resolve against the protocol directory. The protocol calendar carries
its own checksum; changing a path or input requires a new explicit receipt.
The execution dossier contains these inputs; they are not embedded in source
control as an unqualified market dataset.

```bash
python3 -m unittest discover -s scripts/tests -p test_corpus_pilot.py

python3 scripts/collect-corpus-pilot.py capture \
  /path/to/pilot100/protocol.json /path/to/pilot100/captures

dotnet build research/fundamental-qualification/Runner/FundamentalCoverage.Runner.csproj \
  -c Release --warnaserror -m:1 -p:BuildInParallel=false

dotnet research/fundamental-qualification/Runner/bin/Release/net8.0/FundamentalCoverage.Runner.dll \
  /path/to/pilot100/captures/inputs-with-calculations.json \
  /path/to/pilot100/sessions.json /path/to/pilot100/native-intervals.jsonl

python3 scripts/collect-corpus-pilot.py summarize \
  /path/to/pilot100/protocol.json /path/to/pilot100/captures \
  /path/to/pilot100/native-intervals.jsonl /path/to/pilot100/summary.json
```

Use a new native output filename on every replay. The runner creates its
status and debt-disposition sidecars. The summary reconciles every frozen
issuer against source and native outcomes, validates calendar partitions and
retained source hashes, and reports complete-nine versus non-debt-eight
support separately. `newMarketAdmissions` and `newJointAdmissions` remain
zero: neither collection nor numerical completeness establishes them.

The market acquisition gate remains separate. Absent configured primary and
reference access, finish the fundamental audit and publish the exact blocker.
Do not replace missing prices, transfer Lot 2 certificates, infer delisting
returns, or train a combined model on these captures. Later market collection
uses explicit provider/feed/adjustment rules, security lifecycles, corporate
events, price lookbacks and mature targets before joint admission.

## Validation scope

Focused tests cover roster integrity, preserved blocked issuers, CIK/source
mismatch, unsafe paths, cutoff and filing-budget selection, corrupt captures,
bounded concurrent source acquisition and a no-network resume. Network
fixtures in unit tests are not real-data evidence. The native interval tests
and actual campaign receipts are reported independently. No production C#
behavior or required coverage gate is changed by this collector.

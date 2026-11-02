# Historical security identity and coverage qualification

This opt-in .NET 8 research gate precedes expanded native training. It does not change production model selection, existing certified datasets or prospective campaigns.

`SecurityInterval` maps a provider symbol to a **security and issuer** over a half-open interval `[From, Until)`. A current ticker/CIK directory is not evidence of historical membership. Overlapping distinct identities are ambiguous, including conflicting CIKs under one security ID. Evidence must be available strictly before the declared knowledge cutoff. The cutoff is the **reconstruction knowledge cutoff**, not proof of historical ingestion. Never set it to a historical trading date while using a modern capture.

`IdentityCoverage` refuses to compress a horizon over missing expected sessions. Supply an independent exchange calendar, restricted to the evidenced listing lifetime. Missing calendar, duplicates, unexpected dates and missing sessions have explicit outcomes. Trading suspensions require an explicit policy; a missing source bar is never automatically a holiday.

`QualificationAudit` keeps every supplied series in its output, including quarantined series. Multiple resolved securities in one series are quarantined rather than stitched. A single interval is not a complete corporate-event proof: the caller must separately resolve terminal events. The gate checks metadata and session coverage; it does not certify OHLC prices, return adjustments, issuer succession economics, accounting ratios or predictive skill. A `QualifiedForDeclaredScope` result is conditional on truthful, independently reviewed evidence supplied by the operator; it is not a universe-wide certificate.

## Run

```text
dotnet build research/historical-qualification/Runner/HistoricalQualification.Runner.csproj -c Release --warnaserror
dotnet run --project research/historical-qualification/Tests/HistoricalQualification.Tests.csproj -c Release -- --result=qualification-tests.xml
dotnet run --project research/historical-qualification/Runner/HistoricalQualification.Runner.csproj -c Release -- request.json NEW-output.json
```

Input uses web/camelCase JSON and the shapes in `QualificationRequest`, `SecurityInterval` and `CoverageSeries`. Dates are ISO YYYY-MM-DD, timestamps include UTC offsets, source hashes are SHA-256. The runner refuses to overwrite an existing output. Empty registries are permitted so incomplete evidence remains visible. Empty expected sessions or missing calendar evidence can never yield complete coverage.

## Empirical qualification conclusion

The private October 30 dossier applies this gate to the retained price series. Historical issuer/security intervals, an independent calendar and terminal-event coverage are not yet sufficient to certify the expanded universe. Retained SEC files and previously clean numeric prices do not waive these requirements. Data remains usable as explicitly limited research input, not automatically approved expanded training input.

BBBY is a mandatory negative control: the old issuer (CIK 886158) must not be stitched to Beyond (CIK 1130713), which reused the symbol on August 29, 2025. Source: https://www.sec.gov/Archives/edgar/data/1130713/000114036125032363/ef20054350_8k.htm

XOM requires separate issuer identities and documented succession, rather than replacing its CIK across all history. Source: https://www.sec.gov/Archives/edgar/data/2115436/000119312526291990/d71068d8k12b.htm . The native SEC parser's current numeric/string CIK incompatibility remains a separately identified ingestion issue; this research gate does not silently fix or merge that corpus.

## Validation

TDD: the initial identity/calendar implementation failed seven of ten NUnit tests; after implementation they pass. The audit initially certified unresolved identities/events and failed two additional tests; these now pass. All 17 controls, including successful conditional qualification, mixed-security quarantine, missing-calendar and invalid-hash cases, pass. A conflicting-CIK case is also covered. No authenticated provider data or scores are committed. Existing production C# and both coverage gates remain unchanged.


## Extending the price-history evidence to 2005

The private extended collection uses disjoint 2005-2015 and 2016-onward windows. Do not assume provider end dates are inclusive: reconcile against the expected sessions to detect a missing boundary day. Current collection has recovered history from 2005 for additional companies; exact coverage and retained provider evidence remain private.

`tools/build_calendar.py START THROUGH NEW-output.json` exports an independent modeled XNYS regular-session calendar with pinned package version and implementation hash. Install its optional research requirements first. XNAS venue equivalence must be reviewed explicitly; this is not an exchange-issued historical certificate.

`tools/history_quality.py` checks supplied OHLCV rows against an expected session list. It reports every out-of-calendar row excluded from the derived series while preserving the raw capture. Duplicates, invalid expected-session bars and missing expected sessions remain failures. A closed-day exclusion can never repair a missing real session. A complete calendar-aligned derived series is **price/session evidence only**, not identity, corporate-action, total-return or combined-model certification. Do not replace unresolved identity or event evidence with a favorable calendar result.

Run the independent controls with `PYTHONPATH=research/historical-qualification/tools python3 -m unittest discover -s research/historical-qualification/tools/tests -v`.

## Complete joint training scope

`joint-scope-policy.json` fixes all nine existing native corporate factors, the 180-day freshness rule and zero missing values/imputation for the strict complete-data scope. `tools/joint_scope.py` reports the company-count/contiguous-history frontier on exact Boolean daily support. Missing or duplicated evidence rows are refused; incomplete days break a window.

The separate admission function requires explicit price, fundamental, identity, event and chronology gates. Missing gates fail. Full numeric coverage never establishes legal security continuity, event-adjusted return correctness or point-in-time ingestion. Current historical candidates remain blocked unless all five gates are supported. Scope selection uses completeness only, without returns or model metrics; panel selection can still introduce survivorship and availability bias.

The frontier is a research diagnostic, not an automatically selected or promoted production dataset. The consuming training pipeline must enforce the admission policy; no production entry point is changed by this research module.

## Historical price measurement follow-up

See [frozen forecast measurement recovery](MEASUREMENT_RECOVERY.md) for the opt-in
ordinary-split and opening-price settlement audit. It preserves original
forecasts and training data, leaves distinct-security distributions blocked,
and does not extend the identity or predictive certification scope above.


- [Evidence-bound distribution and entry-open resolution](MEASUREMENT_RESOLUTION.md):
  follow-up frozen settlement ledger and a passing explicit closure gate for
  all 51 mature scheduled cohorts and all 21 identified opening exceptions.

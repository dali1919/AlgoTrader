# Lot 3 temporal safety qualification

## Issued combined qualification

`CertifiedForDeclaredTemporalSafetyScope` is issued for the inherited R&D safety scope. The combined source `d4e4d192de7d6fb2b79bf4a048d8a5b5040dfafd` requalifies all 43 mandatory temporal methods from actual passing receipts. The [push CI](https://github.com/dali1919/AlgoTrader/actions/runs/39312795147) and [pull-request CI](https://github.com/dali1919/AlgoTrader/actions/runs/39312804044) both issue the final [Lot 5 dossier](LOT5_RESEARCH_DATA.md), which embeds this temporal qualification. Across the complete source, 1,236 NUnit tests and 202 Python tests pass, with 91.8% global and 100% changed-source C# coverage. These counts belong to the combined campaign, not solely the Lot 3 methods.

The original 30 requirements remain accounted for, including the three explicit real-corpus exclusions. The issued result does not establish actual macro publication-time completeness or multilingual documentary truth. See [current evidence and scope boundaries](README.md#current-combined-qualification-evidence).

## Declared scope

This campaign inherits the accepted Lot 2 contract verbatim from `LOT2_REFERENCE_CERTIFICATION.json`: the ten-instrument daily USD fixed ex-post research basket, 2016-01-01 through 2026-10-16, `HistoricalReconstruction`, retained current captures and `CaptureTimeOnly` factor knowledge. It does not replace or repeat Lot 2 financial-price certification.

The real-data claim is limited to that market reconstruction. Macro and document controls are mandatory offline safety qualification against isolated production SQLite databases and retained synthetic/raw fixture evidence. Their passing tests do not qualify an unobserved real macro, news or multilingual extraction corpus. Publication time, capture time and conservative provider eligibility are distinct concepts.

`LOT3_SCOPE.json` records all 30 original DBR-027 through DBR-056 requirements and preserves their original assessment. DBR-033, DBR-034 and DBR-044 need real macro/publication/text-quality corpus evidence outside the accepted market corpus; their broader gaps remain open. The other requirements retain mandatory executable safety checks. No strict temporal guard is disabled because reconstruction was selected.

## BA finding and correction

The FRED parser removed duplicates by observation date and eligibility timestamp before the provider's merge validator saw them. Two contradictory numeric values in one response therefore silently selected the first value, making financial truth depend on response ordering. The parser must run the existing conflict-aware merge instead: identical values deduplicate; contradictory same-vintage values fail in either order.

Equal-capture market conflict rejection already exists on the merged source. New tests retain that guarantee, verify deterministic identity for identical replays, and show that a future conflict cannot affect an earlier knowledge cutoff. Feature availability and outcome/label timing guards remain mandatory even when current market captures are permitted for retrospective research.

Local TDD execution: 14 NUnit instances first produced the two expected FRED conflict failures, then all 14 passed after the correction. The local red/green XML is retained separately from the published source; CI retains fresh TRX evidence in its workflow artifact. Direct SDK Roslyn compilation and NUnitLite were used because the sandbox rejects the normal MSBuild process introspection. A subsequent independent run rebuilt 35 current-source projects, including Data.Runtime and the certification dependencies, and passed the 14 safety instances again. This targeted result does not replace the normal MSBuild, adapter execution and coverage gates in GitHub CI. Seventeen Python qualification-policy tests pass, including recorded red/green checks rejecting mandatory guard exclusion, post-execution source or fixture changes, colliding display names and inconsistent/duplicate TRX inventories.

## Reproduce

The `Lot 3 temporal safety qualification` workflow captures source hashes before building the complete solution, runs the complete certification, integration and unit projects, executes the qualification policy tests, and issues a certificate only when every mandatory class-qualified temporal method is present in passing TRX receipts. Source changes after capture, failed/skipped/empty/incomplete receipts, duplicate result IDs, counter/inventory disagreement, and missing method definitions block issuance. Test display names cannot satisfy a guard belonging to another class.

```sh
python3 scripts/verify-lot3-certification.py --capture-source TestResults/Lot3/pre-execution-source.json
# Build and run the three projects before the issuance command.
python3 scripts/verify-lot3-certification.py \
  --source-receipt TestResults/Lot3/pre-execution-source.json \
  --trx TestResults/Lot3/Certification/certification.trx \
  --trx TestResults/Lot3/Integration/integration.trx \
  --trx TestResults/Lot3/Unit/unit.trx \
  --output TestResults/Lot3/certificate.json
```

The output binds the inherited Lot 2 contract, Lot 3 contract, all source/test/project/script inputs and execution receipts by SHA-256; pre-execution hashes must still match at issuance. Both existing 80% production C# coverage gates remain independently blocking. The workflow artifact retains the receipts and issued decision for 90 days; archive the downloaded package for longer retention.

## Decision boundaries

`CertifiedForDeclaredTemporalSafetyScope` certifies only this declared R&D reconstruction and offline safety-control scope after the executed gate succeeds. `GlobalLot3Certified=false` and `FullGlobalReleaseEligible=false` remain explicit. Real macro intraday publication, independently assessed multilingual extraction quality, strict historical availability of current factors, and predictive-model performance or any broader walk-forward corpus require their own qualification. The additive Lot 5 fold controls are qualified only within their explicitly declared safety/data scope. The original global requirement register is not rewritten.

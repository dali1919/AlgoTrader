# Static technical scoring execution evidence

This directory records targeted execution for the deterministic scoring increment. It does not replace an issued data certificate and does not claim predictive validation.

- `compile-red.log`: the tests were added before the public scoring types existed; direct Roslyn compilation failed on the missing APIs. This is a compile-stage red receipt, not a claim of failed NUnit assertions.
- `unit-green.nunit.xml`: 16 executed NUnit cases cover neutral/rising/declining paths, independent Wilder/ATR and signed-volume arithmetic, SMA500 slope, configured coefficients, confirmed pivots, price rescaling, future perturbations, missing data, invalid provenance, immutable snapshots and future weight knowledge.
- `campaign-green.nunit.xml`: two executed NUnit cases cover complete JSON configuration generation, the DI pipeline, replayable output, refusal to overwrite evidence/configuration, and preservation of a custom weight-provider registration.

The local standard `dotnet` CLI aborts before discovery in Process.GetStat. The .NET 8.0.422 SDK Roslyn compiler (warnings as errors) and NUnitLite 3.14.0 supplied these receipts. Invoking MSBuild.dll directly can bypass that CLI defect; the prediction project built successfully. Full-solution checks, analyzers and both unchanged 80% coverage gates remain the responsibility of source-bound CI on the published head. These receipts do not imply global CI or coverage success.

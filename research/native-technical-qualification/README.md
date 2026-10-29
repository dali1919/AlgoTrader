# Native technical HTTP qualification

The fresh end-to-end operational qualification completed on 2026-10-29 for the full configured panel using the explicit Alpaca SIP split-adjusted profile, a four-processor Host budget and two inference passes. Collection, both native algorithms, all three horizons, persistence, exact model/prediction readback after restart, request replay/conflict, database integrity and no-promotion checks passed. The private reproduction dossier retains the actual installation and detailed HTTP evidence; provider-derived data and model artifacts are not published here.

`config.alpaca.json` declares the qualified homogeneous provider profile. `config.json` retains the original Twelve Data → Alpaca configuration. No application provider priority, reconciliation tolerance, class boundary, support gate, training parameter or coverage threshold changes.

## Scope and limitations

This is operational research qualification. `PredictiveValidation=NotEstablished`, `Usage=ResearchOnly`, no model promotion and no orders remain explicit. Repeated requests are operational stability checks, not independent economic observations. The result does not establish calibration, out-of-sample skill, returns or trading readiness.

Failed attempts remain in the private dossier. Twelve Data quota/fallback behavior and an incomplete series can produce mixed declared closing conventions; the existing financial guard continues to refuse that default-profile input. A prior run also returned two OutOfMemoryException responses. The qualified run used a bounded Host runtime and a homogeneous provider profile; it does not isolate that earlier error's root cause or certify unrestricted concurrency, memory capacity or long-running service behavior. No independent vendor-price quorum is claimed by the single-provider profile.

Historical training is explicitly reconstructed; current inference is StrictObservedAsOf. Source observation times and price conventions are preserved. The earlier retained-data summaries in this directory remain unchanged historical evidence, not the final fresh qualification result.

## Reproduce

Build the reviewed source with .NET 8:

```bash
dotnet build src/AlgoTrader.Host/AlgoTrader.Host.csproj -c Release
```

Supply TWELVEDATA_API_KEY, ALPACA_API_KEY_ID and ALPACA_API_SECRET_KEY through the environment. The qualified price profile uses Alpaca; the runner currently retains the common three-key preflight. Credentials must stay out of configuration files and command-line arguments.

```bash
python scripts/qualify-native-technical.py --mode live \
  --host-dir src/AlgoTrader.Host/bin/Release/net8.0 \
  --config research/native-technical-qualification/config.alpaca.json \
  --workspace /tmp/native-technical-live \
  --source-revision REVIEWED_COMMIT_SHA \
  --data-through 2026-10-29T00:00:00Z \
  --processor-count 4 --inference-passes 2
```

Choose a new workspace and a UTC cutoff after the last completed market session. The runner copies the built Host, sets isolated database paths, fetches/imports the real calendar, invokes production collection/training/inference routes and verifies restart, replay/conflict, integrity and no promotion. The bounded processor profile controls Host GC/thread-pool accounting; native training thread settings remain unchanged. Credential-bearing redirects are refused and the API URL must be loopback.

Failures return exit 2 with a summary. HTTP failures retain numeric status without credential-bearing URLs/messages. Retained mode makes no provider calls and always exits 2: replay cannot establish fresh collection.

## Code verification

The production calendar correction and existing native API/storage guards passed 23 targeted NUnit integration cases. No production C# changes in this follow-up. Twelve Python evidence-gate tests pass; four new cases cover safe HTTP diagnostics and bounded runtime configuration. Each pair failed before its helper existed, then passed after implementation. Synthetic red/green checks are retained here.

All 20 push/PR workflows passed on production baseline 41b0cc43dd5de3b6af7176f8c2d97425eab14578. The final runner/configuration commit must be checked separately. Both blocking 80% coverage gates and workflow definitions remain unchanged.

# Independent static-forward audit

`scripts/forward_validation_audit.py` audits an extracted retained static-forward dossier containing `data/` and `output/`. It does not change the production forecast or its coefficients.

```sh
python3 -m pip install -r scripts/forward-audit-requirements.txt
python3 -m unittest discover -s scripts/tests -v
python3 scripts/forward_validation_audit.py --campaign /path/to/extracted-dossier --output /new/audit-directory
```

The output directory must be new. The audit writes its declared protocol before reading outcomes and retains input hashes, a report, past-only binary diagnostic tables and per-observation diagnostics. It checks matching evaluation keys, exact five-session maturity, original labels, model identity and probability vectors. It reports the existing expected-return sign separately from a newly fitted binary diagnostic challenger. Ternary tail probabilities are never presented as unconditional binary probabilities.

The binary target includes small positive and negative returns inside the original neutral band. Exact-zero returns are excluded and counted. Past asset-frequency and momentum references, confusion matrices, classwise calibration, per-year/asset breakdowns and selective coverage are explicit. Selective baselines use the identical selected observations. Paired session-block uncertainty keeps assets together and includes 10-, 20- and 60-session sensitivity analyses.

Historical audit results are development evidence, not an untouched holdout or predictive certificate. `NotEstablished` cannot be promoted by favorable inspected-sample results. Realized close-to-close returns are not represented as next-open executable trading returns. Full execution reports, market-derived diagnostic artifacts and local logs are retained in the separately delivered validation dossier rather than added to the repository by this increment.

[The confirmation protocol](FORWARD_VALIDATION_PROTOCOL.json) is prepared, not started. It requires timestamped future forecasts, a frozen model and one declared final assessment; old forecasts cannot be prospectively registered after their outcomes are known. A new binary challenger requires its own frozen protocol. Economic validation remains a separate stage with explicit execution and cost assumptions.

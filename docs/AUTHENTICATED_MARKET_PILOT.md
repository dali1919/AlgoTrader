# Authenticated market pilot

This opt-in research workflow continues the frozen 100-issuer corpus pilot.
It retrieves primary OHLC, preserves every failed response that contains no
credentials, and audits an independent reference. It does not fit models or
convert source availability into legal/security or joint admission.

## Credentials and limits

Set `TWELVEDATA_API_KEY` outside source control. The collector also accepts a
private, untracked JSON file through `--credentials-file`; its `twelvedata`
field is read in memory and never copied to the output. Never commit that
file, include it in an evidence bundle, or print credential-bearing URLs.
Alpaca probes are separate read-only checks; never use order endpoints for
data qualification. A 401 from an endpoint is not proof of historical data
availability or a diagnosis of why authentication failed.

The registered collector uses daily split-only prices, two bounded windows
shorter than 5,000 sessions, and request end dates one calendar day after the
inclusive target. This boundary was tested against the actual endpoint.
Space Twelve Data calls at least 7.7 seconds apart to respect eight credits
per minute. A quota response stops the run; do not hide it in generic provider
fallback or automatically repeat a campaign indefinitely. Retain a request
budget, source hashes, observation times, adjustment mode and every disposition.
Equal-to-limit pages are rejected as potentially truncated.

```bash
python3 -m unittest discover -s scripts/tests -p 'test_market_*.py'

python3 scripts/collect-market-pilot.py /private/protocol.json /private/primary

python3 scripts/audit-market-pilot.py /private/campaign /private/sessions.json \
  /private/company_tickers.json /private/numerical-audit.json \
  --reference-receipts /private/effective-reference-receipts.json
```

The execution dossier supplies the registered protocol and frozen CIK roster.
Resume requires identical protocol and collector identities and verifies raw
capture hashes. It reuses existing captures; it does not silently retry or
replace blocked windows. Output contains no API key or secret header. The
response-retention guard rejects credential echoes before writing a file.

## Numerical audit versus admission

The audit rechecks raw metadata, dates, duplicate sessions, finite positive
coherent OHLC and all four fields against the fixed additive tolerance
`0.01 + 0.0001 * abs(primary)`. It records gaps, discrepant and off-calendar
rows, and noncash events. Calendar gaps are not compressed into adjacent
training sessions. Individually corroborated subwindows of an imperfect raw
page remain diagnostics until a native scoped admission reparses the exact
sources. Prices are not imputed, averaged or repaired to obtain agreement.
Volume is not qualified by this procedure.

Reference selection must be independent of price agreement or future returns.
Prefer a successful fresh response. If access fails, the separately recorded
selection rule may reuse a successful unchanged reference captured on the
same UTC day. Retain both receipts, source hashes and explicit selection
lineage. Do not silently substitute another provider, currency or entity.

A current ticker/CIK match is only contemporary metadata. Reused tickers,
predecessor/successor mappings and historical share-class continuity require
documentary review. A long numeric series alone cannot admit an old issuer.
Corporate actions and price bases require their own review. Do not weaken
the native source, calendar, event, identity, debt or label-maturity gates to
increase the qualified count.

Use the existing `research/joint-admission` runner only after a reviewed,
hash-bound policy has been prepared. It retains 219-bar warmup, 50 price-only
technical features, complete nine-factor fundamentals and qualified debt,
63/252-session targets and the current 20bps price-return convention. Empty
cohorts, gaps or missing evidence remain blocked. New native observations do
not establish predictive/economic advantage or authorize production use.

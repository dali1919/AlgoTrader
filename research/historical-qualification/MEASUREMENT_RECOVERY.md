# Frozen forecast measurement recovery

The opt-in Python entry point `tools/measurement_recovery.py` recovers historical
outcome measurement across the reviewed MKC, SHW and WMT ordinary share splits.
It reuses the retained October 30 signal/universe diagnostic dossier. It does
not retrain models, rebuild features, admit new forecast decisions, modify the
original dossier, update production databases or change prospective campaigns.

## Financial contract

The fixed experiment is MediumRelativeSPY: next-session open to the 63rd-session
close, USD, split-adjusted OHLC without dividends, multiplicative 20bps cost on
each asset and SPY leg. The result is a price-return difference, not total return
or sector-neutral alpha. Already split-adjusted prices are never adjusted again.

The reviewed policy identifies these first adjusted-trading sessions:

| Security | First adjusted session | Ordinary ratio |
| --- | --- | --- |
| MKC | 2020-12-01 | 2:1 |
| SHW | 2021-04-01 | 3:1 |
| WMT | 2024-02-26 | 3:1 |

The policy binds the exact downloaded issuer HTML, URL, reviewed date/ratio text
and SHA-256. These are explicit manual documentary reviews; matching text is a
replay check, not automated proof of issuer identity or comprehensive corporate
action classification. A changed website download must not silently replace the
reviewed bytes. Preserve the private document captures with their receipts.

Every primary session must match the independently retained calendar. All OHLC
fields across the split security's entire retained series are corroborated with
the secondary capture before that cut is admitted. The unchanged tolerance is
`1e-4 + 1e-5 * max(abs(primary), abs(secondary))`. The corresponding unique vendor
marker must match the reviewed session and ratio. Missing/invalid/duplicate
prices, a different convention or an unknown event cannot be repaired by this
tool. Other vendor markers remain conservative cuts even if omitted by the old
preparation policy.

The full primary/secondary opening-price and held-close audit then covers all
frozen forecast decisions. A holding window needs every expected session, its
corroborated entry open and every held close, plus the exact benchmark leg.
High/low disagreements remain separately counted and do not certify feature
quality. A return-only settlement must never be used to qualify technical
high/low factors. Unmatured outcomes, unreviewed events and ambiguous prices stay
missing with explicit reasons. No provider is selected according to performance.

Distinct-security distributions (including OKE, PPL, APD, DOV and FMC) remain
blocked. They require a dated ledger of distributed positions and their value;
ordinary-split arithmetic is not a valid substitute.

## Offline execution

Use Python 3.10 or later and the standard library only. Extract the original
`AlgoTrader_Diagnostic_Signal_Univers_Risque_2026-10-30.zip` into a private folder.
Place the reviewed issuer captures in a separate folder as `MKC.html`, `SHW.html`
and `WMT.html`. The exact source captures and provider-derived outputs stay in
the private reproduction package, not Git.

```sh
PYTHONPATH=research/historical-qualification/tools python3 -m unittest discover \
  -s research/historical-qualification/tools/tests -v

python3 research/historical-qualification/tools/measurement_recovery.py \
  --dossier /private/original-diagnostic \
  --documents /private/reviewed-issuer-documents \
  --policy research/historical-qualification/ordinary-split-measurement-policy.json \
  --manifest-sha256 31c28b18a69401cdb84d8c5b02cd2e2f132586e5a4b3a273355d62f9669b762c \
  --output /private/new-settlement-directory
```

The output directory must not exist. Each consumed original input is checked
against the hash/size-bound dossier manifest. The report binds that manifest,
the new policy, producer bytes and unchanged forecast file. Issuer captures use
their separate policy-bound hashes. Validation precedes output publication.

Outputs include the qualification report, original-member portfolio cohorts,
recovered outcomes, existing-outcome exceptions, an all-decision settlement audit
with original model identities, and source/document receipts. Original forecasts
and source segments remain byte-identical. The new outcomes are settlement
records only; they do not rewrite historical training labels or admit additional
post-split candidate dates. A future training change needs its own versioned
dataset, producer checks and registered evaluation.

## Real retained-data execution

The reviewed run corroborates 5,490 sessions and 21,960 OHLC fields for each of
the three split securities. It recovers 63 frozen forecast outcomes per security,
189 in total. Complete common portfolio cohorts increase from 43 to 46 out of
52 scheduled dates. The additional dates are 2020-10-05, 2021-01-05 and 2024-01-08.
Five distribution cohorts remain blocked and one cohort remains unmatured at
the original cutoff. All original portfolio members are retained; missing future
returns never trigger replacement selection.

The stricter opening-price audit also quarantines 21 previously measurable daily
forecast outcomes: nine ELV, seven HSY, four CVS and one BBY. These are retained
vendor disagreements, not an adjudication that either vendor is wrong. No
numeric price is overwritten and no tolerance is widened. None of those dates
changes the 43 originally complete scheduled cohorts. Their resolution needs
additional source/venue evidence; they must not silently enter a newly qualified
learning dataset. The detailed exceptions and prices are private.

This is a measurement improvement on reused historical observations. The
remaining gaps still prevent a full-period CAGR, Sharpe or drawdown claim.
No profitability, historical-observed-as-of, global security or predictive
validation is granted. The existing production coverage gates and workflows
remain unchanged; the existing historical Python discovery step runs the new
controls without an additional workflow or solution build.
## Distribution and entry-open follow-up

The figures above describe this unchanged ordinary-split baseline. The separate
[evidence-bound resolution](MEASUREMENT_RESOLUTION.md) adds explicit distributed
position accounting and source-based opening-price adjudication. The final follow-up closes all five scheduled distribution windows and all
21 entry-open exceptions with corroborating evidence; its explicit closure gate
passes for all 51 mature scheduled cohorts.

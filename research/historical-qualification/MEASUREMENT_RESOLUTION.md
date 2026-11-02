# Evidence-bound measurement exception resolution

`tools/measurement_resolution.py` is the follow-up to the unchanged ordinary-split
baseline in [MEASUREMENT_RECOVERY.md](MEASUREMENT_RECOVERY.md). It addresses five
frozen scheduled distribution windows and the 21 entry-open exceptions. It does
not admit a new training dataset, retrain a model, reselect a portfolio or change
an original provider file.

Point 2 is closed for this frozen scheduled measurement scope: all 51 mature
cohorts and all 21 opening exceptions pass the explicit closure gate. The final
cohort is genuinely unmatured at the frozen cutoff. Point 3 has not been started.

## Reviewed settlement contract

The policy fixes next-session open through session 63, USD, and the original
multiplicative `0.998` cost recipe for asset and SPY legs. Ordinary cash dividends
remain excluded. A capital distribution is accounted for as a distinct retained
security, using its dated share entitlement and terminal daily close. This is a
new named settlement convention; it is not a retroactive redefinition of the
original model target or evidence of executable total-return performance.

| Parent | Distributed security | First ex session | Child shares per parent share | Frozen decision | Exit |
| --- | --- | --- | --- | --- | --- |
| OKE | ONE Gas, OGS | 2014-02-03 | 1 / 4 | 2014-01-02 | 2014-04-03 |
| PPL | Original Talen Energy, NYSE TLN | 2015-06-02 | 0.124906 | 2015-04-06 | 2015-07-06 |
| APD | Versum Materials, VSM | 2016-10-03 | 1 / 2 | 2016-07-05 | 2016-10-03 |
| DOV | Apergy, APY | 2018-05-09 | 1 / 2 | 2018-04-05 | 2018-07-05 |
| FMC | Livent, LTHM | 2019-03-04 | 0.935301 | 2019-01-04 | 2019-04-05 |

The frozen parent series already contain synthetic split-like vendor adjustments
for these distributions. Adding the child to that adjusted return would count
part of the distribution twice. The ledger reverses the explicitly reviewed
vendor factor in the pre-event entry price, then values both parent and child.
It refuses later unreviewed vendor basis changes. For a normalized whole
entitlement block of `d` parent shares and `n` distributed shares:

```text
entry parent price = frozen adjusted entry open * reviewed vendor factor
initial value = d * entry parent price
terminal value = d * parent exit close + n * child exit close
net settlement return = terminal value / initial value * 0.998 - 1
```

The vendor factor is distinct from the documented entitlement. Reversing it is a
reconstruction in the retained vendor basis, not independent raw-quote
certification. In particular, a newly retrieved FMC Q4 history uses a different
pre-distribution adjustment; it is not substituted as a raw entry price. An entry
on the first ex session receives no child distribution. Unreviewed events,
invalid/missing parent sessions and non-matured labels remain blocked.

Whole entitlement blocks avoid inventing fractional-share cash-in-lieu prices.
The ratio for PPL uses 62,453 / 500,000, not the rounded 0.1249. These normalized
blocks are return accounting, not proposed account positions. No account tax,
actual fractional-share liquidation, child intraday path or multi-security
execution-cost certification is granted.

## Evidence and admission

The reviewed policy binds each original capture by SHA-256, byte length and URL,
plus historical security identity, valid date range, distribution document and
exact quoted field. The caller must explicitly supply the reviewed policy hash.
Issuer text checks replay a manual documentary review; they do not automatically
establish legal identity or discover all corporate actions.

Child terminal prices come from the public Q4 historical quote service exposed
by issuer websites. The generic route under Elevance's investor-relations host
is a vendor feed; it does not make Elevance the issuer of the other securities.
Two routes to the same Q4/LSEG feed are not independent sources. Corroboration is:

- OGS: retained Yahoo daily chart with exact symbol/currency/timezone checks.
- VSM: Air Products' retained proxy PDF, page 4, dated closing-price footnote,
  separately corroborating the Q4 close. The PDF has a distribution-year typo in
  the surrounding paragraph; the close footnote explicitly identifies
  October 3, 2016 and the SEC completion notice independently fixes the event.
- APY and LTHM: the retained April 2020 Yahoo archive from
  `jacksoncrow/stock-market-dataset`, with its source description and exact
  NYSE symbol/name metadata row. Use `Close`, never dividend-adjusted `Adj Close`.
- Original TLN: Q4 and the public Quiver historical table both report the
  2015-07-06 raw close as 17.31. The parser uses the documented raw-close column,
  never adjusted close, and admits only the reviewed 2015-2016 NYSE security
  vintage. A retained SEC delisting notice binds the original issuer. The
  public table contains later reused-symbol history; those rows and its chained
  performance statistics are excluded. The public table endpoint is exposed by
  the website's normal free-table JavaScript; no premium chart, login or API key
  is used.

The Air Products tax basis document uses VWAP and Dover's uses a high-low
midpoint. Neither is a daily close and neither is used as an exit-price
substitute. A currently reused VSM web symbol referring to a Vietnamese issuer
is also excluded. Delisting, renaming and ticker reuse never justify substituting
another company's prices.

For entry opens, preserve both frozen prices and compare the retained full
precision Q4/LSEG reference to each using the unchanged tolerance
`1e-4 + 1e-5 * max(abs(a), abs(b))`. Accept the reference only if at least one
frozen feed corroborates it. Invalid or non-corroborated Q4 values stay retained.

For exactly the three outstanding exceptions, a supplementary adjudication uses
raw WIKI archive rows: ANTM 2017-03-10 (the historical symbol for frozen ELV),
HSY 2016-11-21 and HSY 2017-02-09. Each archived **open, high, low and close**
corroborates the original primary row under the unchanged tolerance. Preserve the
failed Q4 adjudication inside `originalReference`; it is not overwritten.
Previously admitted Q4 adjudications cannot be overridden by this supplementary
path. No return value is used to select a reference.

The three WIKI rows are an explicit extraction from the complete public Quandl
WIKI archive mirrored by `marketneutral/quandl-wiki-prices-us-equites`. Retain
the ZIP/payload hashes, original CSV header, exact raw lines, line numbers,
field strings, archive metadata and historical SEC identity documents. Use raw
`open/high/low/close`, never `adj_*`. The producer validates these retained
extraction identities and corroborates all four fields. The separate verifier
also checked the three original lines against the entire downloaded 15,389,314-row
CSV payload. The original 2018 WIKI dataset is discontinued; its archive is an
additional historical cross-check, not a current trading-data recommendation.

These are separately retained publisher references. Ultimate upstream ancestry,
exchange auction semantics and global raw-price quality are not certified. Do
not round references to manufacture agreement, select by investment performance,
or promote this historical backfill to an observed-as-of or learning dataset.

## Offline reproduction

Python 3.10+ and the standard library suffice. Extract the original diagnostic
archive and the private follow-up evidence. The ordinary-split issuer captures
are the same reviewed files used by the baseline. No credentials or network are
needed during replay.

```sh
PYTHONPATH=research/historical-qualification/tools python3 -m unittest discover \
  -s research/historical-qualification/tools/tests -v

python3 research/historical-qualification/tools/measurement_resolution.py \
  --dossier /private/original-diagnostic \
  --split-documents /private/split-documents \
  --split-policy research/historical-qualification/ordinary-split-measurement-policy.json \
  --evidence /private/resolution/raw \
  --resolution research/historical-qualification/measurement-resolution-policy.json \
  --manifest-sha256 31c28b18a69401cdb84d8c5b02cd2e2f132586e5a4b3a273355d62f9669b762c \
  --resolution-sha256 dafa69ecaa23ebecdd114a32dd8709711a0278682bcbd3551c6becf2c84f25cf \
  --output /private/new-resolution-output \
  --require-closure
```

The output must not exist. The tool first regenerates the unchanged strict
ordinary-split baseline from frozen inputs. It publishes a separate full audit,
source receipts, entry-open adjudications, distribution ledgers, original-member
cohorts, exact policy and a report. Models, decisions, original labels and all
source captures remain intact. Other daily forecasts crossing distributions
remain blocked outside the five explicitly reviewed scheduled windows.

## Closure criteria and retained result

The retained replay produces 51 complete common cohorts out of 52 scheduled
dates: every matured cohort is measured, and the last remains genuinely
unmatured at the original cutoff. All five scheduled distribution windows and
all 21 identified opening exceptions are resolved. The result has no remaining
blocked scheduled cohorts or unresolved entries. The 50 previously complete
cohorts preserve identical members and returns.

The original 43 complete cohorts increased to 46 with ordinary-split recovery,
then 50 in the first distribution follow-up, and finally 51 with the corroborated
old-TLN close. The 189 ordinary-split outcomes and five scheduled distribution
outcomes yield 194 originally missing outcomes recovered. This is not a claim
that every other daily distribution-crossing label is now admitted.

`--require-closure` exits unsuccessfully unless `measurementClosure.closed` is
true. The gate requires exactly 52 scheduled cohorts, all 51 mature cohorts
measured, one unmatured cohort, all five distribution windows measured and all
21 entry opens corroborated. Reference-only values, invalid records, an omitted
case or an empty dataset cannot satisfy the gate. It does not grant training
admission, prospective validation or production activation; point 3 stays
unstarted until separately requested.

The local historical suite has 60 passing controls, including eight additional
archive, historical-identity, raw-field, provenance and closure boundary tests.
The independently written Decimal verifier checks all 621 original payloads,
43 external captures, 53,458 unchanged frozen forecast/model identities, every
measured daily outcome and every portfolio mean. It also confirms that all 50
previously complete cohorts are byte-for-byte equivalent as decoded records.

Code and tests stay in Git; private source captures and derived ledgers stay in
the reproduction dossier. The full public WIKI download is identified by its
hash and extraction recipe; the three exact reviewed rows are retained with the
small evidence package. Reacquiring that large public archive is needed only to
repeat full-payload extraction verification, not for normal offline settlement.

The new input policy and producer are hash-bound in the report. The original
failed Q4 values and prior incomplete reports remain available as evidence.
Unchanged data-quality/maturity rules and explicitly bounded scope distinguish
this closure from an unqualified certification of all market history.

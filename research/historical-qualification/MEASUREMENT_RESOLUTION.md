# Evidence-bound measurement exception resolution

`tools/measurement_resolution.py` is the follow-up to the unchanged ordinary-split
baseline in [MEASUREMENT_RECOVERY.md](MEASUREMENT_RECOVERY.md). It addresses five
frozen scheduled distribution windows and the 21 entry-open exceptions. It does
not admit a new training dataset, retrain a model, reselect a portfolio or change
an original provider file. Full closure remains blocked by the evidence gaps
listed below; do not treat this increment as approval for the next research step.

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
- Original TLN: a Q4 reference exists, but no independent exact-date quote is
  retained. It produces `referenceNetReturn` only and stays excluded from all
  measured portfolio metrics. Current NASDAQ TLN is not the old NYSE security.

The Air Products tax basis document uses VWAP and Dover's uses a high-low
midpoint. Neither is a daily close and neither is used as an exit-price
substitute. A currently reused VSM web symbol referring to a Vietnamese issuer
is also excluded. Delisting, renaming and ticker reuse never justify substituting
another company's prices.

For entry opens, preserve both frozen prices and compare the retained full
precision Q4/LSEG reference to each using the unchanged tolerance
`1e-4 + 1e-5 * max(abs(a), abs(b))`. Accept the reference only if at least one
frozen feed corroborates it. An invalid OHLC range or a third price that matches
neither feed remains unresolved. Do not round references to manufacture
agreement, select by investment performance, or certify opening-auction venue
semantics from this historical backfill.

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
  --resolution-sha256 858872d73379cb5035b7861ab33d8eed483884fc06c6c950d6ea9f5b829ea1de \
  --output /private/new-resolution-output
```

The output must not exist. The tool first regenerates the unchanged strict
ordinary-split baseline from frozen inputs. It publishes a separate full audit,
source receipts, entry-open adjudications, distribution ledgers, original-member
cohorts, exact policy and a report. Models, decisions, original labels and all
source captures remain intact. Other daily forecasts crossing distributions
remain blocked outside the five explicitly reviewed scheduled windows.

## Closure criteria and retained result

The retained run increases complete common cohorts from 46 to 50 of 52 scheduled
dates (43 before ordinary-split recovery). Four additional scheduled windows
become measured; PPL remains blocked and one final cohort is immature at the
original cutoff. All 46 previously complete cohorts retain identical members and
returns. The four distribution outcomes are additional to the 189 ordinary-split
outcomes, not a claim that all daily distribution-crossing labels are recovered.

Of 21 opening exceptions, 18 become corroborated settlements. Three remain
quarantined:

| Security / entry | Remaining evidence gap | Acceptance criterion |
| --- | --- | --- |
| ELV / 2017-03-10 | Q4 166.975 corroborates neither frozen open under the unchanged tolerance | Retain an independently documented opening-price convention and corroborating exact-date quote |
| HSY / 2016-11-21 | Q4 97.942 corroborates neither frozen open under the unchanged tolerance | Same; no arbitrary rounding or tolerance increase |
| HSY / 2017-02-09 | Reference open 106.98 is below its stated daily low 107.23 | Obtain a coherent dated OHLC record with documented venue semantics |
| Old NYSE TLN / 2015-07-06 | Q4 close 17.31 has no independent retained quote | Obtain the old security's independently sourced daily close and identity; never substitute current TLN |

The three open exceptions are daily forecasts outside the scheduled common
cohorts. Their quarantine does not remove an originally complete scheduled
portfolio. A source gap is not a software failure that can be fixed by inventing
a price. Point 2 is therefore improved but **not fully closed**. Keep point 3 on
hold until these specific acceptance criteria are met, or a separately explicit
research-scope decision is made. Current-vintage reconstruction, incomplete
period coverage, fixed cost assumptions and reused research samples do not prove
prospective alpha, trading profitability or production readiness.

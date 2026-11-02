"""Resolve frozen Medium63 measurement exceptions using retained, hash-bound evidence.

An independent price is still required: reference-only valuations never enter
measured portfolio returns. No provider capture or forecast is overwritten.
"""
import argparse
from collections import Counter
import csv
from datetime import datetime
import io
import json
from pathlib import Path
import re
import tempfile

import measurement_recovery as recovery

RULE = 'FrozenOutcomeDistributionAndOpenResolution-v1'


def q4_quotes(data):
    """Q4 HistoricalDate is a venue-local date, not a UTC price timestamp."""
    rows = []
    for row in data['GetStockQuoteHistoricalListResult']:
        day = datetime.strptime(row['HistoricalDate'].split()[0], '%m/%d/%Y').date().isoformat()
        rows.append(dict(session=day, open=row['Open'], high=row['High'], low=row['Low'], close=row['Last']))
    return recovery.bar_index(sorted(rows, key=lambda row: row['session']))


def csv_quotes(data):
    # Adj Close includes cash dividends and must never be substituted for Close.
    rows = [dict(session=row['Date'], **{f: float(row[f.title()]) for f in recovery.FIELDS})
            for row in csv.DictReader(io.StringIO(data.decode('utf-8')))]
    return recovery.bar_index(rows)


def archive_quotes(data, metadata, identity):
    rows = list(csv.DictReader(io.StringIO(metadata.decode('utf-8'))))
    matches = [r for r in rows if r['Symbol'] == identity['symbol']]
    if (len(matches) != 1 or matches[0]['Listing Exchange'] != 'N'
            or not matches[0]['Security Name'].casefold().startswith(identity['name'].casefold())):
        raise ValueError('Exact archived NYSE symbol/name identity required')
    return csv_quotes(data)


def wiki_quotes(data, symbol):
    """Replay exact unadjusted rows selected from the retained WIKI archive."""
    if any(re.fullmatch('[0-9a-f]{64}',data.get(key,'')) is None
           for key in ['archiveSha256','payloadSha256']):
        raise ValueError('Full archive and payload identities required')
    fields = data['header'].split(',')
    if fields[:6] != ['ticker','date','open','high','low','close']:
        raise ValueError('Original WIKI raw-column schema required')
    rows = []
    for record in data['rows']:
        original = next(csv.reader([record['rawLine']]))
        values = record['values']
        if (len(original) != len(fields) or dict(zip(fields,original)) != values
                or record['symbol'] != values['ticker'] or record['session'] != values['date']
                or isinstance(record['lineNumber'],bool) or not isinstance(record['lineNumber'],int)
                or record['lineNumber'] < 2):
            raise ValueError('Archive row identity or original line mismatch')
        if values['ticker'] != symbol:
            continue
        day = datetime.strptime(values['date'],'%Y-%m-%d').date().isoformat()
        rows.append(dict(session=day,**{f:float(values[f]) for f in recovery.FIELDS}))
    if not rows:
        raise ValueError('Reviewed historical symbol absent from archive rows')
    return recovery.bar_index(sorted(rows,key=lambda row:row['session']))


def adjudicate_archived_open(primary_bar, secondary, archive, entry, original_reference):
    if 'acceptedOpen' in original_reference:
        raise ValueError('Supplementary archive must resolve an outstanding exception only')
    quote = archive.get(entry)
    if quote is None:
        return dict(status='MissingReferenceSession',originalReference=original_reference)
    if any(not recovery.agrees(primary_bar[f],quote[f]) for f in recovery.FIELDS):
        return dict(status='ArchivePriceDisagreement',originalReference=original_reference)
    result = adjudicate_open(primary_bar['open'],secondary,quote['open'])
    return dict(result,originalReference=original_reference,archiveComparedFields=4)


def quiver_quotes(data, identity):
    """Read the public table's raw-close column, within one historical security."""
    if data['ticker'] != identity['symbol'] or data['trading_days'] != len(data['rows']):
        raise ValueError('Public history symbol or row-count mismatch')
    rows = []
    for row in data['rows']:
        if len(row) != 8:
            raise ValueError('Reviewed public price-row schema required')
        day = datetime.strptime(row[0],'%Y-%m-%d').date().isoformat()
        if identity['validFrom'] <= day <= identity['validThrough']:
            rows.append(dict(session=day,**dict(zip(recovery.FIELDS,row[1:5]))))
    if not rows:
        raise ValueError('No quotes in reviewed security vintage')
    return recovery.bar_index(rows)


def measurement_closure(cohorts, adjudications, ledgers):
    measured = sum(v['status']=='PairedMeasured' for v in cohorts)
    unmatured = sum(v['status']=='UnmaturedAtCutoff' for v in cohorts)
    accepted = sum('acceptedOpen' in v and v['status'] in
                   ('CorroboratedPrimary','CorroboratedSecondary','CorroboratedBoth')
                   for v in adjudications)
    distributions = sum(v['settlement']['status']=='Measured' for v in ledgers)
    closed = (len(cohorts)==52 and measured==51 and unmatured==1
              and len(adjudications)==accepted==21 and len(ledgers)==distributions==5)
    return dict(closed=closed,scope='Frozen scheduled Medium63 measurement and the 21 identified entry exceptions',
                measuredMatureCohorts=measured,unmaturedCohorts=unmatured,
                resolvedEntryOpens=accepted,measuredDistributionWindows=distributions,
                point3Started=False,trainingAdmissionGranted=False,prospectiveValidationGranted=False)


def evidence_reader(root, manifest):
    if not manifest or any(not entry['url'].startswith('https://') for entry in manifest.values()):
        raise ValueError('Retained HTTPS source receipts required')
    return recovery.BoundReader(root, manifest)


def adjudicate_open(primary, secondary, reference):
    recovery.positive(reference)
    primary_agrees = recovery.agrees(primary, reference)
    secondary_agrees = recovery.agrees(secondary, reference)
    result = dict(primary=primary, secondary=secondary, referenceOpen=reference)
    if not primary_agrees and not secondary_agrees:
        return dict(result, status='ReferenceOnly')
    status = 'CorroboratedBoth' if primary_agrees and secondary_agrees else (
        'CorroboratedPrimary' if primary_agrees else 'CorroboratedSecondary')
    return dict(result, status=status, acceptedOpen=reference)


def adjudicate_reference(primary, secondary, data, entry):
    try:
        quotes = q4_quotes(data)
    except ValueError as error:
        return dict(status='InvalidReferenceData',primary=primary,secondary=secondary,reason=str(error))
    if entry not in quotes:
        return dict(status='MissingReferenceSession',primary=primary,secondary=secondary)
    return adjudicate_open(primary,secondary,quotes[entry]['open'])


def distribution_ledger(decision, horizon, calendar, bars, quotes, event, child, cutoff, cuts, invalid):
    ex_day = event['firstExSession']
    baseline = recovery.settle(decision, horizon, calendar, bars, quotes, cuts, invalid, {ex_day}, cutoff)
    if baseline['status'] != 'Measured':
        return baseline
    entry, end = baseline['entry'], baseline['exit']
    if not decision < ex_day <= end:
        raise ValueError('Exactly one in-window reviewed distribution required')
    if entry >= ex_day:
        return dict(baseline, ledger=dict(parentUnits=1, childUnits=0,
                    entryParentPrice=bars[entry]['open'], exitParentPrice=bars[end]['close']))
    for key, expected in [('securityId',event['childSecurityId']), ('session',end), ('currency','USD'), ('field','close')]:
        if child[key] != expected:
            raise ValueError('Child security vintage/date/currency/closing-field mismatch')
    numerator, denominator = event['numerator'], event['denominator']
    if any(isinstance(v,bool) or not isinstance(v,int) or v <= 0 for v in [numerator,denominator]):
        raise ValueError('Positive integer share entitlement required')
    factor = recovery.positive(event['vendorNumerator'])/recovery.positive(event['vendorDenominator'])
    if factor <= 1:
        raise ValueError('Reviewed synthetic distribution adjustment required')
    # These scopes have no later marker: reverse the vendor synthetic adjustment
    # only in the entry price, then retain the distinct security explicitly.
    entry_price = bars[entry]['open']*factor
    exit_price = bars[end]['close']
    child_close = recovery.positive(child['value'])
    initial = denominator*entry_price
    terminal = denominator*exit_price + numerator*child_close
    net = terminal/initial*.998-1
    ledger = dict(parentUnits=denominator, childUnits=numerator, entryParentPrice=entry_price,
                  exitParentPrice=exit_price, childClose=child_close, initialValue=initial,
                  terminalValue=terminal, reversedVendorFactor=factor,
                  cashDividendsIncluded=False, fractionalShareCashInLieuMode='WholeEntitlementBlock')
    details = dict(entry=entry, exit=end, ledger=ledger, bridgedDistributions=[ex_day])
    if child.get('independentValue') is None:
        return dict(details, status='AwaitingIndependentChildQuote', referenceNetReturn=net)
    if not recovery.agrees(child_close,child['independentValue']):
        return dict(details, status='ChildPriceDisagreement', independentChildClose=child['independentValue'])
    return dict(baseline, **details, netReturn=net)


def read_document(reader, review):
    data = reader.read(review['path'])
    if review['format'] == 'html':
        parser = recovery.DocumentText(); parser.feed(data.decode('utf-8'))
        text = ' '.join(' '.join(parser.parts).split())
    elif review['format'] == 'text':
        text = ' '.join(data.decode('utf-8').split())
    else:
        raise ValueError('Reviewed HTML or retained text required')
    if not review['requiredText'] or any(term.casefold() not in text.casefold() for term in review['requiredText']):
        raise ValueError('Reviewed source claim absent')
    return text


def run(dossier, split_documents, split_policy, evidence, resolution_path, output,
        manifest_sha256, resolution_sha256):
    output = Path(output)
    if output.exists():
        raise ValueError('New output directory required; earlier evidence is immutable')
    policy_bytes = Path(resolution_path).read_bytes()
    if recovery.digest(policy_bytes) != resolution_sha256:
        raise ValueError('Reviewed resolution policy identity mismatch')
    policy = json.loads(policy_bytes)
    if (policy['rule'] != RULE or policy['horizonSessions'] != 63 or policy['cutoff'] != '2026-10-28'
            or policy['costMultiplier'] != .998 or policy['scope'] != 'FrozenForecastSettlementOnly'):
        raise ValueError('Only the frozen settlement scope is supported')
    reader = evidence_reader(evidence,policy['sources'])
    if len({(v['parent'],v['decision']) for v in policy['distributions']}) != len(policy['distributions']):
        raise ValueError('Duplicate distribution scope')
    if len({(v['symbol'],v['decision']) for v in policy['entryOpens']}) != len(policy['entryOpens']):
        raise ValueError('Duplicate open adjudication scope')
    # Always regenerate the unchanged strict split ledger; never trust a mutable
    # prior results file as the authority for frozen forecasts or membership.
    with tempfile.TemporaryDirectory() as temporary:
        base = Path(temporary)/'baseline'
        report = recovery.run(dossier,split_documents,split_policy,base,manifest_sha256)
        original_rows = [json.loads(line) for line in (base/'outcome-audit.jsonl').read_text().splitlines()]
        baseline_receipts = json.loads((base/'input-receipts.json').read_text())
        cohorts = json.loads((base/'cohorts.json').read_text())
    source = recovery.BoundReader(dossier,{v['path']:v for v in json.loads((Path(dossier)/'file-manifest.json').read_bytes())})
    prefix = 'prior/previous/'
    calendar = [v['session'] for v in source.json(prefix+'expansion/fundamental-expand/previous/extracted/joint-scope/sessions.json')]
    bars = {}
    for segment in source.json(prefix+'source-segments.json'):
        item = segment['series']
        bars.setdefault(item['symbol'],{}).update(recovery.bar_index(item['bars']))
    preparation = {v['symbol']:v for v in source.json(prefix+'price-preparation-proof.json')}
    quotes,markers = {},{}
    for symbol in {v['symbol'] for v in policy['entryOpens']} | {v['parent'] for v in policy['distributions']}:
        quotes[symbol],markers[symbol] = recovery.yahoo_chart(source.json(prefix+'events/'+symbol+'.json'),symbol)
    spy = recovery.bar_index(source.json('prior/benchmark-series.json')['bars'])
    spy_quotes,spy_markers = recovery.yahoo_chart(source.json('prior/benchmark/yahoo-SPY.json'),'SPY')
    outcomes = {(v['symbol'],v['decision']):v for v in original_rows}
    before = {k:json.dumps(v['settlement'],sort_keys=True) for k,v in outcomes.items()}
    adjudications,ledgers = [],[]
    for review in policy['entryOpens']:
        symbol,day,entry = review['symbol'],review['decision'],review['entry']
        if calendar[calendar.index(day)+1] != entry:
            raise ValueError('Open adjudication must use next-session execution')
        row = outcomes[(symbol,day)]
        old = row['settlement']
        expected = [dict(session=entry,field='open',primary=bars[symbol][entry]['open'],secondary=quotes[symbol][entry]['open'])]
        if old.get('status') != 'PriceDisagreement' or old.get('disagreements') != expected:
            raise ValueError('Adjudication must match the sole retained entry-open exception')
        result = adjudicate_reference(expected[0]['primary'],expected[0]['secondary'],
                                      reader.json(review['sourcePath']),entry)
        if 'supplementaryPath' in review:
            if result['status'] != review['expectedOriginalReferenceStatus']:
                raise ValueError('Supplementary evidence must match the reviewed outstanding exception')
            lineage = reader.json(review['archiveLineagePath'])
            if 'Quandl' not in lineage['description'] or lineage['ref'] != 'marketneutral/quandl-wiki-prices-us-equites':
                raise ValueError('Reviewed WIKI archive lineage required')
            archive = reader.json(review['supplementaryPath'])
            provenance = reader.json(review['extractionReceiptPath'])
            if archive['archiveSha256'] != provenance['zipSha256'] or archive['payloadSha256'] != provenance['payloadSha256']:
                raise ValueError('Archive extraction provenance mismatch')
            read_document(reader,review['historicalIdentityReview'])
            archived = wiki_quotes(archive,review['historicalSymbol'])
            result = adjudicate_archived_open(bars[symbol][entry],expected[0]['secondary'],archived,entry,result)
        adjudications.append(dict(review,**result))
        if 'acceptedOpen' not in result:
            continue
        # All 63 closes were already independently corroborated in the baseline.
        end = calendar[calendar.index(day)+63]
        benchmark = recovery.settle(day,63,calendar,spy,spy_quotes,[m['session'] for m in spy_markers],[],set(),policy['cutoff'])
        if benchmark['status'] != 'Measured':
            raise ValueError('Benchmark must remain independently measured')
        net = bars[symbol][end]['close']/result['acceptedOpen']*.998-1
        row['settlement'] = dict(status='Measured',entry=entry,exit=end,netReturn=net,
            benchmarkReturn=benchmark['netReturn'],excessReturn=net-benchmark['netReturn'],
            adjudicationStatus=result['status'],rule=RULE)
    for event in policy['distributions']:
        symbol,day = event['parent'],event['decision']
        read_document(reader,event['documentReview'])
        for additional in event.get('additionalReviews',[]):
            read_document(reader,additional)
        identity = event['identity']
        if identity['symbol'] != event['child'] or identity['exchange'] != 'XNYS' or identity['currency'] != 'USD':
            raise ValueError('Reviewed historical child identity required')
        end = calendar[calendar.index(day)+63]
        if not identity['validFrom'] <= event['firstExSession'] <= end <= identity['validThrough']:
            raise ValueError('Child quote outside the reviewed security vintage')
        matching = [m for m in markers[symbol] if m['session'] == event['firstExSession']]
        if matching != [dict(session=event['firstExSession'],numerator=event['vendorNumerator'],denominator=event['vendorDenominator'])]:
            raise ValueError('Exact reviewed synthetic vendor marker required')
        if any(m['session'] > event['firstExSession'] for m in markers[symbol]):
            raise ValueError('Unreviewed later vendor basis change prevents share-unit reconstruction')
        child_quotes = q4_quotes(reader.json(event['childSourcePath']))
        independent = None
        kind = event['independentKind']
        if kind == 'YahooChart':
            independent = recovery.yahoo_chart(reader.json(event['independentPath']),event['child'])[0].get(end,{}).get('close')
        elif kind == 'YahooArchiveCSV':
            independent = archive_quotes(reader.read(event['independentPath']),
                reader.read(event['archiveIdentityPath']),identity).get(end,{}).get('close')
            lineage = reader.json(event['archiveLineagePath'])
            description = lineage['description']
            if 'Yahoo finance' not in description or 'Close** - close price adjusted for splits' not in description:
                raise ValueError('Retained archive lineage and close convention required')
        elif kind == 'IssuerDocumentClose':
            text = read_document(reader,event['closeReview'])
            reader.read(event['closePdfPath'])
            match = re.search(r'October 3, 2016 closing price of \$(\d+\.\d+)',text)
            if end != '2016-10-03' or match is None:
                raise ValueError('Exact dated issuer closing-price claim required')
            independent = float(match.group(1))
        elif kind == 'QuiverPublicHistoricalTable':
            read_document(reader,event['historicalIdentityReview'])
            independent = quiver_quotes(reader.json(event['independentPath']),identity).get(end,{}).get('close')
        elif kind != 'Unavailable':
            raise ValueError('Unsupported independent price lineage')
        child = dict(session=end,securityId=event['childSecurityId'],currency='USD',field='close',
                     value=child_quotes[end]['close'],independentValue=independent)
        proof = preparation[symbol]
        cuts = sorted(set(proof['conservativeEventCuts']) | {m['session'] for m in markers[symbol]})
        value = distribution_ledger(day,63,calendar,bars[symbol],quotes[symbol],event,child,policy['cutoff'],cuts,proof['invalidOrDuplicate'])
        if outcomes[(symbol,day)]['settlement']['status'] != 'UnknownEventCut':
            raise ValueError('Distribution resolution must start from a frozen event-cut exception')
        if value['status'] == 'Measured':
            benchmark = recovery.settle(day,63,calendar,spy,spy_quotes,[m['session'] for m in spy_markers],[],set(),policy['cutoff'])
            if benchmark['status'] != 'Measured':
                raise ValueError('Unverified benchmark')
            value.update(benchmarkReturn=benchmark['netReturn'],excessReturn=value['netReturn']-benchmark['netReturn'],rule=RULE)
        outcomes[(symbol,day)]['settlement'] = value
        ledgers.append(dict(parent=symbol,child=event['child'],decision=day,settlement=value))
    revised = []
    for cohort in cohorts:
        if 'portfolios' not in cohort:
            revised.append(cohort); continue
        portfolios = {}
        day = cohort['decision']
        for name,old in cohort['portfolios'].items():
            members = old['symbols']
            legs = [outcomes[(s,day)]['settlement'] for s in members]
            blocked = [dict(symbol=s,status=v['status']) for s,v in zip(members,legs) if v['status'] != 'Measured']
            value = None if blocked else sum(v['netReturn'] for v in legs)/len(legs)
            market = None if blocked else legs[0]['benchmarkReturn']
            portfolios[name] = dict(symbols=members,netReturn=value,benchmarkReturn=market,
                excessReturn=None if blocked else value-market,blockedLegs=blocked)
        revised.append(dict(decision=day,originalStatus=cohort['originalStatus'],
            status='PairedMeasured' if all(v['netReturn'] is not None for v in portfolios.values()) else 'UnverifiableSelectedTarget',portfolios=portfolios))
    changed = [dict(symbol=k[0],decision=k[1],settlement=v['settlement']) for k,v in outcomes.items()
               if json.dumps(v['settlement'],sort_keys=True) != before[k]]
    final = dict(rule=RULE,temporalMode='HistoricalReconstruction',trainingDataChanged=False,forecastsChanged=False,
        productionActivation=False,predictiveValidation='NotEstablished',manifestSha256=manifest_sha256,
        resolutionSha256=resolution_sha256,forecastSha256=report['forecastSha256'],producerSha256=recovery.digest(Path(__file__).read_bytes()),
        baselineCohorts=report['revisedCohorts'],revisedCohorts=dict(Counter(c['status'] for c in revised)),
        entryOpenStatus=dict(Counter(a['status'] for a in adjudications)),
        distributionStatus=dict(Counter(v['settlement']['status'] for v in ledgers)),
        changedOutcomes=len(changed),scope='Five frozen scheduled distribution windows and 21 entry-open exceptions only',
        remainingBlocked=[v['decision'] for v in revised if v['status']=='UnverifiableSelectedTarget'],
        unresolvedEntryOpens=[dict(symbol=v['symbol'],entry=v['entry'],referenceOpen=v.get('referenceOpen'),status=v['status']) for v in adjudications if 'acceptedOpen' not in v],
        limits=['No future-label maturity bypass or source tolerance change',
                'Other daily distribution-crossing labels remain blocked outside the five reviewed scheduled windows',
                'Synthetic factor reconstruction uses the retained vendor basis; not a raw-price or total-return certification',
                'Normalized whole entitlement blocks; no account-specific fractional-share liquidation or tax modeling',
                'Frozen 0.998 cost multiplier retained; no executable multi-security cost model or prospective alpha claim',
                'Reference-only prices never enter measured cohorts'])
    final['measurementClosure'] = measurement_closure(revised,adjudications,ledgers)
    output.mkdir(parents=True)
    for name,value in [('report.json',final),('cohorts.json',revised),('entry-open-adjudications.json',adjudications),
                       ('distribution-ledgers.json',ledgers),('changed-outcomes.json',changed),('evidence-receipts.json',reader.receipts),
                       ('original-input-receipts.json',baseline_receipts),('split-baseline-report.json',report)]:
        (output/name).write_text(json.dumps(value,indent=2,allow_nan=False)+'\n')
    (output/'resolution.json').write_bytes(policy_bytes)
    with (output/'outcome-audit.jsonl').open('w') as stream:
        for row in original_rows:
            stream.write(json.dumps(row,separators=(',',':'),allow_nan=False)+'\n')
    return final


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ['dossier','split-documents','split-policy','evidence','resolution','output','manifest-sha256','resolution-sha256']:
        parser.add_argument('--'+name,required=True)
    parser.add_argument('--require-closure',action='store_true',help='Exit unsuccessfully unless every frozen closure criterion passes')
    args = parser.parse_args()
    report = run(args.dossier,args.split_documents,args.split_policy,args.evidence,args.resolution,args.output,
                 args.manifest_sha256,args.resolution_sha256)
    print(json.dumps(report))
    if args.require_closure and not report['measurementClosure']['closed']:
        raise SystemExit(2)


if __name__ == '__main__':
    main()

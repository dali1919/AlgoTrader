"""Settle frozen forecasts without changing models, features or original evidence.

This is historical price-return measurement, not training-data or live admission.
Only explicitly documented ordinary splits can bridge a conservative event cut.
"""
import argparse
from collections import Counter, defaultdict
from datetime import datetime, timezone
import hashlib
from html.parser import HTMLParser
import json
import math
from pathlib import Path

FIELDS = ('open', 'high', 'low', 'close')
RULE = 'FrozenOutcomeOrdinarySplitRecovery-v1'


def digest(data):
    return hashlib.sha256(data).hexdigest()


def positive(value):
    if isinstance(value, bool) or not isinstance(value, (int, float)) or not math.isfinite(value) or value <= 0:
        raise ValueError('Finite positive numeric price or ratio required')
    return value


def agrees(a, b):
    a, b = positive(a), positive(b)
    return abs(a-b) <= 1e-4 + 1e-5 * max(abs(a), abs(b))


def sessions(calendar):
    if not calendar or calendar != sorted(set(calendar)):
        raise ValueError('A nonempty independently retained ordered session calendar is required')
    for day in calendar:
        if datetime.strptime(day, '%Y-%m-%d').date().isoformat() != day:
            raise ValueError('ISO sessions required')


def bar_index(bars):
    result = {}
    for bar in bars:
        day = bar['session']
        if day in result:
            raise ValueError('Duplicate primary session')
        values = {f: positive(bar[f]) for f in FIELDS}
        if values['low'] > min(values['open'], values['close']) or values['high'] < max(values['open'], values['close']):
            raise ValueError('Incoherent OHLC')
        result[day] = bar
    if list(result) != sorted(result):
        raise ValueError('Primary bars must be chronologically ordered')
    return result


class DocumentText(HTMLParser):
    def __init__(self):
        super().__init__()
        self.parts = []

    def handle_data(self, data):
        self.parts.append(data)


def qualify_split(event, document, markers, series, quotes, calendar):
    sessions(calendar)
    if event['type'] != 'OrdinaryShareSplit' or positive(event['numerator']) / positive(event['denominator']) <= 1:
        raise ValueError('Only explicitly reviewed forward ordinary share splits are supported')
    if series['symbol'] != event['symbol'] or series['currency'] != 'USD' or series['priceConvention'] != 'SplitAdjustedOHLCNoDividends':
        raise ValueError('Exact split-adjusted USD identity required; never adjust prices twice')
    if digest(document) != event['documentSha256']:
        raise ValueError('Issuer document checksum mismatch')
    parsed = DocumentText()
    parsed.feed(document.decode('utf-8'))
    text = ' '.join(' '.join(parsed.parts).split()).casefold()
    if not event['requiredText'] or any(' '.join(term.split()).casefold() not in text for term in event['requiredText']):
        raise ValueError('Reviewed issuer claim absent from retained document')
    day = event['firstExSession']
    matching = [m for m in markers if m['session'] == day]
    if len(matching) != 1 or positive(matching[0]['numerator']) / positive(matching[0]['denominator']) != event['numerator']/event['denominator']:
        raise ValueError('Unique corroborating effective-session and ratio marker required')
    bars = bar_index(series['bars'])
    if set(bars) != set(calendar) or day not in bars or calendar.index(day) == 0:
        raise ValueError('Complete calendar coverage before and after split required')
    mismatches = []
    for date, bar in bars.items():
        quote = quotes.get(date)
        for field in FIELDS:
            if quote is None or quote.get(field) is None or not agrees(bar[field], quote[field]):
                mismatches.append(dict(session=date, field=field))
    return dict(symbol=event['symbol'], firstExSession=day,
                status='BlockedPriceDisagreement' if mismatches else 'QualifiedForFrozenOutcomeSettlement',
                comparedFields=len(bars)*4, mismatches=mismatches,
                otherMarkerSessions=sorted({m['session'] for m in markers if m['session'] != day}),
                priceAdjustmentApplied=False, historicalObservedAvailabilityCertified=False)


def settle(decision, horizon, calendar, bars, quotes, cuts, invalid, allowed, cutoff):
    if isinstance(horizon, bool) or not isinstance(horizon, int) or horizon < 1:
        raise ValueError('Positive session horizon required')
    i = calendar.index(decision)
    if i+horizon >= len(calendar) or calendar[i+horizon] > cutoff:
        return dict(status='UnmaturedAtCutoff')
    held = calendar[i+1:i+horizon+1]
    end = held[-1]
    blockers = sorted(d for d in cuts if decision < d <= end and d not in allowed)
    if blockers:
        return dict(status='UnknownEventCut', sessions=blockers)
    if any(decision < d <= end for d in invalid):
        return dict(status='InvalidPrimarySession')
    if any(d not in bars or d not in quotes for d in held):
        return dict(status='MissingSession')
    disagreements = []
    intraday = 0
    for day in held:
        bar, quote = bars[day], quotes[day]
        for field in FIELDS:
            try:
                good = agrees(bar[field], quote[field])
            except (ValueError, TypeError, KeyError):
                good = False
            if not good:
                if field == 'close' or (day == held[0] and field == 'open'):
                    disagreements.append(dict(session=day, field=field,
                                              primary=bar.get(field), secondary=quote.get(field)))
                elif field in ('high', 'low'):
                    intraday += 1
    if disagreements:
        return dict(status='PriceDisagreement', disagreements=disagreements)
    result = bars[end]['close'] / bars[held[0]]['open'] * .998 - 1
    if not math.isfinite(result):
        raise ValueError('Nonfinite return refused')
    return dict(status='Measured', entry=held[0], exit=end, netReturn=result,
                intradayDisagreements=intraday,
                bridgedSplits=sorted(d for d in cuts if decision < d <= end and d in allowed))


def portfolio_return(members, day, outcomes):
    if not members or len(members) != len(set(members)):
        raise ValueError('Distinct frozen portfolio members required')
    legs = [outcomes[(symbol, day)] for symbol in members]
    if any(leg['status'] != 'Measured' for leg in legs):
        return None
    return sum(leg['netReturn'] for leg in legs)/len(legs)


class BoundReader:
    def __init__(self, root, manifest):
        self.root = Path(root).resolve()
        self.manifest = manifest
        self.receipts = {}

    def read(self, relative):
        path = (self.root/relative).resolve()
        if not path.is_relative_to(self.root) or relative not in self.manifest:
            raise ValueError('Unlisted or escaping source path')
        data = path.read_bytes()
        expected = self.manifest[relative]
        if digest(data) != expected['sha256'] or len(data) != expected['bytes']:
            raise ValueError('Frozen input checksum or size mismatch: '+relative)
        self.receipts[relative] = expected
        return data

    def json(self, path):
        return json.loads(self.read(path))


def yahoo_chart(data, symbol):
    chart = data['chart']
    if chart.get('error') is not None or len(chart['result']) != 1:
        raise ValueError('One successful secondary chart required')
    chart = chart['result'][0]
    meta = chart['meta']
    if meta['symbol'] != symbol or meta['currency'] != 'USD' or meta['dataGranularity'] != '1d' or meta['exchangeTimezoneName'] != 'America/New_York':
        raise ValueError('Secondary symbol/currency/frequency/timezone mismatch')
    raw = chart['indicators']['quote'][0]
    if any(len(raw[f]) != len(chart['timestamp']) for f in FIELDS):
        raise ValueError('Secondary OHLC arrays are misaligned')
    quotes = {}
    for i, ts in enumerate(chart['timestamp']):
        day = datetime.fromtimestamp(ts, timezone.utc).date().isoformat()
        if day in quotes:
            raise ValueError('Duplicate secondary session')
        quotes[day] = {f: raw[f][i] for f in FIELDS}
    markers = [dict(session=datetime.fromtimestamp(m['date'], timezone.utc).date().isoformat(),
                    numerator=m['numerator'], denominator=m['denominator'])
               for m in chart.get('events', {}).get('splits', {}).values()]
    return quotes, markers


def run(dossier, documents, policy_path, output, manifest_sha256):
    root, documents, output = Path(dossier), Path(documents), Path(output)
    if output.exists():
        raise ValueError('A new output directory is required; prior evidence is immutable')
    manifest_bytes = (root/'file-manifest.json').read_bytes()
    if digest(manifest_bytes) != manifest_sha256:
        raise ValueError('Original dossier manifest must match the declared frozen identity')
    entries = json.loads(manifest_bytes)
    if len({e['path'] for e in entries}) != len(entries):
        raise ValueError('Duplicate source-manifest paths')
    reader = BoundReader(root, {e['path']:e for e in entries})
    policy_bytes = Path(policy_path).read_bytes()
    policy = json.loads(policy_bytes)
    if policy['rule'] != RULE or policy['horizonSessions'] != 63 or policy['costMultiplier'] != .998:
        raise ValueError('Only the frozen Medium63 multiplicative 20bps recipe is supported')
    prefix = 'prior/previous/'
    calendar = [d['session'] for d in reader.json(prefix+'expansion/fundamental-expand/previous/extracted/joint-scope/sessions.json')]
    sessions(calendar)
    segments = reader.json(prefix+'source-segments.json')
    series = {}
    for segment in segments:
        item = segment['series']
        if item.get('currency') != 'USD' or item['priceConvention'] != 'SplitAdjustedOHLCNoDividends':
            raise ValueError('Unexpected frozen primary convention')
        symbol = item['symbol']
        series.setdefault(symbol, dict(item,bars=[]))['bars'].extend(item['bars'])
    bars = {s:bar_index(v['bars']) for s,v in series.items()}
    preparation = {v['symbol']:v for v in reader.json(prefix+'price-preparation-proof.json')}
    quotes, markers = {}, {}
    for symbol in series:
        quotes[symbol], markers[symbol] = yahoo_chart(reader.json(prefix+'events/'+symbol+'.json'),symbol)
    spy = reader.json('prior/benchmark-series.json')
    if spy['symbol'] != 'SPY' or spy['priceConvention'] != 'SplitAdjustedOHLCNoDividends':
        raise ValueError('Frozen benchmark identity/convention mismatch')
    spy_bars = bar_index(spy['bars'])
    spy_quotes, spy_markers = yahoo_chart(reader.json('prior/benchmark/yahoo-SPY.json'),'SPY')
    quotes['SPY'] = spy_quotes
    allowed = defaultdict(set)
    qualifications = []
    document_receipts = []
    if len({e['symbol'] for e in policy['events']}) != len(policy['events']):
        raise ValueError('Duplicate event scopes')
    for event in policy['events']:
        symbol = event['symbol']
        document = (documents/(symbol+'.html')).read_bytes()
        result = qualify_split(event,document,markers[symbol],series[symbol],quotes[symbol],calendar)
        qualifications.append(result)
        document_receipts.append(dict(symbol=symbol,sha256=digest(document),source=event['source']))
        if result['status'] == 'QualifiedForFrozenOutcomeSettlement':
            allowed[symbol].add(event['firstExSession'])
    # No new features, candidate decisions or forecasts are created.
    predictions = [json.loads(line) for line in reader.read('prior/results/predictions.jsonl').splitlines()]
    cohorts = reader.json('prior/portfolio-cohorts.json')
    outcomes = {}
    by_day = defaultdict(set)
    recovered, discrepancies = [], []
    audit_rows = []
    seen = set()
    for prediction in predictions:
        symbol, day = prediction['symbol'], prediction['asOf'][:10]
        key = (symbol,day)
        if key in seen:
            raise ValueError('Duplicate frozen forecast decision')
        seen.add(key)
        by_day[day].add(symbol)
        proof = preparation[symbol]
        # Every vendor marker stays a cut unless explicitly reviewed, even if absent from the old policy.
        cuts = sorted(set(proof['conservativeEventCuts']) | {m['session'] for m in markers[symbol]})
        value = settle(day,63,calendar,bars[symbol],quotes[symbol],cuts,proof['invalidOrDuplicate'],allowed[symbol],policy['cutoff'])
        benchmark = settle(day,63,calendar,spy_bars,spy_quotes,[m['session'] for m in spy_markers],[],set(),policy['cutoff'])
        if value['status'] == 'Measured' and benchmark['status'] != 'Measured':
            value = dict(status='UnverifiedBenchmark',benchmarkStatus=benchmark['status'])
        elif value['status'] == 'Measured':
            value['benchmarkReturn'] = benchmark['netReturn']
            value['excessReturn'] = value['netReturn']-benchmark['netReturn']
        outcomes[key] = value
        audit_rows.append(dict(symbol=symbol,decision=day,modelIds=prediction['modelIds'],
                               originalLabel=prediction['forwardReturn'],settlement=value))
        if prediction['forwardReturn'] is None and value['status'] == 'Measured':
            if not value['bridgedSplits']:
                raise ValueError('Unexplained missing outcome must not be silently recovered')
            recovered.append(dict(symbol=symbol,decision=day,originalLabel=None,settlement=value))
        if prediction['forwardReturn'] is not None:
            if value['status'] != 'Measured' or abs(prediction['forwardReturn']-value['excessReturn']) > 1e-12:
                discrepancies.append(dict(symbol=symbol,decision=day,original=prediction['forwardReturn'],settlement=value))
    revised = []
    for cohort in cohorts:
        day = cohort['decision']
        if 'portfolios' not in cohort:
            revised.append(dict(decision=day,originalStatus=cohort['status'],status=cohort['status']))
            continue
        portfolios = {}
        for name, portfolio in cohort['portfolios'].items():
            members = portfolio['symbols']
            if not set(members).issubset(by_day[day]):
                raise ValueError('Frozen membership lacks an original forecast')
            value = portfolio_return(members,day,outcomes)
            market = outcomes[(members[0],day)].get('benchmarkReturn') if value is not None else None
            portfolios[name] = dict(symbols=members,netReturn=value,benchmarkReturn=market,
                                   excessReturn=value-market if value is not None else None,
                                   blockedLegs=[dict(symbol=s,status=outcomes[(s,day)]['status']) for s in members if outcomes[(s,day)]['status'] != 'Measured'])
        revised.append(dict(decision=day,originalStatus=cohort['status'],
                            status='PairedMeasured' if all(v['netReturn'] is not None for v in portfolios.values()) else 'UnverifiableSelectedTarget',
                            portfolios=portfolios))
    original_status = Counter(v['status'] for v in cohorts)
    revised_status = Counter(v['status'] for v in revised)
    report = dict(rule=RULE,temporalMode='HistoricalReconstruction',trainingDataChanged=False,
                  forecastsChanged=False,productionActivation=False,predictiveValidation='NotEstablished',
                  manifestSha256=manifest_sha256,policySha256=digest(policy_bytes),
                  forecastSha256=reader.receipts['prior/results/predictions.jsonl']['sha256'],
                  producerSha256=digest(Path(__file__).read_bytes()),
                  qualifications=qualifications,originalCohorts=dict(original_status),revisedCohorts=dict(revised_status),
                  recoveredForecastOutcomes=len(recovered),existingOutcomeExceptions=len(discrepancies),
                  newlyMeasuredCohorts=[v['decision'] for v in revised if v['status']=='PairedMeasured' and v['originalStatus']!='PairedMeasured'],
                  remainingBlocked=[v['decision'] for v in revised if v['status']=='UnverifiableSelectedTarget'],
                  limits=['Frozen forecast settlement only; no newly trained or prospective results',
                          'No global security, total-return, volume or high-low feature certification',
                          'Unresolved distributions and all original evidence remain retained',
                          'Incomplete cohorts prevent full-period CAGR/Sharpe/drawdown claims'])
    # Validate all inputs before publishing a separately named result directory.
    output.mkdir(parents=True)
    for name,value in [('report.json',report),('cohorts.json',revised),('recovered-outcomes.json',recovered),
                       ('existing-outcome-exceptions.json',discrepancies),('input-receipts.json',reader.receipts),
                       ('issuer-receipts.json',document_receipts)]:
        (output/name).write_text(json.dumps(value,indent=2,allow_nan=False)+'\n')
    with (output/'outcome-audit.jsonl').open('w') as stream:
        for row in audit_rows:
            stream.write(json.dumps(row,separators=(',',':'),allow_nan=False)+'\n')
    (output/'protocol.json').write_bytes(policy_bytes)
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--dossier',required=True)
    parser.add_argument('--documents',required=True)
    parser.add_argument('--policy',required=True)
    parser.add_argument('--output',required=True)
    parser.add_argument('--manifest-sha256',required=True)
    args = parser.parse_args()
    report = run(args.dossier,args.documents,args.policy,args.output,args.manifest_sha256)
    print(json.dumps({k:v for k,v in report.items() if k != 'qualifications'}))


if __name__ == '__main__':
    main()

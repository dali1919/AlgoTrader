"""Screen a registered issuer panel from retained SEC/Yahoo captures; never fit models.

This independent Python reconstruction is a feasibility screen. Native feature
parity and independent source/formula qualification remain mandatory before use.
"""
import argparse
import bisect
import collections
import csv
import datetime as dt
import hashlib
import json
import math
from pathlib import Path
from zoneinfo import ZoneInfo

TAGS = {
    'Revenue': ['RevenueFromContractWithCustomerExcludingAssessedTax', 'SalesRevenueNet',
                'Revenues', 'SalesRevenueGoodsNet', 'RegulatedAndUnregulatedOperatingRevenue'],
    'Income': ['NetIncomeLoss', 'ProfitLoss'], 'Assets': ['Assets'],
    'CashFlow': ['NetCashProvidedByUsedInOperatingActivities'],
    'ContinuingCashFlow': ['NetCashProvidedByUsedInOperatingActivitiesContinuingOperations'],
    'DiscontinuedCashFlow': ['CashProvidedByUsedInOperatingActivitiesDiscontinuedOperations'],
}


def day(text):
    return dt.date.fromisoformat(text)


def available(filed, decision):
    instant = dt.datetime.combine(day(filed) + dt.timedelta(days=1), dt.time(), ZoneInfo('America/New_York'))
    return instant < dt.datetime.fromisoformat(decision)


def as_of(document, decision):
    chosen = {}
    for concept, tags in TAGS.items():
        for priority, tag in enumerate(tags):
            for row in document['facts'].get('us-gaap', {}).get(tag, {}).get('units', {}).get('USD', []):
                if row.get('form') not in ('10-K', '10-Q', '10-K/A', '10-Q/A') or not available(row['filed'], decision):
                    continue
                start = row.get('start')
                if (start and start > row['end']) or row['end'] > row['filed'] or not math.isfinite(row['val']):
                    continue
                key = (concept, start, row['end'])
                score = (row['filed'], row['accn'], -priority)
                candidate = {'value': row['val'], 'filed': row['filed'], 'accn': row['accn'], 'score': score}
                if key in chosen and score == chosen[key]['score'] and row['val'] != chosen[key]['value']:
                    raise ValueError('Ambiguous same-version SEC fact')
                if key not in chosen or score > chosen[key]['score']:
                    chosen[key] = candidate
    for (concept, start, end), item in list(chosen.items()):
        if concept != 'ContinuingCashFlow' or ('CashFlow', start, end) in chosen:
            continue
        other = chosen.get(('DiscontinuedCashFlow', start, end))
        if other and other['accn'] == item['accn']:
            chosen['CashFlow', start, end] = {**item, 'value': item['value'] + other['value'],
                                            'filed': max(item['filed'], other['filed'])}
    return chosen


def normalize(facts):
    output = dict(facts)
    grouped = collections.defaultdict(list)
    for (concept, start, end), item in facts.items():
        if start:
            grouped[concept, start].append((end, item))
    for (concept, start), group in grouped.items():
        for end, current in sorted(group):
            prior = [(e, r) for e, r in group if 75 <= (day(end) - day(e)).days <= 105]
            if not prior:
                continue
            previous_end, previous = max(prior, key=lambda x: x[0])
            next_start = (day(previous_end) + dt.timedelta(days=1)).isoformat()
            output.setdefault((concept, next_start, end), {
                'value': current['value'] - previous['value'],
                'filed': max(current['filed'], previous['filed']), 'accn': 'derived'})
    return output


def flow(facts, concept, end):
    annual = [v['value'] for (c, start, e), v in facts.items()
              if c == concept and start and e == end and 350 <= (day(e) - day(start)).days <= 380]
    if len(annual) == 1:
        return annual[0]
    cursor = end
    values = []
    for _ in range(4):
        matches = [(start, v['value']) for (c, start, e), v in facts.items()
                   if c == concept and start and e == cursor and 75 <= (day(e) - day(start)).days <= 105]
        if len(matches) != 1:
            return None
        start, value = matches[0]
        values.append(value)
        cursor = (day(start) - dt.timedelta(days=1)).isoformat()
    return sum(values) if 350 <= (day(end) - day(cursor)).days <= 380 else None


def feature_values(document, decision, age_limit):
    facts = normalize(as_of(document, decision))
    ends = [end for (c, start, end) in facts if c == 'Revenue' and start]
    if not ends:
        return None, 'MissingRevenue'
    end = max(ends)
    if not 0 <= (day(decision[:10]) - day(end)).days <= age_limit:
        return None, 'StaleRevenuePeriod'
    old = [e for e in ends if 350 <= (day(end) - day(e)).days <= 380]
    if not old:
        return None, 'MissingPriorYear'
    old_end = max(old)
    revenue, prior, income, cash = [flow(facts, c, e) for c, e in
                                    [('Revenue', end), ('Revenue', old_end), ('Income', end), ('CashFlow', end)]]
    assets = facts.get(('Assets', None, end), {}).get('value')
    old_assets = facts.get(('Assets', None, old_end), {}).get('value')
    if any(v is None for v in (revenue, prior, income, cash, assets, old_assets)):
        return None, 'IncompleteCoherentFlowsOrAssets'
    mean_assets = (assets + old_assets) / 2
    if min(revenue, prior, mean_assets) <= 0:
        return None, 'InvalidRatioDenominator'
    values = [revenue / prior - 1, income / revenue, cash / mean_assets, (income - cash) / mean_assets]
    if not all(math.isfinite(v) for v in values):
        return None, 'NonfiniteRatio'
    return values, 'PythonReconstructionPassedPendingNativeParity'


def conventional_split(event):
    return all(isinstance(event[k], (float, int)) and not isinstance(event[k], bool)
               and math.isfinite(event[k]) and 1 <= event[k] <= 10 and int(event[k]) == event[k]
               for k in ('numerator', 'denominator'))


def cash_return(closes, opens, dividends, entry, exit_index):
    wealth = closes[entry] / opens[entry]
    for i in range(entry + 1, exit_index + 1):
        wealth *= (closes[i] + dividends[i]) / closes[i - 1]
    return wealth - 1


def feasible(months, protocol):
    return sum(m['names'] >= protocol['minimumNames'] and m['sectors'] >= protocol['minimumSectors']
               and m.get('allOutcomesScreenPassed', True)
               for m in months) >= protocol['minimumMonthlyDates']


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def write_json(path, value):
    path.write_text(json.dumps(value, indent=2, allow_nan=False) + '\n')


def run(protocol_path, inputs, output):
    protocol = json.loads(protocol_path.read_text())
    symbols = [i['symbol'] for i in protocol['issuers']]
    if len(symbols) != len(set(symbols)) or set(symbols) & set(protocol['excludedPriorSymbols']):
        raise ValueError('Duplicate or inherited-panel issuer')
    manifest = json.loads((inputs / 'manifest.json').read_text())
    expected_paths = {'company_tickers.json'} | {f'{s}/{kind}.json' for s in symbols for kind in ('companyfacts', 'chart')}
    if len(manifest) != len(expected_paths) or {r['path'] for r in manifest} != expected_paths:
        raise ValueError('Incomplete or duplicate capture manifest')
    for item in manifest:
        if sha(inputs / item['path']) != item['sha256']:
            raise ValueError('Capture hash mismatch: ' + item['path'])
    identities = {i['symbol']: i for i in json.loads((inputs / 'identities.json').read_text())}
    if set(identities) != set(symbols):
        raise ValueError('Incomplete identity/capture panel; no silent replacement')
    official = {r['ticker']: str(r['cik_str']).zfill(10)
                for r in json.loads((inputs / 'company_tickers.json').read_text()).values()}
    if any(official.get(s) != identities[s]['cik'] for s in symbols):
        raise ValueError('Official ticker index identity mismatch')
    output.mkdir(parents=True, exist_ok=False)
    write_json(output / 'registration.json', {'protocol': protocol, 'protocolSha256': sha(protocol_path),
                                             'identitiesSha256': sha(inputs / 'identities.json'),
                                             'scriptSha256': sha(Path(__file__)), 'manifestSha256': sha(inputs / 'manifest.json')})
    profiles = {}
    all_months = None
    for symbol in symbols:
        document = json.loads((inputs / symbol / 'chart.json').read_text())['chart']['result'][0]
        if document['meta']['symbol'] != symbol or document['meta']['currency'] != 'USD':
            raise ValueError('Market identity/currency mismatch')
        sessions = [dt.datetime.fromtimestamp(t, dt.timezone.utc).date().isoformat() for t in document['timestamp']]
        if sessions != sorted(set(sessions)):
            raise ValueError('Duplicate or unordered session')
        if day(sessions[0]) > day(protocol['priceStart']) + dt.timedelta(days=10) or sessions[-1] != '2026-10-16':
            raise ValueError('Requested price coverage absent: ' + symbol)
        q = document['indicators']['quote'][0]
        adj = document['indicators']['adjclose'][0]['adjclose']
        if any(v is None or not math.isfinite(v) or v <= 0 for key in ('open', 'high', 'low', 'close') for v in q[key]):
            raise ValueError('Incomplete OHLC requires review: ' + symbol)
        if any(not q['low'][i] <= min(q['open'][i], q['close'][i]) <= max(q['open'][i], q['close'][i]) <= q['high'][i]
               for i in range(len(sessions))):
            raise ValueError('Incoherent OHLC: ' + symbol)
        lookup = {s: i for i, s in enumerate(sessions)}
        dividends = [0.] * len(sessions)
        bad_actions = []
        for event in document.get('events', {}).get('dividends', {}).values():
            s = dt.datetime.fromtimestamp(event['date'], dt.timezone.utc).date().isoformat()
            if s not in lookup or not math.isfinite(event['amount']) or event['amount'] < 0:
                raise ValueError('Unmatched/invalid cash event')
            dividends[lookup[s]] += event['amount']
        for category in ('splits', 'capitalGains'):
            for event in document.get('events', {}).get(category, {}).values():
                s = dt.datetime.fromtimestamp(event['date'], dt.timezone.utc).date().isoformat()
                if s not in lookup:
                    raise ValueError('Unmatched action')
                if category == 'capitalGains' or not conventional_split(event):
                    bad_actions.append(lookup[s])
        errors = []
        for i in range(1, len(sessions)):
            if not adj[i] or not adj[i - 1] or adj[i] <= 0 or adj[i - 1] <= 0 or dividends[i] >= q['close'][i - 1]:
                errors.append(i)
                continue
            actual = (adj[i] / q['close'][i]) / (adj[i - 1] / q['close'][i - 1])
            expected = q['close'][i - 1] / (q['close'][i - 1] - dividends[i])
            if abs(math.log(actual / expected)) > 2e-5:
                errors.append(i)
        month_ends = {}
        for session in sessions:
            if protocol['observationStart'] <= session and session[:7] <= protocol['lastEvaluationMonth']:
                month_ends[session[:7]] = session
        if all_months is None:
            all_months = month_ends
        facts = json.loads((inputs / symbol / 'companyfacts.json').read_text())
        if str(facts['cik']).zfill(10) != identities[symbol]['cik']:
            raise ValueError('SEC identity mismatch')
        profiles[symbol] = (sessions, lookup, q, dividends, sorted(set(errors + bad_actions)), facts,
                            {'symbol': symbol, 'sector': identities[symbol]['sector'], 'cik': identities[symbol]['cik'],
                             'firstSession': sessions[0], 'lastSession': sessions[-1], 'bars': len(sessions),
                             'dividends': len(document.get('events', {}).get('dividends', {})),
                             'unreviewedActionSessions': len(set(bad_actions)), 'unexplainedFactorSessions': len(errors)})
    rows = []
    months = []
    for month, session in sorted(all_months.items()):
        panel = []
        outcomes_pass = True
        for symbol in symbols:
            sessions, lookup, q, dividends, bad, facts, profile = profiles[symbol]
            status = 'AbsentAnchorSession'
            values = None
            cash = None
            i = lookup.get(session)
            if i is not None:
                decision = dt.datetime.combine(day(session), dt.time(16), ZoneInfo('America/New_York')).isoformat()
                values, status = feature_values(facts, decision, protocol['maximumAgeDays'])
                if values is not None:
                    if i < protocol['priceLookbackSessions'] or i + protocol['horizonSessions'] >= len(sessions):
                        status = 'InsufficientPriceWindow'
                    elif bisect.bisect_right(bad, i) > bisect.bisect_left(bad, i - protocol['priceLookbackSessions']):
                        status = 'ActionOrFactorReviewRequired'
                    else:
                        panel.append(profile)
                        if bisect.bisect_right(bad, i + protocol['horizonSessions']) > bisect.bisect_right(bad, i):
                            status = 'FutureOutcomeReviewInvalidatesWholeDate'
                            outcomes_pass = False
                        else:
                            cash = cash_return(q['close'], q['open'], dividends, i + 1, i + protocol['horizonSessions'])
                            status = 'FeasibilityScreenPassedPendingIndependentQualification'
            rows.append({'symbol': symbol, 'date': session, 'sector': profile['sector'], 'status': status,
                         **dict(zip(protocol['features'], values or [None] * 4)), 'grossCashReturnDiagnostic': cash})
        months.append({'month': month, 'date': session, 'names': len(panel),
                       'sectors': len({p['sector'] for p in panel}), 'allOutcomesScreenPassed': outcomes_pass,
                       'symbols': '|'.join(p['symbol'] for p in panel)})
    for name, data in [('monthly-input-screen.csv', rows), ('monthly-panel-screen.csv', months),
                       ('issuer-source-screen.csv', [p[-1] for p in profiles.values()])]:
        with (output / name).open('w', newline='') as stream:
            writer = csv.DictWriter(stream, fieldnames=list(data[0])); writer.writeheader(); writer.writerows(data)
    passing = feasible(months, protocol)
    summary = {'status': 'FeasibilityScreenCompleted', 'screenPassesRegisteredSupportGate': passing,
               'decision': 'ProceedToIndependentQualification' if passing else 'DoNotExpandBeforeResolvingCoverage',
               'issuerCount': len(symbols), 'monthlyDates': len(months), 'issuerDateRows': len(rows),
               'supportedMonthlyDates': sum(m['names'] >= protocol['minimumNames'] and m['sectors'] >= protocol['minimumSectors']
                                            and m['allOutcomesScreenPassed'] for m in months),
               'statusCounts': dict(collections.Counter(r['status'] for r in rows)),
               'noTraining': True, 'nativeFeatureParityVerified': False, 'noGlobalCertification': True,
               'noFreshHoldout': True, 'noHistoricalMembershipReconstruction': True}
    write_json(output / 'summary.json', summary)
    print(json.dumps(summary, indent=2))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ('protocol', 'inputs', 'output'):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    run(args.protocol, args.inputs, args.output)

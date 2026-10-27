"""Independently replay retained accounting sources/formulas and quarantine all actions.

No imports from the pilot, parity comparator or production implementation. This
qualifies consistency with retained captures, never independent vendor accuracy.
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

ROOT = Path(__file__).resolve().parents[1]
FEATURES = ['RevenueYoY', 'NetMargin', 'CfoToAssets', 'Accruals']
TAGS = {
    'Revenue': ['RevenueFromContractWithCustomerExcludingAssessedTax', 'SalesRevenueNet',
                'Revenues', 'SalesRevenueGoodsNet', 'RegulatedAndUnregulatedOperatingRevenue'],
    'NetIncome': ['NetIncomeLoss', 'ProfitLoss'], 'OperatingIncome': ['OperatingIncomeLoss'],
    'OperatingCashFlow': ['NetCashProvidedByUsedInOperatingActivities'],
    'OperatingCashFlowContinuing': ['NetCashProvidedByUsedInOperatingActivitiesContinuingOperations'],
    'OperatingCashFlowDiscontinued': ['CashProvidedByUsedInOperatingActivitiesDiscontinuedOperations'],
    'Assets': ['Assets'], 'DebtCurrent': ['LongTermDebtCurrent'],
    'DebtNoncurrent': ['LongTermDebtNoncurrent'], 'CommercialPaper': ['CommercialPaper'],
    'ShortTermBorrowings': ['ShortTermBorrowings'],
}


def day(value):
    return dt.date.fromisoformat(value)


def instant(value):
    return dt.datetime.fromisoformat(value)


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def require_hash(path, expected):
    if sha(path) != expected:
        raise ValueError('Inherited evidence/source hash mismatch: ' + str(path))


def text_sha(path):
    return hashlib.sha256(path.read_bytes().replace(b'\r\n', b'\n')).hexdigest()


def require_same_text(retained, committed):
    if text_sha(retained) != text_sha(committed):
        raise ValueError('Inherited monthly membership/quarantine changed')


def finite(value):
    return isinstance(value, (int, float)) and not isinstance(value, bool) and math.isfinite(value)


def publication(filed):
    return dt.datetime.combine(day(filed) + dt.timedelta(days=1), dt.time(), ZoneInfo('America/New_York'))


def flow_facts(facts, concept, end):
    annual = [r for (c, start, finish), r in facts.items()
              if c == concept and start and finish == end and 350 <= (day(end) - day(start)).days <= 380]
    if len(annual) == 1:
        return annual
    selected, cursor = [], end
    for _ in range(4):
        matches = [(start, r) for (c, start, finish), r in facts.items()
                   if c == concept and start and finish == cursor and 75 <= (day(cursor) - day(start)).days <= 125]
        if len(matches) != 1:
            return []
        start, row = matches[0]
        selected.append(row)
        cursor = (day(start) - dt.timedelta(days=1)).isoformat()
    return selected if 350 <= (day(end) - day(cursor)).days <= 380 else []


def flow_value(facts, concept, end):
    selected = flow_facts(facts, concept, end)
    return math.fsum(r['value'] for r in selected) if selected else None


class SourceIndex:
    def __init__(self, document, cik, source_hash, observed_at):
        if str(document['cik']).zfill(10) != cik:
            raise ValueError('SEC identity mismatch')
        self.cik, self.source_hash, self.observed_at = cik, source_hash.upper(), instant(observed_at)
        self.versions = {}
        grouped = collections.defaultdict(list)
        for concept, tags in TAGS.items():
            for priority, tag in enumerate(tags):
                rows = document['facts'].get('us-gaap', {}).get(tag, {}).get('units', {}).get('USD', [])
                for number, row in enumerate(rows):
                    if row.get('form') not in ('10-K', '10-Q', '10-K/A', '10-Q/A'):
                        continue
                    start, end, filed = row.get('start'), row['end'], row['filed']
                    if not finite(row['val']) or (start and start > end) or end > filed or not row['accn']:
                        raise ValueError('Invalid retained accounting value/period')
                    key = concept, start, end, row['accn']
                    grouped[key].append((priority, float(row['val']), publication(filed),
                                         f'facts/us-gaap/{tag}/units/USD/{number}'))
        for key, rows in grouped.items():
            rank = min(r[0] for r in rows)
            selected = [r for r in rows if r[0] == rank]
            if len({(r[1], r[2]) for r in selected}) != 1:
                raise ValueError('Ambiguous same-accession source')
            _, value, available, _ = selected[0]
            self.versions[key] = {'value': value, 'available': available, 'version': key[3],
                                  'references': sorted({r[3] for r in selected}), 'derived': False}
        # Assemble signed total operating cash flow within an accession, before
        # selecting the latest eligible version of the total concept.
        for (concept, start, end, version), row in list(self.versions.items()):
            if concept != 'OperatingCashFlowContinuing' or not start:
                continue
            other = self.versions.get(('OperatingCashFlowDiscontinued', start, end, version))
            key = 'OperatingCashFlow', start, end, version
            if other and key not in self.versions:
                self.versions[key] = {'value': row['value'] + other['value'],
                                      'available': max(row['available'], other['available']), 'version': version,
                                      'references': row['references'] + other['references'], 'derived': True}
        self.cache = {}

    def at(self, decision):
        if decision in self.cache:
            return self.cache[decision]
        cutoff, selected = instant(decision), {}
        for (concept, start, end, version), row in self.versions.items():
            key = concept, start, end
            if row['available'] < cutoff and (key not in selected or
                    (row['available'], version) > (selected[key]['available'], selected[key]['version'])):
                selected[key] = row
        output = dict(selected)
        groups = collections.defaultdict(list)
        for (concept, start, end), row in selected.items():
            if start:
                groups[concept, start].append((end, row))
        for (concept, start), rows in groups.items():
            for end, current in sorted(rows):
                prior = [(e, r) for e, r in rows if 75 <= (day(end) - day(e)).days <= 125]
                if not prior:
                    continue
                prior_end, previous = max(prior, key=lambda pair: pair[0])
                key = concept, (day(prior_end) + dt.timedelta(days=1)).isoformat(), end
                if key not in output:
                    output[key] = {'value': current['value'] - previous['value'],
                                   'available': max(current['available'], previous['available']),
                                   'version': 'difference:' + current['version'] + ':' + previous['version'],
                                   'references': current['references'] + previous['references'], 'derived': True}
        self.cache[decision] = output
        return output

    def check_dependency(self, dependency, decision):
        key = dependency['Concept'], dependency['PeriodStart'], dependency['PeriodEnd']
        expected = self.at(decision).get(key)
        if not expected or dependency['Issuer'] != self.cik or dependency['Unit'] != 'USD':
            raise ValueError('Unknown dependency or issuer/unit mismatch')
        if (dependency['Version'] != expected['version'] or float(dependency['Value']) != expected['value']
                or instant(dependency['AvailableFrom']) != expected['available']
                or expected['available'] >= instant(decision)
                or instant(dependency['FirstObservedAt']) != self.observed_at):
            raise ValueError('Dependency value/version/publication disagreement')
        source_hash = dependency['SourceHash']
        if len(source_hash) != 64 or any(c not in '0123456789abcdefABCDEF' for c in source_hash):
            raise ValueError('Malformed native source identity')
        if not expected['derived'] and source_hash.upper() != self.source_hash:
            raise ValueError('Direct dependency capture hash mismatch')
        return expected

    def ratios(self, decision, maximum_age):
        facts = self.at(decision)
        ends = [end for (concept, start, end) in facts if concept == 'Revenue' and start]
        if not ends:
            return [None] * 4, []
        end = max(ends)
        if not 0 <= (instant(decision).date() - day(end)).days <= maximum_age:
            return [None] * 4, []
        old = [finish for (c, start, finish) in facts if c == 'Revenue'
               and 350 <= (day(end) - day(finish)).days <= 380]
        old_end = max(old) if old else None
        selected = []
        def flow(concept, at):
            rows = flow_facts(facts, concept, at) if at else []
            selected.extend(rows)
            return math.fsum(r['value'] for r in rows) if rows else None
        def stock(at):
            row = facts.get(('Assets', None, at))
            if row:
                selected.append(row)
            return row['value'] if row else None
        revenue, prior = flow('Revenue', end), flow('Revenue', old_end)
        income, cash = flow('NetIncome', end), flow('OperatingCashFlow', end)
        assets, old_assets = stock(end), stock(old_end)
        mean_assets = (assets + old_assets) / 2 if assets is not None and old_assets is not None else None
        def divide(numerator, denominator):
            return numerator / denominator if numerator is not None and denominator is not None and denominator > 0 else None
        yoy = divide(revenue, prior)
        accrual = income - cash if income is not None and cash is not None else None
        return [yoy - 1 if yoy is not None else None, divide(income, revenue),
                divide(cash, mean_assets), divide(accrual, mean_assets)], selected


def action_indices(events, timestamp_lookup):
    result = set()
    for category in ('splits', 'capitalGains'):
        for row in events.get(category, {}).values():
            if row['date'] not in timestamp_lookup:
                raise ValueError('Action has no retained session')
            result.add(timestamp_lookup[row['date']])
    return result


def has_action(indices, start, end):
    return any(start <= i <= end for i in indices)


def month_outcomes_pass(admitted, inherited):
    return inherited and all(not r['futureReview'] for r in admitted)


def factor_anomalies(closes, adjusted, dividends):
    if not len(closes) == len(adjusted) == len(dividends) or not closes:
        raise ValueError('Unaligned market arrays')
    if any(not finite(v) or v <= 0 for v in closes + adjusted) or any(not finite(v) or v < 0 for v in dividends):
        raise ValueError('Nonfinite or invalid market value')
    bad = set()
    for i in range(1, len(closes)):
        if dividends[i] >= closes[i - 1]:
            bad.add(i)
            continue
        observed_log_jump = math.log(adjusted[i]) - math.log(closes[i]) - math.log(adjusted[i - 1]) + math.log(closes[i - 1])
        expected_log_jump = -math.log1p(-dividends[i] / closes[i - 1])
        if abs(observed_log_jump - expected_log_jump) > 2e-5:
            bad.add(i)
    return bad


def cash_return(closes, opens, dividends, entry, exit_index):
    log_wealth = math.log(closes[entry]) - math.log(opens[entry])
    log_wealth += math.fsum(math.log(closes[i] + dividends[i]) - math.log(closes[i - 1])
                           for i in range(entry + 1, exit_index + 1))
    return math.expm1(log_wealth)


class MarketSeries:
    def __init__(self, document, symbol):
        data = document['chart']['result'][0]
        if data['meta']['symbol'] != symbol or data['meta']['currency'] != 'USD':
            raise ValueError('Market identity/currency mismatch')
        timestamps = data['timestamp']
        self.sessions = [dt.datetime.fromtimestamp(t, dt.timezone.utc).date().isoformat() for t in timestamps]
        if self.sessions != sorted(set(self.sessions)):
            raise ValueError('Unordered/duplicate market session')
        self.lookup = {date: i for i, date in enumerate(self.sessions)}
        self.quotes = data['indicators']['quote'][0]
        if any(len(self.quotes[k]) != len(timestamps) for k in ('open', 'high', 'low', 'close')):
            raise ValueError('Unaligned OHLC arrays')
        if any(not finite(v) or v <= 0 for k in ('open', 'high', 'low', 'close') for v in self.quotes[k]):
            raise ValueError('Invalid OHLC')
        for o, h, low, c in zip(*(self.quotes[k] for k in ('open', 'high', 'low', 'close'))):
            if not low <= min(o, c) <= max(o, c) <= h:
                raise ValueError('Incoherent OHLC')
        # Event times may differ from quote times; resolve the exact retained UTC date.
        event_lookup = {}
        for category in ('dividends', 'splits', 'capitalGains'):
            for row in data.get('events', {}).get(category, {}).values():
                date = dt.datetime.fromtimestamp(row['date'], dt.timezone.utc).date().isoformat()
                if date not in self.lookup:
                    raise ValueError('Unmatched market event')
                event_lookup[row['date']] = self.lookup[date]
        self.dividends = [0.] * len(timestamps)
        for row in data.get('events', {}).get('dividends', {}).values():
            if not finite(row['amount']) or row['amount'] < 0:
                raise ValueError('Invalid cash distribution')
            self.dividends[event_lookup[row['date']]] += row['amount']
        adjusted = data['indicators']['adjclose'][0]['adjclose']
        self.factor_reviews = factor_anomalies(self.quotes['close'], adjusted, self.dividends)
        self.actions = action_indices(data.get('events', {}), event_lookup)
        self.reviews = self.actions | self.factor_reviews


def write_json(path, value):
    path.write_text(json.dumps(value, indent=2, allow_nan=False) + '\n')


def write_csv(path, rows):
    if not rows:
        raise ValueError('An audit table cannot be empty')
    with path.open('w', newline='') as stream:
        writer = csv.DictWriter(stream, fieldnames=list(rows[0]), lineterminator='\n')
        writer.writeheader()
        writer.writerows(rows)


def run(protocol_path, inputs, native_output, output):
    protocol = json.loads(protocol_path.read_text())
    pilot_protocol_path = ROOT / 'research/new-panel-pilot/protocol.v1.json'
    pilot = json.loads(pilot_protocol_path.read_text())
    if protocol['features'] != FEATURES or pilot['features'] != FEATURES:
        raise ValueError('Frozen feature identity changed')
    for name in ('maximumAgeDays', 'priceLookbackSessions', 'horizonSessions',
                 'minimumNames', 'minimumSectors', 'minimumMonthlyDates'):
        if protocol[name] != pilot[name]:
            raise ValueError('Qualification must preserve registered pilot thresholds')
    binding = json.loads((native_output / 'binding.json').read_text())
    checks = [(pilot_protocol_path, binding['protocolSha256']),
              (inputs / 'manifest.json', binding['manifestSha256']),
              (inputs / 'identities.json', binding['identitiesSha256']),
              (native_output / 'native-snapshots.json', binding['nativeSnapshotsSha256']),
              (native_output / 'parity-ledger.csv', binding['parityLedgerSha256'])]
    require_same_text(native_output / 'python-screen/monthly-panel-screen.csv',
                      ROOT / 'research/new-panel-pilot/results/monthly-panel-screen.csv')
    checks += [(ROOT / path, expected) for path, expected in binding['nativeSources'].items()]
    for path, expected in checks:
        require_hash(path, expected)
    manifest_rows = json.loads((inputs / 'manifest.json').read_text())
    manifest = {r['path']: r for r in manifest_rows}
    symbols = [r['symbol'] for r in pilot['issuers']]
    expected_paths = {'company_tickers.json'} | {s + '/' + k + '.json' for s in symbols for k in ('companyfacts', 'chart')}
    if len(manifest) != len(manifest_rows) or set(manifest) != expected_paths:
        raise ValueError('Incomplete/duplicate source manifest')
    for path, row in manifest.items():
        if sha(inputs / path) != row['sha256']:
            raise ValueError('Retained capture hash mismatch')
    identities_list = json.loads((inputs / 'identities.json').read_text())
    identities = {r['symbol']: r for r in identities_list}
    sectors = {r['symbol']: r['sector'] for r in pilot['issuers']}
    official = {r['ticker']: str(r['cik_str']).zfill(10)
                for r in json.loads((inputs / 'company_tickers.json').read_text()).values()}
    if len(identities_list) != len(symbols) or set(identities) != set(symbols):
        raise ValueError('Incomplete/duplicate issuer identities')
    if any(identities[s]['sector'] != sectors[s] or identities[s]['cik'] != official.get(s) for s in symbols):
        raise ValueError('Issuer sector/official identity disagreement')
    sources, markets = {}, {}
    for symbol in symbols:
        capture = manifest[symbol + '/companyfacts.json']
        sources[symbol] = SourceIndex(json.loads((inputs / capture['path']).read_text()),
                                      identities[symbol]['cik'], capture['sha256'], capture['observedAt'])
        markets[symbol] = MarketSeries(json.loads((inputs / symbol / 'chart.json').read_text()), symbol)
    anchor = markets[symbols[0]].sessions
    if any(m.sessions != anchor for m in markets.values()):
        raise ValueError('Issuer calendars differ; explicit calendar review required')
    expected_dates = {}
    for date in anchor:
        if pilot['observationStart'] <= date and date[:7] <= pilot['lastEvaluationMonth']:
            expected_dates[date[:7]] = date
    snapshots = json.loads((native_output / 'native-snapshots.json').read_text())
    expected_keys = {(s, date) for s in symbols for date in expected_dates.values()}
    actual_keys = [(s['Symbol'], s['DecisionAt'][:10]) for s in snapshots]
    if len(actual_keys) != len(set(actual_keys)) or set(actual_keys) != expected_keys:
        raise ValueError('Incomplete/duplicate native panel')
    with (native_output / 'parity-ledger.csv').open() as stream:
        parity = {(r['symbol'], r['date']): r for r in csv.DictReader(stream)}
    with (native_output / 'python-screen/monthly-panel-screen.csv').open() as stream:
        inherited_months = {r['date']: r for r in csv.DictReader(stream)}
    ledger, dependencies, ratio_checks, max_error = [], [], 0, 0.
    for snapshot in snapshots:
        symbol, date, decision = snapshot['Symbol'], snapshot['DecisionAt'][:10], snapshot['DecisionAt']
        expected_decision = dt.datetime.combine(day(date), dt.time(16), ZoneInfo('America/New_York'))
        if instant(decision) != expected_decision:
            raise ValueError('Native decision is not the registered close')
        index = sources[symbol]
        for dependency in snapshot['Dependencies']:
            replay = index.check_dependency(dependency, decision)
            dependencies.append({'symbol': symbol, 'date': date, 'concept': dependency['Concept'],
                                 'periodStart': dependency['PeriodStart'], 'periodEnd': dependency['PeriodEnd'],
                                 'version': dependency['Version'], 'value': dependency['Value'],
                                 'availableFrom': dependency['AvailableFrom'], 'derived': replay['derived'],
                                 'rawReferences': '|'.join(replay['references'])})
        expected, used = index.ratios(decision, protocol['maximumAgeDays'])
        values = dict(zip(snapshot['FeatureNames'], snapshot['Values']))
        native = [values[f] for f in FEATURES]
        for a, b in zip(expected, native):
            if (a is None) != (b is None) or (a is not None and not math.isclose(a, b, rel_tol=1e-10, abs_tol=1e-12)):
                raise ValueError(f'Independent formula disagreement: {symbol} {date} {expected} {native}')
            if a is not None:
                max_error = max(max_error, abs(a - b))
                ratio_checks += 1
        complete = all(v is not None and finite(v) for v in native)
        market = markets[symbol]
        i = market.lookup[date]
        price_window = i >= protocol['priceLookbackSessions'] and i + protocol['horizonSessions'] < len(anchor)
        past_review = has_action(market.reviews, i - protocol['priceLookbackSessions'], i)
        future_review = has_action(market.reviews, i + 1, i + protocol['horizonSessions'])
        matched = parity[symbol, date]['parityStatus'] == 'MatchedComplete'
        eligible = complete and matched and price_window and not past_review
        diagnostic = market.quotes
        cash = cash_return(diagnostic['close'], diagnostic['open'], market.dividends,
                           i + 1, i + protocol['horizonSessions']) if eligible and not future_review else None
        ledger.append({'symbol': symbol, 'date': date, 'sector': sectors[symbol],
                       'nativeComplete': complete, 'referenceMatched': matched, 'priceWindow': price_window,
                       'pastReview': past_review, 'decisionEligible': eligible, 'futureReview': future_review,
                       'grossCashReturn': cash, 'maturityDate': anchor[i + protocol['horizonSessions']] if price_window else '',
                       **dict(zip(FEATURES, native)), 'nativeSnapshotId': snapshot['Id']})
    months, admitted_rows = [], []
    for date in expected_dates.values():
        admitted = [r for r in ledger if r['date'] == date and r['decisionEligible']]
        inherited = inherited_months[date]['allOutcomesScreenPassed'] == 'True'
        outcomes = month_outcomes_pass(admitted, inherited)
        enough = len(admitted) >= protocol['minimumNames'] and len({r['sector'] for r in admitted}) >= protocol['minimumSectors']
        supported = enough and outcomes
        mean_return = math.fsum(r['grossCashReturn'] for r in admitted) / len(admitted) if supported else None
        for row in admitted:
            if supported:
                admitted_rows.append({**row, 'panelMeanCashReturn': mean_return,
                                      'relativeCashReturn': row['grossCashReturn'] - mean_return})
        months.append({'date': date, 'names': len(admitted), 'sectors': len({r['sector'] for r in admitted}),
                       'allOutcomesPassed': outcomes, 'inheritedOutcomePass': inherited,
                       'supported': supported, 'symbols': '|'.join(r['symbol'] for r in admitted)})
    output.mkdir(parents=True, exist_ok=False)
    write_csv(output / 'accounting-dependency-replay.csv', dependencies)
    write_csv(output / 'all-observations.csv', ledger)
    write_csv(output / 'monthly-qualification.csv', months)
    if admitted_rows:
        write_csv(output / 'qualified-history.csv', admitted_rows)
    supported_dates = sum(r['supported'] for r in months)
    summary = {'scope': protocol['scope'], 'issuerCount': len(symbols), 'observations': len(ledger),
               'sourceDependencyReferencesReplayed': len(dependencies),
               'derivedDependencyReferencesReplayed': sum(r['derived'] for r in dependencies),
               'nonmissingFormulaValuesReplayed': ratio_checks, 'maximumFormulaError': max_error,
               'supportedMonthlyDates': supported_dates, 'qualifiedHistoryRows': len(admitted_rows),
               'futureQuarantinedDates': sum(not m['allOutcomesPassed'] for m in months),
               'inheritedQuarantinedDates': sum(not m['inheritedOutcomePass'] for m in months),
               'allRetainedNoncashActionsQuarantined': True,
               'marketSessionRowsChecked': sum(len(m.sessions) for m in markets.values()),
               'retainedNoncashEvents': sum(len(m.actions) for m in markets.values()),
               'factorAnomalySessions': sum(len(m.factor_reviews) for m in markets.values()),
               'conditionalSupportGatePassed': supported_dates >= protocol['minimumMonthlyDates'],
               'datasetStatus': 'QualifiedRetainedHistoricalSubset' if supported_dates >= protocol['minimumMonthlyDates'] else 'InsufficientQualifiedSupport',
               'decision': 'ReadyForFrozenExperimentRegistration' if supported_dates >= protocol['minimumMonthlyDates'] else 'StopBeforeLearning',
               'noIndependentVendorCertification': True, 'noHistoricalMembershipReconstruction': True,
               'noFreshHoldout': True, 'noTraining': True, 'noPromotion': True}
    write_json(output / 'summary.json', summary)
    write_json(output / 'freeze-receipt.json', {'qualificationProtocolSha256': sha(protocol_path),
        'inheritedBindingSha256': sha(native_output / 'binding.json'), 'auditSha256': sha(Path(__file__)),
        'inputManifestSha256': sha(inputs / 'manifest.json'), 'nativeSnapshotsSha256': binding['nativeSnapshotsSha256'],
        'inheritedMonthlyMembershipSha256': sha(native_output / 'python-screen/monthly-panel-screen.csv'),
        'inheritedMonthlyCanonicalTextSha256': text_sha(native_output / 'python-screen/monthly-panel-screen.csv'),
        'outputHashes': {p.name: sha(p) for p in output.iterdir() if p.is_file()},
        'limitations': ['Single retained vendor', 'Survivor-selected current identities', 'Historical reconstruction',
                        'Ex-post whole-date outcome quarantine', 'Reused economic periods',
                        'No direct filing-document reconciliation', 'No independent derived native hash replay'],
        'noTraining': True})
    print(json.dumps(summary, indent=2))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ('protocol', 'inputs', 'native_output', 'output'):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    run(args.protocol, args.inputs, args.native_output, args.output)

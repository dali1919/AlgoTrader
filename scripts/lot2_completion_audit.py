"""Prepare retained current-vintage actions, factors and calendar corroboration.

No operational claim, source publication time or approval is invented here.
Optional exchange_calendars is an offline reference implementation, not NYSE.
"""
import argparse
from collections import Counter
from datetime import date, datetime, timedelta, timezone
from decimal import Decimal
import hashlib
import json
from pathlib import Path
from zoneinfo import ZoneInfo
from market_return_reference import _instant, _number
from yahoo_close_reference import normalize_chart


def _day(epoch, zone):
    return datetime.fromtimestamp(epoch, zone).date().isoformat()


def normalize_actions(data, instrument, first, last):
    zone = ZoneInfo(data['meta']['exchangeTimezoneName'])
    splits, cash, seen = {}, {}, set()
    for kind, entries in data.get('events', {}).items():
        if kind not in {'splits', 'dividends', 'capitalGains'}:
            raise ValueError('Unreviewed Yahoo event category: ' + kind)
        for event in entries.values():
            session = _day(event['date'], zone)
            if (kind, session) in seen:
                raise ValueError('Duplicate action category/session')
            seen.add((kind, session))
            if kind == 'splits':
                splits[session] = _number(event['numerator'], positive=True) / _number(event['denominator'], positive=True)
            else:
                cash[session] = cash.get(session, Decimal(0)) + _number(event['amount'])
    output = []
    for session in sorted(set(splits) | set(cash)):
        if first <= session <= last:
            later = Decimal(1)
            for effective, ratio in splits.items():
                if effective > session:
                    later *= ratio
            ratio = splits.get(session, Decimal(1))
            output.append({'InstrumentId': instrument, 'ExSession': session, 'SplitRatio': str(ratio),
                           'YahooSplitAdjustedCash': str(cash.get(session, Decimal(0))),
                           'LaterSplitFactor': str(later),
                           'CashPerOldShare': str(cash.get(session, Decimal(0)) * later * ratio),
                           'CashCurrency': data['meta']['currency'], 'CashFxToPriceCurrency': '1',
                           'AsKnownAtHistoricalSession': False})
    return output


def factor_inventory(data, instrument, first, last, digest, captured):
    _instant(captured)
    if len(digest) != 64 or any(c not in '0123456789abcdef' for c in digest):
        raise ValueError('Invalid capture SHA-256')
    zone = ZoneInfo(data['meta']['exchangeTimezoneName'])
    timestamps = data['timestamp']
    quotes = data['indicators']['quote'][0]['close']
    adjusted = data['indicators']['adjclose'][0]['adjclose']
    if not len(timestamps) == len(quotes) == len(adjusted):
        raise ValueError('Misaligned adjusted-close arrays')
    output, seen = [], set()
    for epoch, quoted, adj in zip(timestamps, quotes, adjusted):
        session = _day(epoch, zone)
        if first <= session <= last:
            if session in seen:
                raise ValueError('Duplicate factor session')
            seen.add(session)
            factor = _number(adj, positive=True) / _number(quoted, positive=True)
            output.append({'InstrumentId': instrument, 'Session': session, 'YahooQuotedClose': str(quoted),
                           'YahooAdjustedClose': str(adj), 'QuotedToAdjustedFactor': str(factor),
                           'VersionId': digest + ':' + session, 'ContentSha256': digest,
                           'CapturedAtUtc': captured, 'AsKnownAtHistoricalSession': False})
    return sorted(output, key=lambda row: row['Session'])


def compare_calendar(observed, reference):
    def indexed(rows):
        result = {row['Date']: row for row in rows}
        if len(result) != len(rows):
            raise ValueError('Duplicate calendar date')
        return result
    left, right = indexed(observed), indexed(reference)
    def instants(row):
        return tuple(None if row[key] is None else _instant(row[key]) for key in ('OpenUtc', 'CloseUtc'))
    return [{'Date': day, 'Observed': left.get(day), 'Reference': right.get(day)}
            for day in sorted(left.keys() | right.keys())
            if day not in left or day not in right or instants(left[day]) != instants(right[day])]


def _sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def run(configuration, capture_root, output):
    import exchange_calendars
    if exchange_calendars.__version__ != '4.13.2':
        raise ValueError('Use the pinned exchange_calendars 4.13.2 reference')
    output.mkdir(parents=True, exist_ok=False)
    first, last = configuration['Scope']['From'], configuration['Scope']['To']
    collection = json.loads((capture_root / 'collection.json').read_text())
    actions, factors, summaries, sources = [], [], [], []
    for instrument in configuration['Instruments']:
        symbol, identity = instrument['Symbol'], instrument['InstrumentId']
        receipts = [row for row in collection['Captures'] if row['Symbol'] == symbol
                    and row['HttpStatus'] == 200 and 'period1' in row['Parameters']]
        if len(receipts) != 1:
            raise ValueError('Exactly one retained full-history capture is required')
        receipt = receipts[0]
        path = (capture_root / receipt['File']).resolve()
        if not path.is_relative_to(capture_root.resolve()) or _sha(path) != receipt['Sha256']:
            raise ValueError('Retained capture checksum/path mismatch')
        if _instant(receipt['CapturedAtUtc']) > datetime.now(timezone.utc):
            raise ValueError('Future capture')
        document = json.loads(path.read_text())
        prices = normalize_chart(document, symbol, first, last)
        data = document['chart']['result'][0]
        current_actions = normalize_actions(data, identity, first, last)
        current_factors = factor_inventory(data, identity, first, last, receipt['Sha256'], receipt['CapturedAtUtc'])
        price_sessions = {row['Session'] for row in prices}
        if any(row['ExSession'] not in price_sessions for row in current_actions):
            raise ValueError('Corporate action outside priced sessions')
        if {row['Session'] for row in current_factors} != price_sessions:
            raise ValueError('Factor inventory is incomplete')
        actions.extend(current_actions); factors.extend(current_factors)
        counts = Counter('Split' if Decimal(row['SplitRatio']) != 1 else 'Cash' for row in current_actions)
        summaries.append({'InstrumentId': identity, 'Symbol': symbol, 'PriceSessions': len(prices),
                          'SplitEvents': counts['Split'], 'CashSessions': sum(Decimal(row['CashPerOldShare']) > 0 for row in current_actions),
                          'NoSplitsInCapturedInventory': counts['Split'] == 0,
                          'NoCashInCapturedInventory': not any(Decimal(row['CashPerOldShare']) > 0 for row in current_actions)})
        sources.append(receipt)
    calendar_path = capture_root / 'provider-calendar-days.json'
    observed = json.loads(calendar_path.read_text())
    from lot2_close_reference import calendar_days
    raw_calendar = capture_root / 'calendar-probe.json'
    receipt = json.loads((capture_root / 'calendar-probe.receipt.json').read_text())
    if receipt['Status'] != 200 or _sha(raw_calendar) != receipt['Sha256'] or receipt['Parameters'] != {'start': first, 'end': last}:
        raise ValueError('Calendar capture provenance mismatch')
    if calendar_days(json.loads(raw_calendar.read_text()), first, last) != observed:
        raise ValueError('Derived calendar differs from retained capture')
    schedule = exchange_calendars.get_calendar('XNYS', start=first, end=last).schedule
    by_day = {stamp.date().isoformat(): row for stamp, row in schedule.iterrows()}
    reference = []
    for number in range((date.fromisoformat(last) - date.fromisoformat(first)).days + 1):
        day = (date.fromisoformat(first) + timedelta(days=number)).isoformat()
        row = by_day.get(day)
        reference.append({'Date': day, 'OpenUtc': None if row is None else row['open'].isoformat(),
                          'CloseUtc': None if row is None else row['close'].isoformat(),
                          'ClosureReason': 'ReferenceImplementationClosed' if row is None else None})
    differences = compare_calendar(observed, reference)
    source_root = Path(exchange_calendars.__file__).parent
    library_hashes = {str(path.relative_to(source_root)): _sha(path) for path in sorted(source_root.glob('*.py'))}
    report = {'Scope': configuration['Scope'], 'TemporalMode': 'HistoricalReconstruction',
              'CalendarReference': {'Package': 'exchange_calendars', 'Version': exchange_calendars.__version__,
                                    'Calendar': 'XNYS', 'SourceHashes': library_hashes},
              'CalendarDatesCompared': len(reference), 'Sessions': len(schedule),
              'HalfSessions': sum(row['CloseUtc'] is not None and _instant(row['CloseUtc']).astimezone(ZoneInfo('America/New_York')).hour == 13 for row in reference),
              'CalendarDifferences': differences, 'Instruments': summaries,
              'ActionRows': len(actions), 'CurrentFactorRows': len(factors), 'Sources': sources,
              'GlobalLot2Certified': False, 'ReleaseEligible': False,
              'Limits': ['Current Yahoo capture inventory only; issuer completeness remains unqualified',
                        'Cash amounts reverse later Yahoo splits; simultaneous split/cash uses pre-event share units',
                        'Yahoo Adj Close is retained, never substituted for gross reinvestment at event close',
                        'Factor versions are observed at capture time; no historical publication/capture dates are invented',
                        'Calendar package corroboration is not original exchange publication evidence',
                        'XNYS core-session comparison does not certify other venues or intraday halts',
                        'Actual Windows deployment inventory, restart receipts and approved RPO/RTO are still required']}
    for name, value in [('actions.json', actions), ('factors.json', factors), ('calendar-reference.json', reference), ('report.json', report)]:
        (output / name).write_text(json.dumps(value, indent=2) + '\n')
    manifest = {path.name: _sha(path) for path in sorted(output.iterdir())}
    (output / 'manifest.json').write_text(json.dumps(manifest, indent=2) + '\n')
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--configuration', type=Path, required=True)
    parser.add_argument('--captures', type=Path, required=True)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    report = run(json.loads(args.configuration.read_text()), args.captures, args.output)
    print(json.dumps({key: report[key] for key in ('CalendarDatesCompared', 'Sessions', 'HalfSessions', 'CalendarDifferences', 'ActionRows', 'CurrentFactorRows', 'ReleaseEligible')}))
    return 2  # Evidence preparation can never issue a certificate.


if __name__ == '__main__':
    raise SystemExit(main())

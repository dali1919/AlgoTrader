"""Explicit Yahoo reference rule for current-vintage historical reconstruction."""
from collections import Counter
from datetime import date, datetime, timezone
from decimal import Decimal
import hashlib
import json
from pathlib import Path
import sqlite3
from zoneinfo import ZoneInfo
from market_return_reference import _number, _instant

RULE_VERSION = 'twelvedata-yahoo-vendor-eod-raw-reconstruction-v1'


def normalize_chart(document, symbol, first, last):
    first, last = date.fromisoformat(first), date.fromisoformat(last)
    if first > last or document['chart'].get('error') is not None:
        raise ValueError('Invalid Yahoo response/window')
    results = document['chart']['result']
    if len(results) != 1:
        raise ValueError('Exactly one Yahoo instrument is required')
    data = results[0]
    meta = data['meta']
    if meta['symbol'] != symbol or meta['currency'] != 'USD' or meta['exchangeTimezoneName'] != 'America/New_York' or meta.get('dataGranularity') != '1d':
        raise ValueError('Yahoo identity/currency/timezone differs from reviewed US scope')
    zone = ZoneInfo(meta['exchangeTimezoneName'])
    timestamps, closes = data['timestamp'], data['indicators']['quote'][0]['close']
    if len(timestamps) != len(closes):
        raise ValueError('Yahoo timestamp/close arrays are not aligned')
    splits, split_days = [], set()
    for action in data.get('events', {}).get('splits', {}).values():
        day = datetime.fromtimestamp(action['date'], zone).date()
        if day in split_days:
            raise ValueError('Duplicate Yahoo split session')
        split_days.add(day)
        ratio = _number(action['numerator'], positive=True) / _number(action['denominator'], positive=True)
        splits.append((day, ratio))
    output, seen = [], set()
    for timestamp, value in zip(timestamps, closes):
        day = datetime.fromtimestamp(timestamp, zone).date()
        if not first <= day <= last:
            continue
        if day in seen:
            raise ValueError('Duplicate Yahoo session')
        seen.add(day)
        close, factor = _number(value, positive=True), Decimal(1)
        for effective, ratio in splits:
            if effective > day:
                factor *= ratio
        output.append({'Session': day.isoformat(), 'YahooQuotedClose': str(close), 'SplitFactor': str(factor),
                       'ReferenceClose': str(close * factor), 'AsKnownAtHistoricalSession': False})
    return sorted(output, key=lambda row: row['Session'])


def decide_close(primary, secondary, reference, absolute, relative):
    primary, reference = _number(primary, positive=True), _number(reference, positive=True)
    allowance = _number(absolute) + _number(relative) * abs(primary)
    accepted = abs(primary - reference) <= allowance
    corroborated = None if secondary is None else abs(primary - _number(secondary, positive=True)) <= allowance
    return {'RuleVersion': RULE_VERSION, 'PriceReferenceQualified': accepted,
            'SelectedProvider': 'TwelveData' if accepted else None, 'SelectedClose': str(primary) if accepted else None,
            'AlpacaNumericallyCorroborated': corroborated, 'ReferenceClose': str(reference),
            'AbsoluteDifference': str(abs(primary - reference)), 'Allowance': str(allowance)}


def _sha(path):
    with Path(path).open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def audit(configuration, campaign_directory, capture_directory, native_database, output_directory):
    campaign_root, yahoo_root, output = Path(campaign_directory), Path(capture_directory), Path(output_directory)
    output.mkdir(parents=True, exist_ok=True)
    campaign = json.loads((campaign_root / 'campaign.json').read_text())
    collection = json.loads((yahoo_root / 'collection.json').read_text())
    if collection['Parameters'] != {'auto_adjust': False, 'back_adjust': False, 'repair': False,
                                    'rounding': False, 'actions': True, 'keepna': True}:
        raise ValueError('Reference collection must disable automatic adjustment and repair')
    for receipt in campaign['Captures']:
        if _sha(campaign_root / 'captures' / receipt['File']) != receipt['Sha256']:
            raise ValueError('Original provider capture changed')
    start, end = configuration['Scope']['From'], configuration['Scope']['To']
    if any(campaign['Scope'].get(key) != value for key, value in configuration['Scope'].items()):
        raise ValueError('Campaign scope changed')
    calendar_path = yahoo_root / 'provider-calendar-days.json'
    from lot2_close_reference import calendar_days
    calendar_capture = yahoo_root / 'calendar-probe.json'
    calendar_receipt = json.loads((yahoo_root / 'calendar-probe.receipt.json').read_text())
    if (calendar_receipt['Status'] != 200 or calendar_receipt['Sha256'] != _sha(calendar_capture)
            or calendar_receipt['Endpoint'] != 'https://paper-api.alpaca.markets/v2/calendar'
            or calendar_receipt['Parameters'] != {'start': start, 'end': end}):
        raise ValueError('Retained vendor calendar provenance mismatch')
    days = calendar_days(json.loads(calendar_capture.read_text()), start, end)
    if days != json.loads(calendar_path.read_text()):
        raise ValueError('Derived calendar differs from original capture')
    if len(days) != (date.fromisoformat(end) - date.fromisoformat(start)).days + 1:
        raise ValueError('Complete retained calendar is required')
    expected = {row['Date'] for row in days if row['OpenUtc'] is not None}
    known_days = {row['Date'] for row in days}
    bindings = {}
    with sqlite3.connect('file:' + str(Path(native_database).resolve()) + '?mode=ro', uri=True) as database:
        if database.execute('pragma integrity_check').fetchall() != [('ok',)]:
            raise ValueError('Native SQLite integrity failed')
        for instrument, digest, payload in database.execute("select instrument_id,data_hash,payload_json from market_bar_revisions where provider='TwelveData'"):
            row = json.loads(payload)
            day = row['TimestampUtc'][:10]
            key = instrument, day
            if key in bindings:
                raise ValueError('Ambiguous native primary revisions')
            bindings[key] = digest, row['Close']
    all_cases, summaries, sources, selected, bound_rows, quarantined = [], [], [], [], [], []
    first_capture = None
    for instrument in configuration['Instruments']:
        symbol, instrument_id = instrument['Symbol'], instrument['InstrumentId']
        matches = []
        for receipt in collection['Captures']:
            if receipt['Symbol'] != symbol or receipt['HttpStatus'] != 200:
                continue
            path = (yahoo_root / receipt['File']).resolve()
            if not path.is_relative_to(yahoo_root.resolve()) or _sha(path) != receipt['Sha256']:
                raise ValueError('Yahoo capture hash/path mismatch')
            data = json.loads(path.read_bytes())
            result = data.get('chart', {}).get('result')
            if result and len(result[0].get('timestamp', [])) > 2500:
                matches.append((receipt, data))
        if len(matches) != 1:
            raise ValueError('Missing or ambiguous full-window Yahoo capture for ' + symbol)
        receipt, document = matches[0]
        captured = _instant(receipt['CapturedAtUtc'])
        if captured > datetime.now(timezone.utc):
            raise ValueError('Yahoo capture cannot be in the future')
        first_capture = max(first_capture, captured) if first_capture else captured
        reference = {row['Session']: row for row in normalize_chart(document, symbol, start, end)}
        if set(reference) != expected:
            raise ValueError('Yahoo does not cover the exact expected session inventory for ' + symbol)
        sources.append({'InstrumentId': instrument_id, 'Symbol': symbol, 'Currency': 'USD',
                        'CaptureSha256': receipt['Sha256'], 'CapturedAtUtc': receipt['CapturedAtUtc']})
        primary_path = campaign_root / 'normalized' / ('TwelveData-' + symbol + '.json')
        secondary_path = campaign_root / 'normalized' / ('Alpaca-' + symbol + '.json')
        for provider, path in [('TwelveData', primary_path), ('Alpaca', secondary_path)]:
            if _sha(path) != campaign['NormalizedHashes'][path.name]:
                raise ValueError('Normalized source differs from replay receipt')
        primary = json.loads(primary_path.read_text())['Rows']
        secondary = {row['Session']: row for row in json.loads(secondary_path.read_text())['Rows']}
        counts = Counter()
        if {row['Session'] for row in primary if row['Session'] in expected} != expected or len({row['Session'] for row in primary}) != len(primary):
            raise ValueError('Primary source has missing or duplicate expected sessions')
        for row in primary:
            day = row['Session']
            if day not in expected:
                if day not in known_days:
                    raise ValueError('Primary session escapes retained calendar')
                quarantined.append({'InstrumentId': instrument_id, 'Reason': 'ClosedSession', 'Observation': row})
                continue
            digest, stored_close = bindings[(instrument_id, day)]
            if _number(stored_close) != _number(row['Close']):
                raise ValueError('Native primary differs from normalized capture')
            backup = secondary.get(day)
            decision = decide_close(row['Close'], backup['Close'] if backup else None, reference[day]['ReferenceClose'],
                                    configuration['ReconciliationPolicy']['AbsoluteTolerance'], configuration['ReconciliationPolicy']['RelativeTolerance'])
            counts['Compared'] += 1
            counts['Qualified' if decision['PriceReferenceQualified'] else 'Unresolved'] += 1
            conflict = backup is not None and not decision['AlpacaNumericallyCorroborated']
            counts['OriginalProviderConflicts'] += int(conflict)
            case = {'InstrumentId': instrument_id, 'Symbol': symbol, 'Session': day, **reference[day], **decision,
                    'PrimaryContentHash': digest, 'ReferenceCaptureSha256': receipt['Sha256']}
            all_cases.append(case)
            if decision['PriceReferenceQualified']:
                selected.append({'InstrumentId': instrument_id, 'Symbol': symbol, **row, 'Provider': 'TwelveData'})
                bound_rows.append({'InstrumentId': instrument_id, 'Session': day, 'PrimaryContentHash': digest})
        summaries.append({'InstrumentId': instrument_id, 'Symbol': symbol, **dict(counts), 'ReferenceCaptureSha256': receipt['Sha256']})
    qualified = all(row['Qualified'] == len(expected) for row in summaries)
    snapshot = {'RuleVersion': RULE_VERSION, 'TemporalMode': 'HistoricalReconstruction', 'PrimaryProvider': 'TwelveData',
                'ReferenceProvider': 'YahooFinance', 'From': start, 'To': end, 'CapturedAtUtc': first_capture.isoformat(),
                'Sources': sources, 'Rows': bound_rows}
    snapshot_path = output / 'reference-snapshot.json'
    snapshot_path.write_text(json.dumps(snapshot, separators=(',', ':')) + '\n')
    report = {'RuleVersion': RULE_VERSION, 'Scope': configuration['Scope'], 'PriceReferenceQualified': qualified,
              'GlobalLot2Certified': False, 'ReleaseEligible': False, 'ComparedRows': len(all_cases),
              'QualifiedRows': len(selected), 'OriginalProviderConflicts': sum(row['OriginalProviderConflicts'] for row in summaries),
              'UnresolvedRows': len(all_cases) - len(selected), 'QuarantinedRows': len(quarantined), 'Instruments': summaries,
              'ReferenceSnapshotSha256': _sha(snapshot_path), 'CollectionManifestSha256': _sha(yahoo_root / 'collection.json'),
              'CalendarSha256': _sha(calendar_path), 'YFinanceVersion': collection['YFinanceVersion'],
              'Limits': 'Current-vintage vendor EOD price-reference qualification only. Yahoo split reconstruction is not historical-as-known evidence; exchange authority, historical factor vintages, full calendar/lifecycle and deployed recovery requirements are not certified.'}
    for name, value in [('report.json', report), ('cases.json', all_cases), ('qualified-prices.json', selected), ('quarantine.json', quarantined)]:
        (output / name).write_text(json.dumps(value, indent=2) + '\n')
    return report

"""Fail-closed research input checks. This is not independent vendor certification."""
import argparse
import csv
import datetime as dt
import hashlib
import io
import json
import math
from pathlib import Path
from zoneinfo import ZoneInfo


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def verify_capture(root, record):
    path = root / record['path']
    if record['status'] != 'Captured' or sha(path).lower() != record['sha256'].lower():
        raise ValueError(f'Capture integrity failure: {path}')
    if len(path.read_bytes()) != record['size']:
        raise ValueError(f'Capture size failure: {path}')
    return path


def verify_prices(raw, series):
    result = raw['chart']['result'][0]
    if raw['chart']['error'] or result['meta']['symbol'] != series['Symbol'] or result['meta']['currency'] != series['Currency']:
        raise ValueError('Price source identity mismatch')
    if series['PriceConvention'] != 'SplitAdjustedOHLCNoDividends' or len(result['timestamp']) != len(series['Bars']):
        raise ValueError('Price convention or bar completeness mismatch')
    quote = result['indicators']['quote'][0]
    previous = None
    for index, (stamp, bar) in enumerate(zip(result['timestamp'], series['Bars'])):
        session = dt.datetime.fromtimestamp(stamp, dt.timezone.utc).astimezone(ZoneInfo('America/New_York')).date()
        available = dt.datetime.combine(session, dt.time(16), ZoneInfo('America/New_York')).astimezone(dt.timezone.utc)
        if (bar['Session'] != str(session) or dt.datetime.fromisoformat(bar['AvailableAt']) != available
                or previous is not None and session <= previous):
            raise ValueError('Price session/availability mismatch')
        for key in ('Open', 'High', 'Low', 'Close'):
            value = quote[key.lower()][index]
            if value is None or not math.isfinite(value) or value <= 0 or bar[key] != value:
                raise ValueError('Qualified OHLC does not reproduce captured source')
        if bar['Low'] > min(bar['Open'], bar['Close']) or bar['High'] < max(bar['Open'], bar['Close']):
            raise ValueError('Incoherent OHLC')
        previous = session
    return len(series['Bars'])


def qualify(corpus, vintages_path, macro_corpora):
    for name, expected in json.loads((corpus / 'input-hashes.json').read_text()).items():
        if sha(corpus / name) != expected.lower():
            raise ValueError(f'Frozen qualified input changed: {name}')
    universe = json.loads((corpus / 'universe.json').read_text())
    issuers = {row['symbol']: row for row in universe['issuers']}
    series = json.loads((corpus / 'series.json').read_text())
    if len(series) != len(issuers) or {row['Symbol'] for row in series} != set(issuers):
        raise ValueError('Qualified price universe mismatch')
    bars = 0
    for item in series:
        root = corpus / 'raw' / item['Symbol']
        record = json.loads((root / 'chart.json.capture.json').read_text())
        raw_path = verify_capture(root, dict(record, path='chart.json'))
        bars += verify_prices(json.loads(raw_path.read_text()), item)
    sec = json.loads((corpus / 'sources/manifest.json').read_text())
    seen = set()
    for record in sec:
        if not record['path'].startswith('sec/'):
            continue
        path = verify_capture(corpus / 'sources', record)
        symbol = path.name.split('.')[0]
        if symbol not in issuers or int(json.loads(path.read_text())['cik']) != int(issuers[symbol]['cik']):
            raise ValueError('SEC issuer identity mismatch')
        seen.add(symbol)
    if seen != set(issuers):
        raise ValueError('Incomplete SEC universe')
    expected_vintages = {}
    captures = 0
    for corpus_root in macro_corpora:
        for record in json.loads((corpus_root / 'manifest.json').read_text()):
            if not record['path'].startswith('macro/'):
                continue
            path = verify_capture(corpus_root, record)
            _, name, filename = record['path'].split('/')
            vintage = dt.date.fromisoformat(Path(filename).stem)
            available = dt.datetime.combine(vintage + dt.timedelta(days=1), dt.time(), ZoneInfo('America/Chicago')).astimezone(dt.timezone.utc)
            if dt.datetime.fromisoformat(record['observedAt']) < available:
                raise ValueError('Macro capture backdated before availability')
            reader = csv.reader(io.StringIO(path.read_text(encoding='utf-8-sig')))
            if next(reader) != ['observation_date', f'{name}_{vintage:%Y%m%d}']:
                raise ValueError('Unconfirmed ALFRED vintage')
            for date, value in reader:
                if value in ('', '.'):
                    continue
                if dt.date.fromisoformat(date) > vintage or not math.isfinite(float(value)):
                    raise ValueError('Invalid macro observation')
                key = f'{name}:{vintage}:{date}'
                if key in expected_vintages:
                    raise ValueError('Duplicate macro source version')
                expected_vintages[key] = (name, date, float(value), available, record['sha256'], dt.datetime.fromisoformat(record['observedAt']))
            captures += 1
    vintages = json.loads(vintages_path.read_text())
    if len(vintages) != len(expected_vintages) or len({row['VersionId'] for row in vintages}) != len(vintages):
        raise ValueError('Native macro corpus completeness mismatch')
    for row in vintages:
        actual = (row['Series'], row['ObservationDate'], row['Value'], dt.datetime.fromisoformat(row['AvailableAtUtc']),
                  row['Source'], dt.datetime.fromisoformat(row['RecordedAtUtc']))
        if actual != expected_vintages.get(row['VersionId']):
            raise ValueError('Native macro vintage does not reproduce retained capture')
    return dict(Status='PassedScopedRawSourceChecks', Instruments=len(issuers), PriceBars=bars, SecIssuers=len(seen),
                MacroCaptures=captures, MacroVintages=len(vintages), MarketSha256=sha(corpus / 'series.json'),
                SourceManifestSha256=sha(corpus / 'sources/manifest.json'), MacroSha256=sha(vintages_path),
                Limitations=['Same-vendor raw-to-qualified reconciliation, not cross-vendor certification',
                             'Reconstructed historical availability; actual ingestion occurred in 2026',
                             'Survivorship-selected universe; no dividend total returns; test periods already inspected'])


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('corpus', type=Path)
    parser.add_argument('vintages', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('macro_corpora', nargs='+', type=Path)
    args = parser.parse_args()
    result = qualify(args.corpus, args.vintages, args.macro_corpora)
    with args.output.open('x') as handle:
        json.dump(result, handle, indent=2)
    print(json.dumps(result))

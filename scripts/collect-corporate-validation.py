"""Capture a frozen external issuer sample without changing the initial control bytes."""
import argparse
import concurrent.futures
import datetime as dt
import hashlib
import json
import math
from pathlib import Path
import shutil
import time
import urllib.parse
import urllib.request
from zoneinfo import ZoneInfo


def qualify_prices(data, symbol):
    result = data['chart']['result'][0]
    if data['chart'].get('error') or result['meta']['symbol'] != symbol or result['meta']['currency'] != 'USD':
        raise ValueError('Unexpected market identity/currency')
    quotes = result['indicators']['quote'][0]
    dates = set()
    bars = []
    for index, timestamp in enumerate(result['timestamp']):
        session = dt.datetime.fromtimestamp(timestamp, dt.timezone.utc).astimezone(ZoneInfo('America/New_York')).date()
        if session in dates:
            raise ValueError('Duplicate market session')
        dates.add(session)
        values = [quotes[key][index] for key in ('open', 'high', 'low', 'close')]
        if any(value is None or not math.isfinite(value) or value <= 0 for value in values):
            raise ValueError('Missing/nonfinite/nonpositive OHLC')
        opening, high, low, close = values
        if low > min(opening, close) or high < max(opening, close) or low > high:
            raise ValueError('Invalid OHLC bounds')
        # 16:00 New York is conservative even on early-close sessions.
        available = dt.datetime.combine(session, dt.time(16), ZoneInfo('America/New_York')).astimezone(dt.timezone.utc)
        bars.append({'Session': session.isoformat(), 'AvailableAt': available.isoformat(), 'Open': opening,
                     'High': high, 'Low': low, 'Close': close, 'Volume': None, 'VolumeQualified': False})
    if not bars or [row['Session'] for row in bars] != sorted(day.isoformat() for day in dates):
        raise ValueError('Empty or unordered market series')
    return {'Symbol': symbol, 'Currency': 'USD', 'PriceConvention': 'SplitAdjustedOHLCNoDividends', 'Bars': bars}


def capture(path, url):
    metadata = path.with_suffix(path.suffix + '.capture.json')
    if path.exists() and metadata.exists():
        record = json.loads(metadata.read_text())
        if hashlib.sha256(path.read_bytes()).hexdigest() != record['sha256'] or record['url'] != url:
            raise ValueError('Retained capture changed')
        return record
    for attempt in range(3):
        try:
            request = urllib.request.Request(url, headers={'User-Agent': 'AlgoTrader academic research'})
            with urllib.request.urlopen(request, timeout=45) as response:
                raw = response.read(16 * 1024 * 1024 + 1)
            if not raw or len(raw) > 16 * 1024 * 1024:
                raise ValueError('Unexpected capture size')
            json.loads(raw)
            record = {'url': url, 'observedAt': dt.datetime.now(dt.timezone.utc).isoformat(),
                      'sha256': hashlib.sha256(raw).hexdigest(), 'size': len(raw), 'status': 'Captured'}
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(raw)
            metadata.write_text(json.dumps(record, indent=2))
            return record
        except Exception:
            if attempt == 2:
                raise
            time.sleep(attempt + 1)


def collect(universe, baseline_prices, baseline_sources, destination):
    plan = json.loads(universe.read_text())
    destination.mkdir(parents=True, exist_ok=True)
    frozen = destination / 'universe.json'
    if frozen.exists() and frozen.read_bytes() != universe.read_bytes():
        raise ValueError('The registered universe cannot change')
    frozen.write_bytes(universe.read_bytes())
    legacy = {row['Symbol']: row for row in json.loads(baseline_prices.read_text())}
    old_manifest = json.loads((baseline_sources / 'manifest.json').read_text())
    first = int(dt.datetime.fromisoformat(plan['priceStart']).replace(tzinfo=dt.timezone.utc).timestamp())
    last = int(dt.datetime.fromisoformat(plan['priceEndExclusive']).replace(tzinfo=dt.timezone.utc).timestamp())

    def issuer(item):
        symbol, cik = item['symbol'], item['cik']
        if item['cohort'] == 'Development':
            record = next(row for row in old_manifest if row['path'] == f'sec/{symbol}.companyfacts.json')
            source = baseline_sources / record['path']
            if hashlib.sha256(source.read_bytes()).hexdigest() != record['sha256']:
                raise ValueError('Original control source changed')
            target = destination / 'sources' / record['path']
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(source, target)
            return legacy[symbol], record, {'symbol': symbol, 'status': 'OriginalControlBytes'}
        raw_dir = destination / 'raw' / symbol
        identity = raw_dir / 'submissions.json'
        capture(identity, f'https://data.sec.gov/submissions/CIK{cik}.json')
        official = json.loads(identity.read_text())
        if str(official['cik']).zfill(10) != cik or symbol not in official['tickers']:
            raise ValueError(f'SEC identity mismatch: {symbol}')
        facts_path = destination / 'sources' / 'sec' / f'{symbol}.companyfacts.json'
        facts_capture = capture(facts_path, f'https://data.sec.gov/api/xbrl/companyfacts/CIK{cik}.json')
        if str(json.loads(facts_path.read_text())['cik']).zfill(10) != cik:
            raise ValueError('Companyfacts CIK mismatch')
        facts_capture = dict(facts_capture, path=f'sec/{symbol}.companyfacts.json')
        query = urllib.parse.urlencode({'period1': first, 'period2': last, 'interval': '1d', 'events': 'splits'})
        price_path = raw_dir / 'chart.json'
        capture(price_path, f'https://query1.finance.yahoo.com/v8/finance/chart/{symbol}?{query}')
        series = qualify_prices(json.loads(price_path.read_text()), symbol)
        if len(series['Bars']) < 2600 or series['Bars'][0]['Session'] > '2016-01-08' or series['Bars'][-1]['Session'] != '2026-10-16':
            raise ValueError(f'Insufficient declared market history: {symbol}')
        return series, facts_capture, {'symbol': symbol, 'status': 'Qualified', 'bars': len(series['Bars']),
                                      'cik': cik, 'name': official['name'], 'sic': official['sic'], 'sicDescription': official['sicDescription']}

    rows, captures, qualification = [], [], []
    with concurrent.futures.ThreadPoolExecutor(max_workers=2) as pool:
        for series, record, quality in pool.map(issuer, plan['issuers']):
            rows.append(series)
            captures.append(record)
            qualification.append(quality)
            print(json.dumps(quality), flush=True)
    (destination / 'series.json').write_text(json.dumps(rows, indent=2))
    (destination / 'sources' / 'manifest.json').write_text(json.dumps(captures, indent=2))
    (destination / 'qualification.json').write_text(json.dumps(qualification, indent=2))
    (destination / 'input-hashes.json').write_text(json.dumps({str(path.relative_to(destination)): hashlib.sha256(path.read_bytes()).hexdigest()
        for path in [frozen, destination / 'series.json', destination / 'sources' / 'manifest.json']}, indent=2))


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('universe', type=Path)
    parser.add_argument('baseline_prices', type=Path)
    parser.add_argument('baseline_sources', type=Path)
    parser.add_argument('destination', type=Path)
    args = parser.parse_args()
    collect(args.universe, args.baseline_prices, args.baseline_sources, args.destination)

"""Capture a preregistered broader universe with explicit warm-up and listing coverage."""
import argparse
import concurrent.futures
import datetime as dt
import hashlib
import importlib.util
import json
from pathlib import Path
import shutil
import urllib.parse

_spec = importlib.util.spec_from_file_location('corporate_capture', Path(__file__).with_name('collect-corporate-validation.py'))
capture_tools = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(capture_tools)


def validate_plan(plan):
    start = dt.date.fromisoformat(plan['observationStart'])
    warmup = dt.date.fromisoformat(plan['priceStart'])
    end = dt.date.fromisoformat(plan['priceEndExclusive'])
    cutoff = dt.datetime.fromisoformat(plan['evaluationCutoff'])
    items = plan['issuers']
    if (warmup >= start or (start - warmup).days < 365 or start >= end
            or cutoff.date() >= end or not 2 <= len(items) <= 20
            or len({x['symbol'] for x in items}) != len(items)
            or len({x['cik'] for x in items}) != len(items)
            or {x['cohort'] for x in items} != {'Development', 'External'}
            or any(not x['symbol'].isalnum() or len(x['cik']) != 10 or not x['cik'].isdigit()
                   or not x['sector'] for x in items)):
        raise ValueError('A disjoint bounded universe, explicit cohorts and separate warm-up are required')
    development = {x['symbol'] for x in items if x['cohort'] == 'Development'}
    external = {x['symbol'] for x in items if x['cohort'] == 'External'}
    if ('developmentSymbols' in plan and set(plan['developmentSymbols']) != development
            or 'externalSymbols' in plan and set(plan['externalSymbols']) != external
            or not set(plan.get('freshExternalSymbols', [])) <= external):
        raise ValueError('Declared cohorts and fresh holdout must match the registered issuer roles')


def qualify_history(series, plan, listed_at):
    bars = series['Bars']
    requested = dt.date.fromisoformat(plan['priceStart'])
    observation = dt.date.fromisoformat(plan['observationStart'])
    listing = dt.date.fromisoformat(listed_at)
    first = dt.date.fromisoformat(bars[0]['Session'])
    expected = max(requested, listing)
    if first > expected + dt.timedelta(days=10) or bars[-1]['Session'] != plan['evaluationCutoff'][:10]:
        raise ValueError('Requested historical coverage is absent; a shorter cached series cannot be reused')
    return dict(symbol=series['Symbol'], status='LaterListing' if listing > observation else 'Qualified',
                requestedObservationStart=plan['observationStart'], warmupStart=plan['priceStart'],
                firstSession=bars[0]['Session'], lastSession=bars[-1]['Session'], bars=len(bars), listingDate=listed_at)


def collect(plan_path, previous_data, destination):
    plan = json.loads(plan_path.read_text()); validate_plan(plan)
    destination.mkdir(exist_ok=True, parents=True)
    frozen = destination / 'universe.json'
    if frozen.exists() and frozen.read_bytes() != plan_path.read_bytes():
        raise ValueError('The registered universe is immutable')
    frozen.write_bytes(plan_path.read_bytes())
    old_path = previous_data / 'sources/manifest.json'
    old_manifest = {row['path']: row for row in json.loads(old_path.read_text())} if old_path.exists() else {}
    first = int(dt.datetime.fromisoformat(plan['priceStart']).replace(tzinfo=dt.timezone.utc).timestamp())
    last = int(dt.datetime.fromisoformat(plan['priceEndExclusive']).replace(tzinfo=dt.timezone.utc).timestamp())

    def issuer(item):
        symbol, cik = item['symbol'], item['cik']
        relative = f'sec/{symbol}.companyfacts.json'
        facts_path = destination / 'sources' / relative
        if relative in old_manifest:
            record = old_manifest[relative]
            source = previous_data / 'sources' / relative
            if hashlib.sha256(source.read_bytes()).hexdigest().lower() != record['sha256'].lower():
                raise ValueError('Retained SEC source changed')
            facts_path.parent.mkdir(exist_ok=True, parents=True)
            shutil.copyfile(source, facts_path)
            record = dict(record, reuse='RetainedOriginalCapture')
        else:
            identity = destination / 'raw' / symbol / 'submissions.json'
            capture_tools.capture(identity, f'https://data.sec.gov/submissions/CIK{cik}.json')
            official = json.loads(identity.read_text())
            if str(official['cik']).zfill(10) != cik or symbol not in official['tickers']:
                raise ValueError('Official issuer identity mismatch')
            record = dict(capture_tools.capture(facts_path, f'https://data.sec.gov/api/xbrl/companyfacts/CIK{cik}.json'), path=relative)
        if str(json.loads(facts_path.read_text())['cik']).zfill(10) != cik:
            raise ValueError('Companyfacts identity mismatch')
        query = urllib.parse.urlencode(dict(period1=first, period2=last, interval='1d', events='splits'))
        chart = destination / 'raw' / symbol / 'chart.json'
        capture_tools.capture(chart, f'https://query1.finance.yahoo.com/v8/finance/chart/{symbol}?{query}')
        raw = json.loads(chart.read_text())
        series = capture_tools.qualify_prices(raw, symbol)
        stamp = raw['chart']['result'][0]['meta']['firstTradeDate']
        listed_at = dt.datetime.fromtimestamp(stamp, dt.timezone.utc).date().isoformat()
        quality = dict(qualify_history(series, plan, listed_at), cohort=item['cohort'], sector=item['sector'], cik=cik)
        return series, record, quality

    rows, records, qualification = [], [], []
    with concurrent.futures.ThreadPoolExecutor(max_workers=2) as pool:
        for series, record, quality in pool.map(issuer, plan['issuers']):
            rows.append(series); records.append(record); qualification.append(quality)
            print(json.dumps(quality), flush=True)
    (destination / 'series.json').write_text(json.dumps(rows))
    (destination / 'sources/manifest.json').write_text(json.dumps(records, indent=2))
    (destination / 'qualification.json').write_text(json.dumps(qualification, indent=2))
    (destination / 'input-hashes.json').write_text(json.dumps({str(p.relative_to(destination)): hashlib.sha256(p.read_bytes()).hexdigest()
        for p in [frozen, destination / 'series.json', destination / 'sources/manifest.json']}, indent=2))


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('plan', type=Path)
    parser.add_argument('previous_data', type=Path)
    parser.add_argument('destination', type=Path)
    args = parser.parse_args()
    collect(args.plan, args.previous_data, args.destination)

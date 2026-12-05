"""Opt-in official filing capture for statements missing from a retained API response."""
import argparse
import datetime as dt
import importlib.util
import json
from pathlib import Path

spec = importlib.util.spec_from_file_location('calculation_collector', Path(__file__).with_name('collect-debt-calculations.py'))
collector = importlib.util.module_from_spec(spec)
spec.loader.exec_module(collector)


def latest_filing(raw, cik, through):
    document = json.loads(raw)
    if str(document.get('cik')).zfill(10) != cik:
        raise ValueError('Submission metadata belongs to another issuer')
    recent = document['filings']['recent']
    fields = ['accessionNumber', 'filingDate', 'reportDate', 'form', 'primaryDocument']
    if len({len(recent[field]) for field in fields}) != 1:
        raise ValueError('Publication metadata arrays must align')
    candidates = []
    for index in range(len(recent['form'])):
        row = {field: recent[field][index] for field in fields}
        if row['form'] in ['10-K', '10-Q', '10-K/A', '10-Q/A'] and dt.date.fromisoformat(row['filingDate']) <= through:
            if not row['reportDate'] or dt.date.fromisoformat(row['reportDate']) > dt.date.fromisoformat(row['filingDate']):
                raise ValueError('Invalid report/publication chronology')
            candidates.append(row)
    if not candidates:
        raise ValueError('No eligible financial filing in the retained recent metadata')
    return max(candidates, key=lambda row: (row['reportDate'], row['filingDate'], row['accessionNumber']))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('inputs', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('--through', required=True, type=dt.date.fromisoformat)
    parser.add_argument('--symbols', nargs='+', required=True)
    args = parser.parse_args()
    requested = json.loads(args.inputs.read_text())
    sources = {row['symbol']: row for row in requested}
    if len(sources) != len(requested) or len(set(args.symbols)) != len(args.symbols):
        raise ValueError('Unique input issuers required')
    if not set(args.symbols) <= sources.keys():
        raise ValueError('Unknown requested issuer')
    args.output.mkdir(exist_ok=False)
    client = collector.CaptureClient(requests_per_second=2, inline_html=True)
    receipts = []
    for symbol in args.symbols:
        source = sources[symbol]
        if not collector.local_name(symbol) or len(source['cik']) != 10 or not source['cik'].isdigit():
            raise ValueError('Safe issuer name and stable CIK required')
        directory = args.output / symbol
        directory.mkdir()
        url = 'https://data.sec.gov/submissions/CIK' + source['cik'] + '.json'
        raw, observed = client.get(url)
        name = collector.retain(directory, 'submissions', raw, '.json')
        filing = latest_filing(raw, source['cik'], args.through)
        capture = collector.collect_capture(directory, source['cik'], filing['accessionNumber'], client)
        receipt = {'symbol': symbol, 'cik': source['cik'], 'filing': filing,
                   'metadata': {'path': str((directory / name).resolve()), 'url': url,
                                'sha256': collector.digest(raw), 'observedAt': observed},
                   'capture': capture, 'directory': str(directory.resolve()),
                   'temporalMode': 'HistoricalReconstruction'}
        receipts.append(receipt)
        (args.output / 'attempts.json').write_text(json.dumps(receipts, indent=2) + '\n')
        if capture['status'] != 'Captured' or capture.get('instanceStatus') != 'Captured':
            raise ValueError('Required filing evidence was not captured; no complete input is published')
        print(symbol, filing['accessionNumber'], 'captured', flush=True)
    (args.output / 'filings.json').write_text(json.dumps(receipts, indent=2) + '\n')


if __name__ == '__main__':
    main()

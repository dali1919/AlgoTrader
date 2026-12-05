"""Collect a frozen 100-issuer feasibility pilot; never fit or admit market data.

Reuse the native qualification runner and shared SEC evidence collector. A bounded
filing sample measures capture yield, not exhaustive historical debt qualification.
"""
import argparse
import concurrent.futures
import datetime as dt
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import re


def load_module(name, filename):
    spec = importlib.util.spec_from_file_location(name, Path(__file__).with_name(filename))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


collector = load_module('pilot_debt_collector', 'collect-debt-calculations.py')
inventory = load_module('pilot_inventory', 'expansion_inventory.py')


def digest(raw):
    return hashlib.sha256(raw).hexdigest()


def write_json(path, value, exclusive=False):
    raw = (json.dumps(value, indent=2, allow_nan=False) + '\n').encode()
    if exclusive:
        with path.open('xb') as stream:
            stream.write(raw)
    else:
        temporary = path.with_suffix(path.suffix + '.tmp')
        temporary.write_bytes(raw)
        temporary.replace(path)


def validate_roster(rows):
    if (len(rows) != 100 or len({r['symbol'] for r in rows}) != 100
            or len({r['cik'] for r in rows}) != 100):
        raise ValueError('Exactly 100 distinct issuer identities must remain in the pilot')
    if any(not re.fullmatch(r'[A-Z][A-Z0-9.-]{0,14}', r['symbol'])
           or not re.fullmatch(r'[0-9]{10}', r['cik']) or int(r['cik']) == 0 for r in rows):
        raise ValueError('Safe symbols and exact ten-digit ASCII CIKs are required')
    if (sum(r['origin'] == 'retained62' for r in rows) != 62
            or sum(r['origin'] == 'lifecycle-stress' for r in rows) < 20
            or any(r['origin'] not in ['retained62', 'new-active', 'lifecycle-stress'] for r in rows)):
        raise ValueError('Preserve 62 diagnostic issuers and at least 20 lifecycle stress cases')


def validate_issuer(document, cik, kind):
    value = document.get('cik')
    if type(value) is int:
        identity = str(value).zfill(10)
    elif isinstance(value, str) and re.fullmatch(r'[0-9]{1,10}', value):
        identity = value.zfill(10)
    else:
        raise ValueError('SEC issuer identity is not an ASCII CIK')
    if identity != cik or kind not in ['companyfacts', 'submissions']:
        raise ValueError('SEC response belongs to another issuer or source kind')
    if kind == 'companyfacts' and not isinstance(document.get('facts'), dict):
        raise ValueError('CompanyFacts response must contain a facts object')
    if kind == 'submissions' and not isinstance(document.get('filings'), dict):
        raise ValueError('Submissions response must contain filing metadata')


def verify_receipt(receipt):
    raw = Path(receipt['path']).read_bytes()
    if digest(raw) != receipt['sha256']:
        raise ValueError('Retained capture checksum mismatch')
    return raw


def select_accessions(document, through, budget):
    if type(budget) is not int or not 1 <= budget <= 3:
        raise ValueError('The registered capture sample is bounded to one through three filings')
    deadline = dt.date.fromisoformat(through)
    chosen = {}
    facts = document.get('facts', {}).get('us-gaap', {}).get('Assets', {}).get('units', {}).get('USD', [])
    for row in facts:
        if row.get('start') or row.get('form') not in ['10-K', '10-Q', '10-K/A', '10-Q/A']:
            continue
        filed = dt.date.fromisoformat(row['filed'])
        if dt.date.fromisoformat(row['end']) > filed:
            raise ValueError('Economic period exceeds publication date')
        accession = row['accn']
        if not re.fullmatch(r'[0-9]{10}-[0-9]{2}-[0-9]{6}', accession):
            raise ValueError('Invalid accession')
        if accession in chosen and chosen[accession] != filed:
            raise ValueError('Conflicting accession publication dates')
        chosen[accession] = filed
    eligible = sorted((date, acc) for acc, date in chosen.items()
                      if dt.date(2005, 1, 1) <= date <= deadline)
    if not eligible:
        return []
    indices = [len(eligible) - 1] if budget == 1 else [0, len(eligible) - 1]
    if budget == 3:
        indices.append(len(eligible) // 2)
    return [eligible[i][1] for i in sorted(set(indices))]


def reconcile_statuses(roster, statuses):
    expected = {r['symbol'] for r in roster}
    actual = [r['symbol'] for r in statuses]
    if len(actual) != len(set(actual)) or set(actual) != expected:
        raise ValueError('Every frozen issuer needs exactly one explicit disposition')
    return {r['symbol']: r for r in statuses}


def load_protocol(path):
    raw = path.read_bytes()
    receipt = json.loads(path.with_suffix('.receipt.json').read_text())
    if digest(raw) != receipt['protocolSha256']:
        raise ValueError('Frozen protocol changed')
    protocol = json.loads(raw)
    validate_roster(protocol['roster'])
    calendar = Path(protocol['calendar']['path'])
    if not calendar.is_absolute():
        calendar = path.parent / calendar
    if digest(calendar.read_bytes()) != protocol['calendar']['sha256']:
        raise ValueError('Frozen decision calendar changed')
    sessions = json.loads(calendar.read_text())
    dates = [r['session'] for r in sessions]
    if not dates or dates != sorted(set(dates)) or dates[-1] != protocol['throughSession']:
        raise ValueError('Unique ordered sessions ending at the frozen cutoff are required')
    protocol['calendar']['path'] = str(calendar.resolve())
    for row in protocol['roster']:
        if row.get('identityReceipt'):
            source = Path(row['identityReceipt']['path'])
            if not source.is_absolute():
                row['identityReceipt']['path'] = str((path.parent / source).resolve())
    return protocol


def capture_sources(protocol_path, output):
    protocol = load_protocol(protocol_path)
    output.mkdir(parents=True, exist_ok=True)
    binding = {'protocolSha256': digest(protocol_path.read_bytes()),
               'collectorSha256': digest(Path(__file__).read_bytes()),
               'sourceCollectorSha256': digest(Path(collector.__file__).read_bytes())}
    binding_path = output / 'binding.json'
    if binding_path.exists() and json.loads(binding_path.read_text()) != binding:
        raise ValueError('Resume directory belongs to another protocol or collector')
    if not binding_path.exists():
        write_json(binding_path, binding, exclusive=True)
    client = collector.CaptureClient(requests_per_second=2, inline_html=True)
    captures_path = output / 'source-receipts.json'
    receipts = json.loads(captures_path.read_text()) if captures_path.exists() else []
    keys = [(r['symbol'], r['kind']) for r in receipts]
    if len(keys) != len(set(keys)):
        raise ValueError('Duplicate source receipts')
    def capture_issuer_sources(row):
        symbol, cik = row['symbol'], row['cik']
        directory = output / symbol
        directory.mkdir(exist_ok=True)
        records = []
        for kind in ['submissions', 'companyfacts']:
            previous = next((r for r in receipts if (r['symbol'], r['kind']) == (symbol, kind)), None)
            if previous:
                if previous['status'] == 'Captured':
                    validate_issuer(json.loads(verify_receipt(previous)), cik, kind)
                continue
            url = ('https://data.sec.gov/submissions/CIK' + cik + '.json' if kind == 'submissions'
                   else 'https://data.sec.gov/api/xbrl/companyfacts/CIK' + cik + '.json')
            record = {'symbol': symbol, 'cik': cik, 'kind': kind, 'url': url}
            try:
                # Reuse exact pre-freeze identity metadata; it contains no price targets.
                discovery = row.get('identityReceipt') if kind == 'submissions' else None
                if discovery:
                    if discovery['url'] != url:
                        raise ValueError('Identity metadata URL does not match the selected CIK')
                    raw = verify_receipt(discovery)
                    observed = discovery['observedAt']
                else:
                    raw, observed = client.get(url)
                validate_issuer(json.loads(raw), cik, kind)
                name = collector.retain(directory, kind, raw, '.json')
                record.update(status='Captured', path=str((directory / name).resolve()),
                              sha256=digest(raw), observedAt=observed, bytes=len(raw))
            except (OSError, ValueError, KeyError) as error:
                record.update(status='Blocked', reason=type(error).__name__ + ': ' + str(error))
            records.append(record)
        return records

    # One globally rate-limited client is shared by all workers. Only this thread
    # updates the journal, preserving one checkpoint per completed issuer.
    with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:
        jobs = [pool.submit(capture_issuer_sources, row) for row in protocol['roster']]
        for future in concurrent.futures.as_completed(jobs):
            receipts.extend(future.result())
            write_json(captures_path, receipts)

    def capture_issuer_evidence(row):
        symbol, cik = row['symbol'], row['cik']
        directory = output / symbol
        fact = next(r for r in receipts if (r['symbol'], r['kind']) == (symbol, 'companyfacts'))
        if fact['status'] != 'Captured':
            return None, {'symbol': symbol, 'status': 'Blocked', 'reason': fact['reason']}
        source = {k: fact[k] for k in ['symbol', 'cik', 'path', 'sha256', 'observedAt']}
        document = json.loads(verify_receipt(fact))
        try:
            accessions = select_accessions(document, protocol['throughSession'], protocol['filingSampleBudgetPerIssuer'])
        except ValueError as error:
            return None, {'symbol': symbol, 'status': 'Blocked', 'reason': str(error)}
        evidence = directory / 'evidence'
        evidence.mkdir(exist_ok=True)
        prior = evidence / 'manifest.json'
        captured = {}
        if prior.exists():
            manifest = json.loads(prior.read_text())
            if manifest['cik'] != cik or manifest['companyFactsSha256'] != fact['sha256']:
                raise ValueError('Filing sample belongs to another capture')
            for item in manifest['captures']:
                for field, hash_field in [('path', 'sha256'), ('indexPath', 'indexSha256'),
                                         ('instancePath', 'instanceSha256'), ('htmlPath', 'htmlSha256')]:
                    if field in item:
                        if not collector.local_name(item[field]):
                            raise ValueError('Unsafe evidence path')
                        verify_receipt({'path': str(evidence / item[field]), 'sha256': item[hash_field]})
                captured[item['accession']] = item
        if not set(captured) <= set(accessions):
            raise ValueError('Unregistered filing in sampled evidence')
        with concurrent.futures.ThreadPoolExecutor(max_workers=3) as pool:
            jobs = [pool.submit(collector.collect_capture, evidence, cik, accession, client)
                    for accession in accessions if accession not in captured]
            for future in concurrent.futures.as_completed(jobs):
                item = future.result()
                captured[item['accession']] = item
                collector.save_manifest(evidence, source, captured)
        status = {'symbol': symbol, 'status': 'SourcesCapturedPendingNativeQualification',
                                'sampledFilings': len(accessions),
                                'calculationCaptures': sum(r['status'] == 'Captured' for r in captured.values()),
                                'instanceCaptures': sum(r.get('instanceStatus') == 'Captured' for r in captured.values()),
                                'historicalDebtCoverage': 'Bounded sample; not exhaustive'}
        return collector.save_manifest(evidence, source, captured), status

    sources = []
    issuer_statuses = []
    order = {row['symbol']: i for i, row in enumerate(protocol['roster'])}
    with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:
        jobs = [pool.submit(capture_issuer_evidence, row) for row in protocol['roster']]
        for future in concurrent.futures.as_completed(jobs):
            source, status = future.result()
            if source is not None:
                sources.append(source)
                sources.sort(key=lambda row: order[row['symbol']])
            issuer_statuses.append(status)
            issuer_statuses.sort(key=lambda row: order[row['symbol']])
            write_json(output / 'inputs-with-calculations.json', sources)
            write_json(output / 'issuer-statuses.json', issuer_statuses)
            print(status['symbol'], status['status'], status.get('sampledFilings', 0), 'sampled filings', flush=True)
    reconcile_statuses(protocol['roster'], issuer_statuses)
    write_json(output / 'capture-completion.json', {'issuerCount': 100, 'sourceInputs': len(sources),
               'protocolSha256': binding['protocolSha256'], 'completedAt': dt.datetime.now(dt.timezone.utc).isoformat(),
               'marketStatus': 'NotAdmitted; credentials and independent market/security/event review required',
               'trainingPerformed': False})


def summarize(protocol_path, capture_path, intervals_path, output):
    protocol = load_protocol(protocol_path)
    captured = reconcile_statuses(protocol['roster'], json.loads((capture_path / 'issuer-statuses.json').read_text()))
    native = json.loads(Path(str(intervals_path) + '.statuses.json').read_text())
    native_symbols = [r['symbol'] for r in native]
    expected_native = {s for s, r in captured.items() if r['status'] != 'Blocked'}
    if len(native_symbols) != len(set(native_symbols)) or set(native_symbols) != expected_native:
        raise ValueError('Native dispositions do not reconcile with source captures')
    by_symbol = {}
    for line in intervals_path.open():
        row = json.loads(line)
        by_symbol.setdefault(row['symbol'], []).append(row)
    parsed = {r['symbol'] for r in native if r['status'] == 'ParsedAndBuilt'}
    if set(by_symbol) != parsed:
        raise ValueError('Interval issuers do not reconcile with native successes')
    calendar = json.loads(Path(protocol['calendar']['path']).read_text())
    metrics = []
    for row in protocol['roster']:
        symbol = row['symbol']
        if symbol not in parsed:
            status = next((r for r in native if r['symbol'] == symbol), captured[symbol])
            metrics.append({'symbol': symbol, 'origin': row['origin'], 'status': 'Blocked', 'reason': status.get('reason')})
            continue
        intervals = by_symbol[symbol]
        measure = inventory.measure(intervals, len(calendar))
        for interval in intervals:
            first, last = interval['firstIndex'], interval['endExclusive']
            if (interval['firstSession'] != calendar[first]['session']
                    or interval['throughSession'] != calendar[last - 1]['session']
                    or interval['coveredSessions'] != last - first):
                raise ValueError('Native intervals rebound to another calendar')
        metrics.append({'symbol': symbol, 'origin': row['origin'], 'status': 'NativeCoverageMeasured', **measure})
    source_receipts = json.loads((capture_path / 'source-receipts.json').read_text())
    for receipt in source_receipts:
        if receipt['status'] == 'Captured':
            verify_receipt(receipt)
    result = {'status': 'FundamentalPilotMeasuredMarketBlocked', 'temporalMode': 'HistoricalReconstruction',
              'protocolSha256': digest(protocol_path.read_bytes()), 'intervalsSha256': digest(intervals_path.read_bytes()),
              'calendarSha256': protocol['calendar']['sha256'], 'firstSession': calendar[0]['session'],
              'lastSession': calendar[-1]['session'], 'selectedIssuers': 100, 'nativeParsedIssuers': len(parsed),
              'nativeBlockedIssuers': len(native)-len(parsed),
              'sourceBlockedIssuers': sum(r['status'] == 'Blocked' for r in captured.values()),
              'rawCapturedBytes': sum(r.get('bytes', 0) for r in source_receipts),
              'completeNineIssuerSessions': sum(r.get('completeSessions', 0) for r in metrics),
              'eightNonDebtIssuerSessions': sum(r.get('completeSessions', 0)+r.get('debtOnlyMissingSessions', 0) for r in metrics),
              'issuersEverNineComplete': sum(r.get('completeSessions', 0)>0 for r in metrics),
              'issuersEverEightNonDebtAvailable': sum(r.get('completeSessions', 0)+r.get('debtOnlyMissingSessions', 0)>0 for r in metrics),
              'perIssuer': metrics, 'newMarketAdmissions': 0, 'newJointAdmissions': 0,
              'trainingPerformed': False, 'filingSampling': 'Earliest/middle/latest eligible Assets accessions, at most three per issuer; not exhaustive debt recovery',
              'credentialPresence': {n: bool(os.getenv(n)) for n in ['TWELVEDATA_API_KEY', 'ALPACA_API_KEY_ID', 'ALPACA_API_SECRET_KEY']},
              'limitations': ['Contemporary and purposive feasibility selection, not a historical investable universe',
                             'Structural-event labels are candidates, not qualified continuity',
                             'Partial debt source sample; do not interpret nine-factor coverage as exhaustive',
                             'Eight-factor availability is diagnostic, not an admitted model profile',
                             'No market, target, statistical-power or prospective acceptance established']}
    write_json(output, result, exclusive=True)
    print(json.dumps({k: v for k, v in result.items() if k not in ['perIssuer', 'limitations', 'credentialPresence']}, indent=2))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest='command', required=True)
    capture = commands.add_parser('capture')
    capture.add_argument('protocol', type=Path)
    capture.add_argument('output', type=Path)
    summary = commands.add_parser('summarize')
    summary.add_argument('protocol', type=Path)
    summary.add_argument('captures', type=Path)
    summary.add_argument('intervals', type=Path)
    summary.add_argument('output', type=Path)
    args = parser.parse_args()
    if args.command == 'capture':
        capture_sources(args.protocol, args.output)
    else:
        summarize(args.protocol, args.captures, args.intervals, args.output)


if __name__ == '__main__':
    main()

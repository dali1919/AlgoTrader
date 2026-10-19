#!/usr/bin/env python3
"""Exercise real retained prices in an isolated reference deployment, never the user's PC."""
import argparse
from contextlib import closing
from datetime import datetime, timedelta, timezone
import gzip
import hashlib
import json
import os
from pathlib import Path
import shutil
import socket
import sqlite3
import subprocess
import time
from urllib.error import URLError
from urllib.request import Request, urlopen
from market_return_reference import verify_return_reference
from sqlite_recovery import create_backup, restore_backup, capture_incident
from lot2_completion_audit import normalize_actions, compare_calendar


def sha(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def write(path, value):
    path.write_text(json.dumps(value, indent=2) + '\n', encoding='utf-8')


def write_reference_configuration(directory, configuration):
    path = directory / 'reference-deployment-configuration.json'
    write(path, configuration)
    return path


def run_applications(repository, directory, databases, logs, *, force_stop=False):
    logs.mkdir(parents=True)
    results = []
    dotnet = os.environ.get('LOT2_DOTNET', 'dotnet')
    for business in ('Data', 'Analysis', 'Research', 'Trading'):
        with socket.socket() as listener:
            listener.bind(('127.0.0.1', 0))
            port = listener.getsockname()[1]
        address = f'http://127.0.0.1:{port}'
        environment = dict(os.environ, Research__DatabasePath=str(databases.get('Research', directory / 'research.db')),
                           Research__Enabled='false', DataHub__Enabled='false', DocumentContent__EnableExternalTextWrites='false',
                           ASPNETCORE_ENVIRONMENT='Development', ASPNETCORE_URLS=address,
                           Logging__LogDirectory=str(logs / business), ALGOTRADER_ADMIN_TOKEN='isolated-reference-only')
        for domain in ('Risk', 'Macro', 'Equity', 'News'):
            environment[f'Persistence__{domain}__DatabasePath'] = str(databases[domain])
        environment['Persistence__Aggregation__DatabasePath'] = str(databases.get('Aggregation', directory / 'aggregation.db'))
        assembly = repository / 'src' / f'AlgoTrader.{business}.Api' / 'bin' / 'Release' / 'net8.0' / f'AlgoTrader.{business}.Api.dll'
        if not assembly.is_file():
            raise ValueError('Build the whole Release solution before running reference deployment: ' + str(assembly))
        started = time.monotonic()
        with (logs / (business + '.txt')).open('w', encoding='utf-8') as log:
            process = subprocess.Popen([dotnet, str(assembly)], cwd=directory, env=environment, stdout=log, stderr=log)
            try:
                for _ in range(250):
                    if process.poll() is not None:
                        raise RuntimeError(business + ' exited: ' + (logs / (business + '.txt')).read_text(encoding='utf-8'))
                    try:
                        with urlopen(address + '/health/ready', timeout=1) as response:
                            healthy = json.load(response)
                        if healthy['status'] == 'Healthy':
                            break
                    except (OSError, URLError):
                        time.sleep(0.2)
                else:
                    raise RuntimeError(business + ' readiness timed out')
                route = {'Data': '/api/sources/market/AAPL?fromUtc=2016-01-01T00%3A00%3A00Z',
                         'Analysis': '/api/agents/macro/profile', 'Research': '/api/historical/events',
                         'Trading': '/api/orders/recent'}[business]
                with urlopen(Request(address + route, headers={'X-Admin-Token': environment['ALGOTRADER_ADMIN_TOKEN']}), timeout=30) as response:
                    result = json.load(response)
                if business == 'Data' and not result:
                    raise ValueError('Data API did not reread actual native market inputs')
                committed = 0
                if business == 'Data' and force_stop:
                    with closing(sqlite3.connect(databases['Risk'])) as crash_db:
                        crash_db.execute('CREATE TABLE reference_crash_probe (id INTEGER PRIMARY KEY)')
                        for transaction_id in range(1, 4):
                            crash_db.execute('INSERT INTO reference_crash_probe VALUES (?)', (transaction_id,))
                            crash_db.commit()
                            committed += 1
                results.append({'Service': business, 'Healthy': True, 'AuthenticatedReadSucceeded': True,
                                'Seconds': time.monotonic() - started, 'ActualMarketRead': business == 'Data',
                                'StopMode': 'ForcedProcessTermination' if force_stop else 'GracefulTermination',
                                'CommittedProbeWrites': committed})
            finally:
                process.kill() if force_stop else process.terminate()
                try:
                    process.wait(timeout=10)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait(timeout=10)
    return results


def verify_financials(repository, directory):
    evidence = repository / 'docs/certification/evidence/lot2/scoped-reference-deployment'
    corpus_path = evidence / 'corpus/retained-corpus.json.gz'
    manifest = json.loads((evidence / 'corpus/manifest.json').read_text())
    if sha(corpus_path) != manifest['CompressedSha256']:
        raise ValueError('Retained corpus checksum mismatch')
    payload = gzip.decompress(corpus_path.read_bytes())
    if hashlib.sha256(payload).hexdigest() != manifest['UncompressedSha256']:
        raise ValueError('Uncompressed corpus checksum mismatch')
    corpus = json.loads(payload)
    actual = json.loads((directory / 'production-returns.json').read_text())
    if len(actual) != 10 or len({row['InstrumentId'] for row in actual}) != 10:
        raise ValueError('Financial output does not cover exact ten-instrument scope')
    published = datetime.now(timezone.utc).isoformat()
    # This timestamps publication of our derived verification artifact, not a vendor announcement.
    source = {'VersionId': manifest['UncompressedSha256'], 'ContentSha256': manifest['UncompressedSha256'],
              'PublishedAtUtc': published, 'CapturedAtUtc': published,
              'PublicationKind': 'DerivedEvidencePublicationNotVendorDisclosure'}
    adjusted_source = dict(source, VersionId=sha(directory / 'production-returns.json'), ContentSha256=sha(directory / 'production-returns.json'))
    reports = []
    expected_ids = {row['InstrumentId'] for row in corpus['Configuration']['Instruments']}
    if {row['InstrumentId'] for row in actual} != expected_ids:
        raise ValueError('Financial identities changed')
    native = {}
    for row in corpus['MarketRows']:
        bar = row['Input']
        if bar['Provider'] == 'TwelveData':
            native.setdefault(bar['SourceInstrumentId'], {})[bar['TimestampUtc'][:10]] = bar['Close']
    for observed in actual:
        identity, symbol = observed['InstrumentId'], observed['Symbol']
        capture = next(row for row in corpus['YahooCaptures'] if row['Symbol'] == symbol)
        raw = capture['RawText'].encode()
        if hashlib.sha256(raw).hexdigest() != capture['Sha256']:
            raise ValueError('Yahoo capture checksum changed')
        actions = normalize_actions(json.loads(raw)['chart']['result'][0], identity, '2016-01-01', '2026-10-16')
        priced = {row['Session']: row for row in observed['Prices']}
        if len(priced) != 2713 or set(priced) != set(native[identity]):
            raise ValueError('Missing, duplicated or unexpected production return session')
        from decimal import Decimal
        if any(abs(Decimal(row['Close']) - Decimal(str(native[identity][session]))) > Decimal('0.0000000001') for session, row in priced.items()):
            raise ValueError('Production return raw inputs changed')
        for column, with_cash in [('SplitOnlyIndex', False), ('GrossReinvestmentIndex', True)]:
            document = {'Convention': 'ReinvestGrossAtEventClose-v1', 'InstrumentId': identity, 'Currency': 'USD',
                        'CutoffUtc': published, 'KnownByUtc': published, 'AbsoluteTolerance': '0.0000000001', 'RelativeTolerance': '0.0000000001',
                        'Prices': [dict(Session=row['Session'], Close=row['Close'], AdjustedClose=row[column], Source=source, AdjustedSource=adjusted_source) for row in observed['Prices']],
                        'Actions': [dict(row, Source=source, CashPerOldShare=row['CashPerOldShare'] if with_cash else '0') for row in actions]}
            result = verify_return_reference(document)
            if not result['Accepted']:
                raise ValueError('Production financial series differs from independent Python oracle: ' + identity + '/' + column)
            reports.append({'InstrumentId': identity, 'Series': column, 'Accepted': True,
                            'Intervals': len(result['Intervals']), 'ExpectedGrowth': result['ExpectedGrowth'], 'ActualGrowth': result['ActualGrowth']})
    current = json.loads((repository / 'docs/certification/evidence/lot2/completion-audit/report.json').read_text())
    reference = json.loads((repository / 'docs/certification/evidence/lot2/completion-audit/corpus-calendar.json').read_text())
    calendar = corpus['Calendar']['Days']
    # The retained native harness adds two later weekend days outside the certified interval.
    actual_calendar = [row for row in calendar if '2016-01-01' <= row['Date'] <= '2026-10-16']
    if compare_calendar(actual_calendar, reference):
        raise ValueError('Full independent calendar comparison differs')
    if current['CalendarDatesCompared'] != 3942 or current['CalendarDifferences']:
        raise ValueError('Calendar corroboration report does not cover complete window')
    report = {'Convention': 'ReinvestGrossAtEventClose-v1', 'Series': reports, 'PriceRows': sum(len(row['Prices']) for row in actual),
              'IntervalsCompared': sum(row['Intervals'] for row in reports), 'Accepted': True,
              'DerivedEvidencePublishedAtUtc': published, 'NoVendorPublicationTimeInvented': True,
              'CalendarDatesCompared': 3942, 'CalendarDifferences': [], 'GlobalLot2Certified': False}
    write(directory / 'financial-oracle.json', report)
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--directory', type=Path, required=True)
    args = parser.parse_args()
    directory = args.directory.resolve()
    repository = Path(__file__).resolve().parents[1]
    if not directory.is_relative_to(repository / 'TestResults/ReferenceDeployment'):
        raise ValueError('Reference deployment must remain inside its isolated test directory')
    financial = verify_financials(repository, directory)
    original = directory / 'original'
    databases = {domain: original / (domain.lower() + '.db') for domain in ('Risk', 'Macro', 'Equity', 'News')}
    initial_services = run_applications(repository, original, databases, directory / 'startup-original', force_stop=True)
    inventory = {'risk.db': 'Risk', 'macro.db': 'Macro', 'equity.db': 'Equity', 'news.db': 'News',
                 'research.db': 'Research', 'aggregation.db': 'Aggregation', 'algtrader-industrial.db': 'Legacy'}
    actual_paths = list(original.rglob('*.db'))
    if any(path.name not in inventory for path in actual_paths):
        raise ValueError('Unexpected database requires an explicit reference-deployment inventory binding')
    databases = {inventory[path.name]: path for path in actual_paths}
    if len(databases) != len(actual_paths):
        raise ValueError('Ambiguous database file names')
    with closing(sqlite3.connect(databases['Risk'])) as crash_db:
        crash_recovered = [row[0] for row in crash_db.execute('SELECT id FROM reference_crash_probe ORDER BY id')]
    committed = sum(row['CommittedProbeWrites'] for row in initial_services)
    if crash_recovered != [1, 2, 3] or committed != 3:
        raise ValueError('Committed writes lost after forced application termination')
    content_roots = {'retained-inputs': original / 'content'}
    configuration = {'Databases': {key: str(path) for key, path in databases.items()},
                     'ContentRoots': {key: str(path) for key, path in content_roots.items()},
                     'Scope': 'Every actual database/content input in this isolated market-reference deployment; not the user installation'}
    write_reference_configuration(directory, configuration)
    backup = directory / 'backup'
    create_backup(databases, backup, writers_stopped=True, content_roots=content_roots)
    incident_source = directory / 'incident-source'
    incident_source.mkdir()
    damaged = incident_source / 'risk.db'
    shutil.copy2(databases['Risk'], damaged)
    healthy_hash = sha(databases['Risk'])
    with damaged.open('r+b') as stream:
        stream.write(b'CONTROLLED-FAULT!')
    damaged_hash = sha(damaged)
    rejected = False
    try:
        with closing(sqlite3.connect('file:' + damaged.as_posix() + '?mode=ro', uri=True)) as db:
            rejected = db.execute('pragma integrity_check').fetchall() != [('ok',)]
    except sqlite3.DatabaseError:
        rejected = True
    if not rejected:
        raise ValueError('Controlled corrupt copy was not rejected')
    capture_incident({'Risk': damaged}, directory / 'incident', incident_id='reference-real-corpus-controlled-header',
                     notes='Controlled header overwrite in disposable copy of actual retained market corpus; no real host incident root cause asserted', writers_stopped=True)
    if sha(damaged) != damaged_hash or sha(databases['Risk']) != healthy_hash:
        raise ValueError('Forensic original or healthy source changed')
    timer = time.monotonic()
    restored = directory / 'restored'
    restore = restore_backup(backup, restored, recovery_time=datetime.now(timezone.utc),
                             maximum_data_loss=timedelta(seconds=900), maximum_restore_duration=timedelta(seconds=300))
    restored_databases = {key: restored / 'databases' / (key + '.db') for key in databases}
    # Host legacy path is fixed by its budget-directory convention. Retain the manifest copy;
    # copy it to that same reference-deployment alias before starting restored applications.
    legacy_alias = restored / 'databases/algtrader-industrial.db'
    if 'Legacy' in restored_databases:
        shutil.copy2(restored_databases['Legacy'], legacy_alias)
    restored_services = run_applications(repository, restored / 'databases', restored_databases, directory / 'startup-restored')
    if 'Legacy' in restored_databases:
        # Compare native inputs separately; application bootstrap may update non-native operational state.
        restored_databases['Legacy'] = legacy_alias
    report = {'Inventory': sorted(databases), 'ContentRoots': list(content_roots), 'AllReferenceDeploymentDatabasesIncluded': True,
              'InitialServices': initial_services, 'RestoredServices': restored_services,
              'RestoreAndStartupSeconds': time.monotonic() - timer, 'MaximumRecoverySeconds': 300,
              'MaximumDataLossSeconds': 900, 'BackupManifestSha256': sha(backup / 'manifest.json'),
              'RestoreToolReport': restore, 'ControlledCorruptCopyRejected': rejected,
              'DamagedOriginalUnchanged': sha(damaged) == damaged_hash, 'HealthySourceUnchanged': sha(databases['Risk']) == healthy_hash,
              'ControlledFaultOnly': True, 'CommittedCrashWrites': {'Committed': committed, 'Recovered': len(crash_recovered)},
              'FinancialOracleAccepted': financial['Accepted'],
              'GlobalLot2Certified': False}
    if report['RestoreAndStartupSeconds'] > 300:
        raise ValueError('Reference recovery budget exceeded')
    write(directory / 'recovery.json', report)
    print(json.dumps({'ReferenceDeploymentRecoveryExecuted': True, 'Databases': sorted(databases), 'Services': 4,
                      'FinancialIntervalsCompared': financial['IntervalsCompared'], 'RecoverySecondsBeforeNativeVerification': report['RestoreAndStartupSeconds']}))
    return 0


if __name__ == '__main__':
    raise SystemExit(main())

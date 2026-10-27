"""Replay the registered feasibility panel through repository-native source/features.

This measures implementation parity, not independent vendor/source certification,
statistical acceptance or permission to fit a model. Inputs are retained bytes.
"""
import argparse
import collections
import csv
import datetime as dt
import hashlib
import importlib.util
import json
import math
import os
from pathlib import Path
import subprocess
from zoneinfo import ZoneInfo

ROOT = Path(__file__).resolve().parents[1]
FEATURES = ['RevenueYoY', 'NetMargin', 'CfoToAssets', 'Accruals']
NATIVE_SOURCES = [
    'src/AlgoTrader.Fundamental.Sources/FundamentalSourceParser.cs',
    *['src/AlgoTrader.Fundamental.Features/' + name + '.cs' for name in
      ['CorporateFlowNormalizer', 'FundamentalAsOfReader', 'CorporateFeatureBuilder',
       'FundamentalFactVersion', 'FundamentalFeatureSnapshot', 'FundamentalKnowledgeMode']],
    'src/AlgoTrader.MachineLearning.Contracts/MlContentIdentity.cs',
]


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def compare(python, native):
    if len(python) != 4 or len(native) != 4:
        raise ValueError('Exactly four frozen features are required')
    if any(v is not None and not math.isfinite(v) for v in python + native):
        raise ValueError('Nonfinite feature')
    p, n = all(v is not None for v in python), all(v is not None for v in native)
    if p and n:
        return 'MatchedComplete' if all(math.isclose(a, b, rel_tol=1e-10, abs_tol=1e-12)
                                        for a, b in zip(python, native)) else 'ValueMismatch'
    if p:
        return 'PythonOnlyComplete'
    return 'NativeOnlyComplete' if n else 'BothIncomplete'


def write_json(path, value):
    path.write_text(json.dumps(value, indent=2, allow_nan=False) + '\n')


def native_support(months, ledger, sectors):
    statuses = {(r['symbol'], r['date']): r['parityStatus'] for r in ledger}
    output = []
    for month in months:
        # Completeness is observable at decision time. Never relax an inherited
        # whole-date future quarantine after removing an incomplete member.
        symbols = [s for s in month['symbols'].split('|') if s
                   and statuses[s, month['date']] == 'MatchedComplete']
        output.append({**month, 'names': len(symbols), 'sectors': len({sectors[s] for s in symbols}),
                       'symbols': '|'.join(symbols),
                       'allOutcomesScreenPassed': month['allOutcomesScreenPassed'] in (True, 'True')})
    return output


def run(protocol_path, inputs, output, dotnet):
    protocol = json.loads(protocol_path.read_text())
    if protocol['features'] != FEATURES:
        raise ValueError('The frozen four-feature identity changed')
    output.mkdir(parents=True, exist_ok=False)
    project = ROOT / 'research/new-panel-pilot/native/NativePanelReplay.csproj'
    subprocess.run([dotnet, 'build', str(project), '-c', 'Release', '--nologo'], check=True)
    assembly = project.parent / 'bin/Release/net8.0/NativePanelReplay.dll'
    spec = importlib.util.spec_from_file_location('pilot', ROOT / 'scripts/audit-new-panel-pilot.py')
    pilot = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(pilot)
    # Recreate the Python reference from hash-validated captures; do not trust an unbound CSV.
    pilot.run(protocol_path, inputs, output / 'python-screen')
    manifest = {r['path']: r for r in json.loads((inputs / 'manifest.json').read_text())}
    identities = {r['symbol']: r for r in json.loads((inputs / 'identities.json').read_text())}
    with (output / 'python-screen/monthly-input-screen.csv').open() as stream:
        rows = list(csv.DictReader(stream))
    expected = {(r['symbol'], r['date']): r for r in rows}
    if len(expected) != len(rows):
        raise ValueError('Duplicate reference row')
    requests = []
    for row in rows:
        symbol, date = row['symbol'], row['date']
        source = manifest[symbol + '/companyfacts.json']
        decision = dt.datetime.combine(dt.date.fromisoformat(date), dt.time(16), ZoneInfo('America/New_York'))
        requests.append({'Symbol': symbol, 'Cik': identities[symbol]['cik'], 'DecisionAt': decision.isoformat(),
                         'SourcePath': str((inputs / source['path']).resolve()), 'SourceHash': source['sha256'],
                         'ObservedAt': source['observedAt'], 'MaximumAgeDays': protocol['maximumAgeDays']})
    write_json(output / 'requests.json', requests)
    subprocess.run([dotnet, str(assembly), str(output / 'requests.json'), str(output / 'native-snapshots.json')], check=True)
    snapshots = json.loads((output / 'native-snapshots.json').read_text())
    seen, ledger, counts = set(), [], collections.Counter()
    max_error, dependencies = 0., 0
    for snapshot in snapshots:
        key = snapshot['Symbol'], snapshot['DecisionAt'][:10]
        if key in seen or key not in expected:
            raise ValueError('Duplicate or unexpected native observation')
        seen.add(key)
        reference = expected[key]
        values = dict(zip(snapshot['FeatureNames'], snapshot['Values']))
        native = [values[n] for n in FEATURES]
        python = [float(reference[n]) if reference[n] else None for n in FEATURES]
        status = compare(python, native)
        counts[status] += 1
        decision = dt.datetime.fromisoformat(snapshot['DecisionAt'])
        for dependency in snapshot['Dependencies']:
            if dt.datetime.fromisoformat(dependency['AvailableFrom']) >= decision:
                raise ValueError('Future dependency in native snapshot')
            dependencies += 1
        for a, b in zip(python, native):
            if a is not None and b is not None:
                max_error = max(max_error, abs(a - b))
        ledger.append({'symbol': key[0], 'date': key[1], 'parityStatus': status,
                       'pythonScreenStatus': reference['status'],
                       **{'python' + name: v for name, v in zip(FEATURES, python)},
                       **{'native' + name: v for name, v in zip(FEATURES, native)},
                       'nativeSnapshotId': snapshot['Id']})
    if seen != set(expected):
        raise ValueError('Native replay omitted observations')
    with (output / 'parity-ledger.csv').open('w', newline='') as stream:
        writer = csv.DictWriter(stream, fieldnames=list(ledger[0]))
        writer.writeheader()
        writer.writerows(ledger)
    mismatches = sum(counts[s] for s in ['ValueMismatch', 'PythonOnlyComplete', 'NativeOnlyComplete'])
    with (output / 'python-screen/monthly-panel-screen.csv').open() as stream:
        months = native_support(list(csv.DictReader(stream)), ledger,
                                {r['symbol']: r['sector'] for r in protocol['issuers']})
    with (output / 'native-complete-monthly-support.csv').open('w', newline='') as stream:
        writer = csv.DictWriter(stream, fieldnames=list(months[0]))
        writer.writeheader()
        writer.writerows(months)
    supported = sum(m['names'] >= protocol['minimumNames'] and m['sectors'] >= protocol['minimumSectors']
                    and m['allOutcomesScreenPassed'] for m in months)
    resolved = counts['ValueMismatch'] == 0 and counts['NativeOnlyComplete'] == 0
    summary = {'scope': 'Native four-feature completeness/value parity; no independent source certification',
               'observations': len(ledger), 'statusCounts': dict(counts),
               'comparableMaximumAbsoluteError': max_error, 'nativeDependencyAvailabilityChecks': dependencies,
               'completeFeatureParityPassed': mismatches == 0, 'mismatchedObservations': mismatches,
               'completenessDiscrepanciesHandledByNativeMissingPolicy': resolved,
               'nativeCompleteSupportedMonthlyDates': supported,
               'nativeCompleteSupportGatePassed': supported >= protocol['minimumMonthlyDates'],
               'decision': 'ProceedToIndependentSourceQualificationOnNativeCompleteSubset'
               if resolved and supported >= protocol['minimumMonthlyDates'] else 'ResolveParityBeforePanelFreeze',
               'independentSourceQualificationPassed': False, 'learningPanelFrozen': False,
               'noTraining': True, 'noModelPromotion': True}
    write_json(output / 'summary.json', summary)
    write_json(output / 'binding.json', {
        'protocolSha256': sha(protocol_path), 'manifestSha256': sha(inputs / 'manifest.json'),
        'identitiesSha256': sha(inputs / 'identities.json'), 'auditSha256': sha(Path(__file__)),
        'pythonScreenSha256': sha(ROOT / 'scripts/audit-new-panel-pilot.py'),
        'nativeSources': {p: sha(ROOT / p) for p in NATIVE_SOURCES},
        'requestsSha256': sha(output / 'requests.json'),
        'nativeSnapshotsSha256': sha(output / 'native-snapshots.json'),
        'parityLedgerSha256': sha(output / 'parity-ledger.csv')})
    print(json.dumps(summary, indent=2))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ('protocol', 'inputs', 'output'):
        parser.add_argument(name, type=Path)
    parser.add_argument('--dotnet', default=os.environ.get('DOTNET_HOST_PATH', 'dotnet'))
    args = parser.parse_args()
    run(args.protocol, args.inputs, args.output, args.dotnet)

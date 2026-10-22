"""Freeze and run the native simple-logistic nested diagnostic study."""
import argparse
import copy
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
from pathlib import Path
import subprocess
import time


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--pilot', type=Path, required=True)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--runner', nargs='+', required=True)
    parser.add_argument('--workers', type=int, default=4)
    parser.add_argument('--ablation-only', action='store_true')
    parser.add_argument('--audit-only', action='store_true')
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=False)
    sources = {}
    requests = []
    for name in ['short.development', 'medium.three-class.exploratory', 'long.three-class.exploratory']:
        path = args.pilot / name / 'external.request.json'
        sources[name] = hashlib.sha256(path.read_bytes()).hexdigest()
        requests.append(json.loads(path.read_text()))
    options = {'CalibrationYears': 2, 'InnerFolds': 2, 'InnerMonths': 6, 'Iterations': [100, 300, 1000],
               'L2Values': [.001, .01, .1, 1], 'WindowYears': [2, 5, 0], 'Seeds': [1919, 2027, 42],
               'IncludeReservedPeriod': False}
    (args.output / 'options.json').write_text(json.dumps(options, indent=2))
    (args.output / 'source-hashes.json').write_text(json.dumps(sources, indent=2))
    jobs = []
    for original in requests[:2]:
        folds = list(original['Folds'])
        start = max(fold['TestEnd'] for fold in folds)
        if start < original['EvaluationCutoff']:
            folds.append({'Id': 'reserved-suffix', 'TestStart': start, 'TestEnd': original['EvaluationCutoff'],
                          'CalibrationStart': start.replace(start[:4], str(int(start[:4]) - 2), 1)})
        for fold in folds:
            configured = copy.deepcopy(original)
            configured['Algorithms'] = ['LogisticRegression']
            configured['ForecastAlgorithm'] = 'LogisticRegression'
            configured['Folds'] = [fold]
            jobs.append((configured['Horizons'][0]['Name'] + '-' + fold['Id'], configured))
    jobs.append(('Long-audit', requests[2]))
    (args.output / 'jobs.json').write_text(json.dumps({'Workers': args.workers, 'Jobs': [name for name, _ in jobs],
        'HistoryStatus': 'RetrospectiveDiagnostic; previously inspected tests; reserved suffix is also retrospective'}, indent=2))
    def run(job):
        name, configured = job
        path = args.output / (name + '.request.json')
        path.write_text(json.dumps(configured))
        started = time.perf_counter()
        with (args.output / (name + '.log')).open('w') as log:
            mode = '--simple-window-audit' if args.audit_only else ('--simple-ablation' if args.ablation_only else '--simple-study')
            subprocess.run(args.runner + [mode, str(path.resolve()),
                           str((args.output / 'options.json').resolve()), str((args.output / name).resolve())],
                           stdout=log, stderr=subprocess.STDOUT, check=True)
        print(name, round(time.perf_counter() - started, 2), 'seconds', flush=True)
    with ThreadPoolExecutor(max_workers=args.workers) as executor:
        list(executor.map(run, jobs))


if __name__ == '__main__':
    main()

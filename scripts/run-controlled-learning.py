"""Run a frozen, paired three-mode experiment from the qualified pilot artifact."""
import argparse
import copy
import hashlib
import json
from pathlib import Path
import subprocess
import time

MODES = ('Baseline', 'Fixed', 'AdaptivePi')
SEEDS = (1919, 2027, 42)
TEMPLATES = ('short.development', 'medium.three-class.exploratory', 'long.three-class.exploratory')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--pilot', type=Path, required=True)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--runner', nargs='+', required=True)
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=False)
    sources = {}
    requests = []
    for template in TEMPLATES:
        path = args.pilot / template / 'external.request.json'
        sources[template] = hashlib.sha256(path.read_bytes()).hexdigest()
        original = json.loads(path.read_text())
        for mode in MODES:
            for seed in SEEDS:
                request = copy.deepcopy(original)
                request['Algorithms'] = ['LogisticRegression']
                request['ForecastAlgorithm'] = 'LogisticRegression'
                for horizon in request['Horizons']:
                    horizon['Seed'] = seed
                    horizon['Training']['Stability'] = {'Mode': mode}
                    horizon['Selection'] = {'Enabled': True}
                name = f"{request['Horizons'][0]['Name']}-{mode}-{seed}"
                request_path = args.output / (name + '.request.json')
                request_path.write_text(json.dumps(request))
                requests.append((name, request_path))
    (args.output / 'experiment.json').write_text(json.dumps({
        'Modes': MODES, 'Seeds': SEEDS, 'SourceHashes': sources,
        'Selection': 'Calibration-only temporal selection; raw scores are primary.',
        'Tuning': 'No test-driven tuning; defaults frozen before execution.',
        'LongLimitation': 'Fixed training cutoff, expanding calibration; not expanding training.'}, indent=2))
    durations = {}
    for name, path in requests:
        started = time.perf_counter()
        with (args.output / (name + '.log')).open('w') as log:
            subprocess.run(args.runner + ['--trend-campaign', str(path.resolve()), str((args.output / name).resolve())],
                           stdout=log, stderr=subprocess.STDOUT, check=True)
        durations[name] = time.perf_counter() - started
        (args.output / 'durations.json').write_text(json.dumps(durations, indent=2))
        print(name, round(durations[name], 2), 'seconds', flush=True)


if __name__ == '__main__':
    main()

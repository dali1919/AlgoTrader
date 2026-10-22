"""Independent scoring of native SDCA experiments, with explicit paired cohorts."""
import argparse
from collections import defaultdict
import json
from pathlib import Path
from datetime import datetime
import numpy as np
from learning_metrics import scores, paired_interval


def summarize(rows):
    buckets, seeds = defaultdict(list), defaultdict(list)
    for row in rows:
        key = (row['Horizon'], row['Reserved'], row['Cohort'], row['Variant'])
        seeds[key + (row['Seed'],)].append(scores(row['Raw'], row['Class']))
        if row['Seed'] != 1919:
            continue
        for probability in ['Raw', 'Calibrated', 'Selected', 'Reference']:
            buckets[key + (probability,)].append(scores(row[probability], row['Class']))
    primary = []
    for key, values in sorted(buckets.items()):
        metrics = np.mean(values, axis=0)
        primary.append(dict(zip(['horizon', 'reserved', 'cohort', 'variant', 'probability'], key), rows=len(values),
                            logloss=float(metrics[0]), brier=float(metrics[1]), accuracy=float(metrics[2])))
    sensitivity = []
    for key, values in sorted(seeds.items()):
        metrics = np.mean(values, axis=0)
        sensitivity.append(dict(zip(['horizon', 'reserved', 'cohort', 'variant', 'seed'], key), rows=len(values),
                                logloss=float(metrics[0]), brier=float(metrics[1])))
    return primary, sensitivity


def compare_paired(rows):
    buckets = defaultdict(dict)
    for row in rows:
        if row['Seed'] != 1919 or row['Variant'] not in ['Tuned', 'FixedConverged']:
            continue
        group = (row['Horizon'], row['Reserved'], row['Cohort'])
        identity = (row['Fold'], row['AsOf'], row['Symbol'])
        if identity in buckets[group + (row['Variant'],)]:
            raise ValueError('Duplicate asset-date identity')
        buckets[group + (row['Variant'],)][identity] = row
    result = []
    for group in sorted({key[:3] for key in buckets}):
        tuned = buckets[group + ('Tuned',)]
        baseline = buckets[group + ('FixedConverged',)]
        if set(tuned) != set(baseline) or not tuned:
            raise ValueError('Paired variants require identical asset-dates')
        for probability in ['Raw', 'Selected']:
            dates = defaultdict(list)
            for identity, row in tuned.items():
                before = baseline[identity]
                if before['Class'] != row['Class'] or before['LabelEndAt'] != row['LabelEndAt']:
                    raise ValueError('Paired economic targets differ')
                difference = np.array(scores(row[probability], row['Class'])[:2]) - scores(before[probability], before['Class'])[:2]
                dates[identity[:2]].append(difference)
            sessions = next(iter(tuned.values()))['HorizonSessions']
            for column, metric in enumerate(['logloss', 'brier']):
                segments = defaultdict(list)
                for (fold, date), values in sorted(dates.items()):
                    segments[fold].append(float(np.mean(values, axis=0)[column]))
                values = [value for segment in segments.values() for value in segment]
                for block in [sessions, 2 * sessions]:
                    result.append(dict(zip(['horizon', 'reserved', 'cohort'], group), probability=probability,
                                       metric=metric, **paired_interval(values, block, list(segments.values()))))
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('root', type=Path)
    args = parser.parse_args()
    jobs = json.loads((args.root / 'jobs.json').read_text())['Jobs']
    if any(not (args.root / job / 'completion.json').exists() for job in jobs):
        raise ValueError('Every declared job must complete before analysis')
    rows, audits, decisions, convergence, searches = [], [], [], [], []
    for job in jobs:
        directory = args.root / job
        for line in (directory / 'observations.jsonl').read_text().splitlines():
            row = json.loads(line)
            if not (datetime.fromisoformat(row['TrainingKnowledgeThrough']) < datetime.fromisoformat(row['CalibrationKnowledgeThrough'])
                    < datetime.fromisoformat(row['AsOf']) < datetime.fromisoformat(row['LabelEndAt'])):
                raise ValueError('Model knowledge crosses a scored observation boundary')
            rows.append(row)
        audits += json.loads((directory / 'partition-audit.json').read_text())
        decisions += json.loads((directory / 'decisions.json').read_text())
        if (directory / 'convergence.json').exists():
            convergence += json.loads((directory / 'convergence.json').read_text())
        for path in directory.glob('*-search.json'):
            searches.append({'job': job, 'configurations': json.loads(path.read_text())})
    primary, sensitivity = summarize(rows)
    breakdown = []
    for axis, field in [('fold', 'Fold'), ('asset', 'Symbol'), ('class', 'Class')]:
        groups = defaultdict(list)
        for row in rows:
            if row['Seed'] != 1919:
                continue
            for probability in ['Raw', 'Selected']:
                groups[(row['Horizon'], row['Reserved'], row['Cohort'], row['Variant'], probability, str(row[field]))].append(scores(row[probability], row['Class']))
        for key, values in groups.items():
            mean = np.mean(values, axis=0)
            breakdown.append(dict(zip(['horizon', 'reserved', 'cohort', 'variant', 'probability', 'value'], key),
                                  axis=axis, rows=len(values), logloss=float(mean[0]), brier=float(mean[1])))
    result = {'primary': primary, 'seed_sensitivity': sensitivity, 'paired': compare_paired(rows),
              'breakdown': breakdown, 'audits': audits, 'decisions': decisions, 'convergence': convergence, 'searches': searches,
              'status': 'RetrospectiveDiagnosticNotProspectivelyValidated',
              'inference': 'Primary seed 1919 only; other seeds describe sensitivity. Circular date blocks within folds, at least four per fold/eight total; conditional exploratory intervals, no multiple-testing correction.'}
    (args.root / 'analysis.json').write_text(json.dumps(result, indent=2))
    for row in primary:
        if row['probability'] in ['Raw', 'Selected']:
            print(row)


if __name__ == '__main__':
    main()

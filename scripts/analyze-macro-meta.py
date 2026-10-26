"""Recompute date-weighted paired metrics and a horizon-length block bootstrap."""
import argparse
import collections
import json
import math
import random
from pathlib import Path


def metrics(rows, field):
    dates = collections.defaultdict(list)
    for row in rows:
        p = row[field]
        label = row['Class']
        dates[row['DecisionAt']].append((
            -math.log(max(1e-12, p[label])),
            sum((v - (i == label)) ** 2 for i, v in enumerate(p)),
            float(max(range(len(p)), key=p.__getitem__) == label)))
    averages = [tuple(sum(v[i] for v in date) / len(date) for i in range(3)) for date in dates.values()]
    return dict(Rows=len(rows), Dates=len(dates), **{
        name: sum(v[i] for v in averages) / len(averages)
        for i, name in enumerate(('LogLoss', 'Brier', 'Accuracy'))})


def analyze(study):
    rows = json.loads((study / 'observations.json').read_text())
    reference = {row['Cohort']: row for row in json.loads((study / 'summary.json').read_text())}
    results = []
    for cohort in sorted({row['Cohort'] for row in rows}):
        all_rows = [row for row in rows if row['Cohort'] == cohort]
        covered = [row for row in all_rows if row['TechnicalFundamentalMacro'] is not None]
        fields = dict(Technical='Technical', Fundamental='Fundamental', Macro='Macro',
                      TwoExperts='TechnicalFundamental', ThreeExperts='TechnicalFundamentalMacro')
        values = {name: metrics(covered, field) for name, field in fields.items()}
        for name, value in values.items():
            for metric in ('LogLoss', 'Brier', 'Accuracy'):
                if abs(value[metric] - reference[cohort][name][metric]) > 1e-12:
                    raise AssertionError(f'Native metric mismatch: {cohort}/{name}/{metric}')
        gain = lambda base, metric: 100 * (values[base][metric] - values['ThreeExperts'][metric]) / values[base][metric]
        fold_dates = collections.defaultdict(lambda: collections.defaultdict(list))
        for row in covered:
            fold_dates[row['Fold']][row['DecisionAt']].append(
                math.log(max(1e-12, row['TechnicalFundamentalMacro'][row['Class']]))
                - math.log(max(1e-12, row['TechnicalFundamental'][row['Class']])))
        blocks = [[sum(items) / len(items) for _, items in sorted(dates.items())]
                  for _, dates in sorted(fold_dates.items())]
        rng = random.Random(1919)
        bootstrap = []
        for _ in range(2000):
            sample = []
            for fold in blocks:
                selected = []
                while len(selected) < len(fold):
                    start = rng.randrange(len(fold))
                    selected.extend(fold[(start + i) % len(fold)] for i in range(63))
                sample.extend(selected[:len(fold)])
            bootstrap.append(sum(sample) / len(sample))
        bootstrap.sort()
        unavailable = [row['DecisionAt'] for row in all_rows if row['UnavailableReason'] is not None]
        results.append(dict(Cohort=cohort, TotalRows=len(all_rows), CoveredRows=len(covered),
                            Coverage=len(covered) / len(all_rows), Metrics=values,
                            LogLossGainVsTechnicalPercent=gain('Technical', 'LogLoss'),
                            LogLossGainVsTwoExpertsPercent=gain('TwoExperts', 'LogLoss'),
                            BrierGainVsTwoExpertsPercent=gain('TwoExperts', 'Brier'),
                            MeanNllImprovementVsTwoExperts95PercentBlockInterval=[bootstrap[49], bootstrap[1949]],
                            Bootstrap=dict(Iterations=2000, BlockSessions=63, Seed=1919, Resampling='CircularWithinFold;DateAveragedAssets'),
                            UnavailableFirst=min(unavailable) if unavailable else None,
                            UnavailableLast=max(unavailable) if unavailable else None,
                            PerFold={fold: {name: metrics([row for row in covered if row['Fold'] == fold], field)
                                            for name, field in fields.items()} for fold in sorted(fold_dates)},
                            PredictiveValidation='NotEstablished', PortfolioProfitability='NotEvaluated'))
    return results


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('study', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    with args.output.open('x') as handle:
        json.dump(analyze(args.study), handle, indent=2)

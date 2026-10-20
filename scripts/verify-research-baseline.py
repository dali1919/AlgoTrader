"""Independent offline label, feature, normalizer, prediction and score replay."""
import argparse
from datetime import datetime
from decimal import Decimal, localcontext
import gzip
import hashlib
import json
import math
from pathlib import Path
from statistics import median


def require(condition, message):
    if not condition:
        raise ValueError(message)


def close(actual, expected, message):
    require(math.isfinite(actual) and math.isclose(actual, expected, rel_tol=1e-9, abs_tol=1e-10), message)


def verify_metrics(rows, metrics):
    require(len(rows) > 0 and metrics['Count'] == len(rows), 'Prediction count differs')
    losses = [sum((row[field] - int(row['Outcome'])) ** 2 for row in rows) / len(rows)
              for field in ['Probability', 'GlobalBaseline', 'AssetBaseline']]
    for key, value in zip(['Brier', 'GlobalBaselineBrier', 'AssetBaselineBrier'], losses):
        close(metrics[key], value, key + ' differs')
    require(metrics['Positives'] == sum(row['Outcome'] for row in rows), 'Positive count differs')
    close(metrics['Prevalence'], sum(row['Outcome'] for row in rows) / len(rows), 'Prevalence differs')


def verify(root, output):
    receipt = json.loads((output / 'source.json').read_text())
    require(len(receipt['Files']) > 0, 'Missing pre-execution source inventory')
    for name, digest in receipt['Files'].items():
        path = (root / name).resolve()
        require(path.is_relative_to(root.resolve()) and path.is_file(), 'Invalid source inventory path')
        require(hashlib.sha256(path.read_bytes()).hexdigest().upper() == digest, 'Executed source changed: ' + name)
    folder = root / 'docs/certification/evidence/lot2/scoped-reference-deployment/corpus'
    manifest = json.loads((folder / 'manifest.json').read_text())
    compressed = (folder / 'retained-corpus.json.gz').read_bytes()
    require(hashlib.sha256(compressed).hexdigest() == manifest['CompressedSha256'], 'Corpus compressed hash differs')
    decoded = gzip.decompress(compressed)
    require(hashlib.sha256(decoded).hexdigest() == manifest['UncompressedSha256'], 'Corpus decoded hash differs')
    corpus = json.loads(decoded)
    plan = json.loads((output / 'protocol.json').read_text())
    protocol = plan['protocol']
    report = json.loads((output / 'report.json').read_text())
    require(report['Protocol'] == protocol and report['TemporalMode'] == 'HistoricalReconstruction'
            and report['PredictiveValidation'] == 'NotEstablished', 'Research scope differs')
    require(plan['compressedHash'] == manifest['CompressedSha256']
            and plan['decodedHash'] == manifest['UncompressedSha256'], 'Plan source binding differs')
    horizon, lookback = protocol['HorizonSessions'], protocol['LookbackSessions']
    datasets, observations, labels, sessions = {}, {}, {}, {}
    raw = [row['Input'] for row in corpus['MarketRows'] if row['Input']['Provider'] == 'TwelveData']
    verified = 0
    for instrument in corpus['Configuration']['Instruments']:
        symbol, identity = instrument['Symbol'], instrument['InstrumentId']
        dataset = json.loads((output / (symbol + '.dataset.json')).read_text())
        datasets[symbol] = dataset
        prices = sorted([row for row in raw if row['SourceInstrumentId'] == identity], key=lambda row: row['TimestampUtc'])
        actions = {row['ExSession']: row for row in corpus['Actions'] if row['InstrumentId'] == identity}
        wealth = []
        units = Decimal(1)
        with localcontext() as context:
            context.prec = 50
            initial = Decimal(str(prices[0]['Close']))
            for index, price in enumerate(prices):
                value = Decimal(str(price['Close']))
                if index and price['TimestampUtc'][:10] in actions:
                    action = actions[price['TimestampUtc'][:10]]
                    units *= Decimal(action['SplitRatio']) + Decimal(action['CashPerOldShare']) / value
                wealth.append(float(units * value / initial * 100))
        dates = [row['TimestampUtc'] for row in prices]
        sessions[symbol] = dates
        require(len(dataset['Observations']) == len(prices) - lookback, 'Feature inventory differs')
        require(len(dataset['Labels']) == len(prices) - lookback - horizon, 'Label inventory differs')
        for index in range(lookback, len(prices)):
            key = (symbol, dates[index])
            row = dataset['Observations'][index - lookback]
            require(row['AsOf'] == dates[index] and row['AvailableAt'] == dates[index]
                    and row['EventId'] == symbol, 'Feature identity/time differs')
            returns = [math.log(wealth[j] / wealth[j - 1]) for j in range(index - lookback + 1, index + 1)]
            average = sum(returns) / len(returns)
            expected = [returns[-1], sum(returns[-5:]),
                        math.sqrt(sum((value - average) ** 2 for value in returns) / len(returns)),
                        wealth[index] / max(wealth[index - lookback:index + 1]) - 1]
            for actual, value in zip(row['Values'], expected):
                close(actual, value, 'Feature value differs')
            observations[key] = row
            if index + horizon >= len(prices):
                continue
            center = median(returns)
            scale = max(1.4826 * median(abs(value - center) for value in returns), 0.0001)
            occurred = any((math.log(wealth[j] / wealth[j - 1]) - center) / scale <= -protocol['ShockThreshold']
                           for j in range(index + 1, index + horizon + 1))
            label = dataset['Labels'][index - lookback]
            require(label['Occurred'] == occurred and label['AsOf'] == dates[index]
                    and label['OutcomeKnownAt'] == dates[index + horizon]
                    and label['AvailableAt'] == dates[index + horizon], 'Five-session label differs')
            close(label['ForwardReturn'], math.log(wealth[index + horizon] / wealth[index]), 'Forward return differs')
            labels[key] = label
            verified += 1
    require(sorted(report['DatasetIds']) == sorted(row['Id'] for row in datasets.values()), 'Dataset IDs differ')
    folds = {row['Id']: row for row in plan['Folds']}
    models = {row['Id']: row for row in report['Models']}
    require(len(models) == len(report['Models']), 'Duplicate model identity')
    skipped = {row.split(':', 1)[0] for row in report['SkippedFolds']}
    require({row['FoldId'] for row in models.values()} | skipped == set(folds), 'Missing planned folds')
    expected_predictions = set()
    for model in models.values():
        fold = folds[model['FoldId']]
        start, end = fold['TestStart'], fold['TestEnd']
        training = []
        for symbol, dataset in datasets.items():
            before = [date for date in sessions[symbol] if date < start]
            boundary = before[-protocol['EmbargoSessions']] if protocol['EmbargoSessions'] else start
            for row in dataset['Observations']:
                key = (symbol, row['AsOf'])
                label = labels.get(key)
                if label and row['AsOf'] < boundary and label['OutcomeKnownAt'] < start and label['AvailableAt'] < start:
                    training.append((symbol, row, label))
                if label and start <= row['AsOf'] < end and label['AvailableAt'] <= plan['EvaluationCutoff']:
                    expected_predictions.add((symbol, row['AsOf'], model['Id']))
        require(model['TrainingRows'] == len(training) and model['TrainingCutoff'] < start, 'Training fold differs')
        positives = sum(row[2]['Occurred'] for row in training)
        require(model['PositiveRows'] == positives, 'Training prevalence count differs')
        close(model['GlobalPrevalence'], positives / len(training), 'Training prevalence differs')
        for symbol in datasets:
            subset = [row for row in training if row[0] == symbol]
            if subset:
                prevalence = sum(row[2]['Occurred'] for row in subset) / len(subset) if len(subset) >= 50 else positives / len(training)
                close(model['AssetPrevalence'][symbol], prevalence, 'Train-only asset baseline differs')
        for j in range(4):
            mean = sum(row[1]['Values'][j] for row in training) / len(training)
            scale = math.sqrt(sum((row[1]['Values'][j] - mean) ** 2 for row in training) / len(training))
            close(model['FeatureMeans'][j], mean, 'Train-only normalizer mean differs')
            close(model['FeatureScales'][j], scale if scale >= 1e-10 else 1, 'Train-only normalizer scale differs')
    actual_predictions = set()
    for row in report['Predictions']:
        key = (row['Symbol'], row['AsOf'])
        model = models[row['ModelId']]
        identity = (*key, row['ModelId'])
        require(identity not in actual_predictions, 'Duplicate evaluated prediction')
        actual_predictions.add(identity)
        require(row['Outcome'] == labels[key]['Occurred'], 'Prediction outcome differs')
        z = model['Coefficients'][0] + sum(model['Coefficients'][j + 1]
            * (observations[key]['Values'][j] - model['FeatureMeans'][j]) / model['FeatureScales'][j] for j in range(4))
        expected = 1 / (1 + math.exp(-z)) if z >= 0 else math.exp(z) / (1 + math.exp(z))
        close(row['Probability'], expected, 'Prediction does not replay fitted model')
        close(row['GlobalBaseline'], model['GlobalPrevalence'], 'Global baseline differs')
        close(row['AssetBaseline'], model['AssetPrevalence'].get(row['Symbol'], model['GlobalPrevalence']), 'Asset baseline differs')
    require(actual_predictions == expected_predictions, 'Missing or extra evaluated predictions')
    verify_metrics(report['Predictions'], report['Metrics'])
    return {'Decision': 'IndependentBaselineReplayPassed', 'LabelsVerified': verified,
            'ModelsVerified': len(models), 'PredictionsVerified': len(actual_predictions),
            'ReportSha256': hashlib.sha256((output / 'report.json').read_bytes()).hexdigest(),
            'SourceReceiptSha256': hashlib.sha256((output / 'source.json').read_bytes()).hexdigest(),
            'PredictiveValidation': 'NotEstablished'}


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--root', type=Path, default=Path('.'))
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    result = verify(args.root, args.output)
    (args.output / 'independent-replay.json').write_text(json.dumps(result, indent=2) + '\n')
    print(json.dumps(result))

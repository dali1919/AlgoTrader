"""Independent diagnostics of a retained static-forward campaign; never a certificate.

The sign of the existing expected return is evaluated as a decision, not a
calibrated binary probability. A separately named binary diagnostic challenger
refits sign counts on strictly mature past rows. Three-class tail probabilities
are never renormalized and misrepresented as unconditional P(return > 0).
"""
import argparse
import collections
from datetime import datetime, timezone
from functools import lru_cache
import hashlib
import json
from pathlib import Path

import numpy as np

PROTOCOL = {
    'Id': 'static-forward-independent-audit-v1',
    'EvaluationType': 'RetrospectiveDevelopmentAlreadyInspected',
    'HorizonSessions': 5,
    'BinaryTarget': 'ForwardLogReturn > 0; exact zeros excluded and counted',
    'PrimaryDiagnostic': 'ExistingExpectedReturnSign accuracy versus past asset-frequency decision',
    'BinaryChallenger': 'SeparateDiagnosticOnly; original ternary-selected feature, sign counts, same shrinkage',
    'CalibrationBins': 10,
    'ConfidenceThresholds': [.5, .55, .6, .65, .7],
    'BlockSessions': [10, 20, 60],
    'BootstrapReplicates': 2000,
    'Seed': 1919,
    'Acceptance': 'Independent holdout required; paired improvement CI above zero; asset/year robustness; net execution evidence separate',
    'TradingValidation': 'NotRun: requires next-open execution prices and a separately frozen portfolio/cost specification',
}


def predictive_status(_improvement):
    # An inspected development sample cannot issue predictive certification.
    return 'NotEstablished'


@lru_cache(maxsize=None)
def instant(value):
    parsed = datetime.fromisoformat(value)
    # Date-only synthetic tests use UTC; production inputs carry an explicit offset.
    return parsed.replace(tzinfo=timezone.utc) if parsed.tzinfo is None else parsed.astimezone(timezone.utc)


def binary_target(value):
    if value is None or value == 0:
        return None
    if not np.isfinite(value):
        raise ValueError('Non-finite forward return')
    return int(value > 0)


def binary_metrics(labels, predictions=None, probabilities=None):
    labels = np.asarray(labels, dtype=int)
    if probabilities is not None:
        probabilities = np.asarray(probabilities, dtype=float)
        if len(probabilities) != len(labels) or not np.isfinite(probabilities).all() or np.any((probabilities < 0) | (probabilities > 1)):
            raise ValueError('Invalid binary probabilities')
        predictions = (probabilities >= .5).astype(int)
    predictions = np.asarray(predictions, dtype=int)
    if len(labels) != len(predictions) or np.any((labels < 0) | (labels > 1)) or np.any((predictions < 0) | (predictions > 1)):
        raise ValueError('Invalid binary labels or predictions')
    matrix = np.zeros((2, 2), dtype=int)
    np.add.at(matrix, (labels, predictions), 1)
    counts = matrix.sum(axis=1)
    recall = [float(matrix[i, i] / counts[i]) if counts[i] else None for i in range(2)]
    result = dict(Count=len(labels), Accuracy=float(np.mean(labels == predictions)) if len(labels) else None,
                  BalancedAccuracy=float(np.mean(recall)) if all(x is not None for x in recall) else None,
                  Recall=recall, ConfusionMatrix=matrix.tolist(), PredictedCounts=matrix.sum(axis=0).tolist(),
                  OutcomeCounts=counts.tolist())
    if probabilities is not None:
        clipped = np.clip(probabilities, 1e-15, 1 - 1e-15)
        result.update(Brier=float(np.mean((probabilities - labels) ** 2)) if len(labels) else None,
                      LogLoss=float(np.mean(-labels * np.log(clipped) - (1 - labels) * np.log(1 - clipped))) if len(labels) else None)
    return result


def calibration(labels, probabilities):
    labels, probabilities = np.asarray(labels), np.asarray(probabilities)
    rows = []
    for index in range(10):
        mask = (probabilities >= index / 10) & (probabilities < (index + 1) / 10 if index < 9 else probabilities <= 1)
        rows.append(dict(Bin=index, Count=int(mask.sum()),
                         MeanProbability=float(probabilities[mask].mean()) if mask.any() else None,
                         ObservedFrequency=float(labels[mask].mean()) if mask.any() else None))
    return rows


def feature_key(row, feature):
    if feature == 'AssetFrequency':
        return None
    value = row.get({'Momentum': 'MomentumScore', 'MomentumChange': 'MomentumChangeScore',
                     'StateScore': 'StateScore', 'StateScoreAndRegime': 'StateScore'}[feature])
    if value is None or not row.get('CoreFactorsAvailable', False):
        return None
    if not np.isfinite(value) or value < -1 or value > 1:
        raise ValueError('Invalid feature')
    bucket = 0 if value < -.6 else 1 if value < -.2 else 2 if value <= .2 else 3 if value <= .6 else 4
    return f'{bucket}:{row["Regime"]}' if feature == 'StateScoreAndRegime' else str(bucket)


def fit_binary(observations, fold, feature, options):
    assets, cells = {}, {}
    count, positives = 0, 0
    for row in observations:
        limit = fold['KnowledgeLimits'].get(row['AssetId'])
        if limit is None or instant(limit) >= instant(fold['TrainingAsOf']):
            raise ValueError('Missing or future knowledge limit')
        known = row['OutcomeKnownAt']
        if known is not None and instant(known) <= instant(row['AsOf']):
            raise ValueError('Outcome must mature after its decision')
        if known is None or instant(known) >= instant(limit) or instant(row['AsOf']) >= instant(limit):
            continue
        target = binary_target(row['ForwardLogReturn'])
        if target is None:
            continue
        count += 1
        positives += target
        asset = row['AssetId']
        stats = assets.setdefault(asset, [0, 0])
        stats[0] += 1
        stats[1] += target
        bucket = feature_key(row, feature)
        if bucket is not None:
            stats = cells.setdefault(asset + '/' + bucket, [0, 0])
            stats[0] += 1
            stats[1] += target
    if not count:
        raise ValueError('No mature binary training rows')
    return dict(Feature=feature, TrainingAsOf=fold['TrainingAsOf'], KnowledgeLimits=fold['KnowledgeLimits'],
                TrainingCount=count, GlobalPositiveRate=positives / count, Assets=assets, Cells=cells,
                AssetPriorStrength=options['AssetPriorStrength'], BinPriorStrength=options['BinPriorStrength'])


def project_binary(model, row):
    asset_count, asset_positive = model['Assets'].get(row['AssetId'], [0, 0])
    strength = model['AssetPriorStrength']
    prior = (asset_positive + strength * model['GlobalPositiveRate']) / (asset_count + strength) if asset_count + strength else model['GlobalPositiveRate']
    bucket = feature_key(row, model['Feature'])
    count, positives = model['Cells'].get(row['AssetId'] + '/' + str(bucket), [0, 0])
    strength = model['BinPriorStrength']
    probability = (positives + strength * prior) / (count + strength) if count + strength else prior
    return probability, count


def block_interval(dates, differences, block=20, iterations=2000):
    unique = sorted(set(dates))
    if not unique:
        return dict(MeanDifference=None, Difference95=None, BlockSessions=block)
    indices = {day: index for index, day in enumerate(unique)}
    totals = np.zeros((len(unique), 2))
    for day, value in zip(dates, differences, strict=True):
        totals[indices[day]] += (value, 1)
    rng = np.random.default_rng(PROTOCOL['Seed'])
    samples = []
    for _ in range(iterations):
        starts = rng.integers(0, len(unique), size=int(np.ceil(len(unique) / block)))
        chosen = ((starts[:, None] + np.arange(block)) % len(unique)).ravel()[:len(unique)]
        total, count = totals[chosen].sum(axis=0)
        samples.append(total / count)
    return dict(MeanDifference=float(np.mean(differences)), Difference95=np.quantile(samples, [.025, .975]).tolist(),
                BlockSessions=block, Replicates=iterations, Seed=PROTOCOL['Seed'],
                Method='Paired circular session blocks, all assets grouped; exploratory, no multiple-testing correction')


def selective_metrics(labels, probabilities, eligible, threshold, comparator=None):
    labels, probabilities, eligible = np.asarray(labels), np.asarray(probabilities), np.asarray(eligible)
    mask = (np.maximum(probabilities, 1 - probabilities) >= threshold) & eligible
    result = dict(Threshold=threshold, Coverage=float(mask.mean()) if len(mask) else 0,
                  Metrics=binary_metrics(labels[mask], probabilities=probabilities[mask]),
                  AlwaysUpSameSubset=binary_metrics(labels[mask], np.ones(int(mask.sum()), dtype=int)))
    if comparator is not None:
        result['PastAssetFrequencySameSubset'] = binary_metrics(labels[mask], probabilities=np.asarray(comparator)[mask])
    return result


def sha256(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def require(condition, message):
    if not condition:
        raise ValueError(message)


def load_campaign(root):
    request = json.loads((root / 'data/campaign-request.json').read_text())
    predictions = [json.loads(line) for line in (root / 'output/predictions.jsonl').read_text().splitlines()]
    selection = json.loads((root / 'output/selection.json').read_text())
    observations = {(r['AssetId'], r['AsOf']): r for r in request['Observations']}
    require(len(observations) == len(request['Observations']), 'Duplicate observation')
    expected = {}
    folds = {f['Id']: f for f in request['Folds']}
    selected = {s['Fold']: s for s in selection}
    for fold in request['Folds']:
        for key in fold['EvaluationKeys']:
            pair = key['AssetId'], key['AsOf']
            require(pair not in expected, 'Duplicate evaluation key')
            if observations[pair]['ForwardLogReturn'] is not None:
                expected[pair] = fold['Id']
    calendars = {asset: {day: index for index, day in enumerate(days)} for asset, days in request['Sessions'].items()}
    seen = set()
    model_ids = {}
    for row in predictions:
        pair = row['Symbol'], row['AsOf']
        require(pair in expected and pair not in seen, 'Unexpected or duplicate prediction')
        seen.add(pair)
        source = observations[pair]
        for name in ['Outcome', 'OutcomeKnownAt', 'ForwardLogReturn', 'LogHalfWidth']:
            require(row[name] == source[name], 'Changed target: ' + name)
        require(row['Projection']['ProtocolFingerprint'] == request['Options']['ProtocolFingerprint'], 'Target fingerprint mismatch')
        require(row['Projection']['HorizonSessions'] == 5, 'Incorrect horizon')
        require(calendars[pair[0]][row['OutcomeKnownAt']] - calendars[pair[0]][pair[1]] == 5, 'Incorrect outcome maturity')
        require(source['AsOf'] < source['OutcomeKnownAt'], 'Future outcome required')
        width, forward = row['LogHalfWidth'], row['ForwardLogReturn']
        require(np.isfinite(width) and width > 0 and np.isfinite(forward), 'Invalid target values')
        require(row['Outcome'] == (0 if forward < -width else 2 if forward > width else 1), 'Invalid ternary label')
        probabilities = np.array(row['Projection']['Probabilities'])
        require(probabilities.shape == (3,) and np.isfinite(probabilities).all() and probabilities.min() >= 0 and probabilities.max() <= 1 and abs(probabilities.sum() - 1) < 1e-10, 'Invalid probability vector')
        fold = folds[expected[pair]]
        require(row['SelectedFeature'] == selected[fold['Id']]['SelectedFeature'], 'Selection mismatch')
        require(fold['TrainingAsOf'] < row['AsOf'] and max(fold['KnowledgeLimits'].values()) < fold['TrainingAsOf'], 'Noncausal fold')
        model_key = fold['Id'], row['SelectedFeature']
        if model_key not in model_ids:
            model_ids[model_key] = json.loads((root / 'output' / (fold['Id'] + '.' + row['SelectedFeature'] + '.model.json')).read_text())['Id']
        require(model_ids[model_key] == row['Projection']['ModelId'], 'Model identity mismatch')
        row['FoldId'] = fold['Id']
    require(seen == set(expected), 'Missing evaluation predictions')
    return request, predictions, observations, selected


def run(root, output):
    if output.exists():
        raise ValueError('New output directory required')
    output.mkdir(parents=True)
    # Persist the declared diagnostic policy before reading outcomes or fitting.
    (output / 'protocol.json').write_text(json.dumps(PROTOCOL, indent=2) + '\n')
    request, rows, observations, selected = load_campaign(root)
    fits = {}
    for fold in request['Folds']:
        if fold['Id'] not in {r['FoldId'] for r in rows}:
            continue
        feature = selected[fold['Id']]['SelectedFeature']
        fits[fold['Id']] = fit_binary(request['Observations'], fold, feature, request['Options'])
    records = []
    for row in rows:
        source = observations[row['Symbol'], row['AsOf']]
        target = binary_target(row['ForwardLogReturn'])
        if target is None:
            continue
        model = fits[row['FoldId']]
        probability, support = project_binary(model, source)
        prior_model = dict(model, Feature='AssetFrequency')
        prior, _ = project_binary(prior_model, source)
        asset_support = model['Assets'].get(row['Symbol'], [0, 0])[0]
        options = request['Options']
        eligible = (model['TrainingCount'] >= options['MinimumGlobalSupport'] and asset_support >= options['MinimumAssetSupport']
                    and (model['Feature'] == 'AssetFrequency' or support >= options['MinimumCellSupport'])
                    and source['CoreFactorsAvailable'])
        records.append(dict(Symbol=row['Symbol'], AsOf=row['AsOf'], FoldId=row['FoldId'], Target=target,
                            ExistingMeanSign=int(row['Projection']['ExpectedLogReturn'] > 0),
                            ExistingBiasSign=int(row['Projection']['ForwardBias'] > 0),
                            ExistingEligible=row['Projection']['ProjectedClass'] is not None,
                            StaticSign=int(source['StateScore'] > 0), MomentumSign=int(source['MomentumScore'] > 0),
                            DiagnosticBinaryProbability=probability, PastAssetFrequency=prior,
                            DiagnosticEligible=eligible, CellSupport=support))
    y = np.array([r['Target'] for r in records])
    p = np.array([r['DiagnosticBinaryProbability'] for r in records])
    prior = np.array([r['PastAssetFrequency'] for r in records])
    dates = [r['AsOf'] for r in records]
    mean_sign = np.array([r['ExistingMeanSign'] for r in records])
    prior_class = (prior >= .5).astype(int)

    def evaluate(mask):
        return dict(ExistingMeanSign=binary_metrics(y[mask], mean_sign[mask]),
                    DiagnosticBinaryChallenger=binary_metrics(y[mask], probabilities=p[mask]),
                    PastAssetFrequency=binary_metrics(y[mask], probabilities=prior[mask]))

    accuracy_difference = (mean_sign == y).astype(float) - (prior_class == y).astype(float)
    brier_improvement = (prior - y) ** 2 - (p - y) ** 2
    labels3 = np.array([r['Outcome'] for r in rows])
    probabilities3 = np.array([r['Projection']['Probabilities'] for r in rows])
    modal = probabilities3.argmax(axis=1)
    neutral = modal == 1
    matrix = np.zeros((3, 3), dtype=int)
    np.add.at(matrix, (labels3, modal), 1)
    report = dict(
        Status=predictive_status(False), EvaluationType=PROTOCOL['EvaluationType'],
        PairingAndMaturityVerified=True, TernaryCount=len(rows), BinaryCount=len(records),
        ExactZeroReturnsExcluded=len(rows) - len(records),
        Binary=dict(**evaluate(np.ones(len(records), dtype=bool)), AlwaysUp=binary_metrics(y, np.ones(len(y), dtype=int)),
                    ExistingBiasSign=binary_metrics(y, [r['ExistingBiasSign'] for r in records]),
                    StaticSign=binary_metrics(y, [r['StaticSign'] for r in records]),
                    MomentumSign=binary_metrics(y, [r['MomentumSign'] for r in records])),
        PrimaryExistingMeanAccuracyImprovement=[block_interval(dates, accuracy_difference, block) for block in PROTOCOL['BlockSessions']],
        DiagnosticBinaryBrierImprovement=[block_interval(dates, brier_improvement, block) for block in PROTOCOL['BlockSessions']],
        ByAsset={asset: evaluate(np.array([r['Symbol'] == asset for r in records])) for asset in sorted({r['Symbol'] for r in records})},
        ByYear={year: evaluate(np.array([r['AsOf'][:4] == year for r in records])) for year in sorted({r['AsOf'][:4] for r in records})},
        ExistingEligible=evaluate(np.array([r['ExistingEligible'] for r in records])),
        DiagnosticSelective=[selective_metrics(y, p, [r['DiagnosticEligible'] for r in records], threshold, prior) for threshold in PROTOCOL['ConfidenceThresholds']],
        BinaryCalibration=dict(DiagnosticChallenger=calibration(y, p), PastAssetFrequency=calibration(y, prior)),
        Ternary=dict(ConfusionMatrix=matrix.tolist(), PredictedCounts=matrix.sum(axis=0).tolist(),
                     OutcomeCounts=matrix.sum(axis=1).tolist(), Accuracy=float(np.mean(labels3 == modal)),
                     AlwaysNeutralAccuracy=float(np.mean(labels3 == 1)),
                     BalancedAccuracy=float(np.mean(matrix.diagonal() / matrix.sum(axis=1))),
                     NeutralPredictionOutcomes=collections.Counter(str(x) for x in labels3[neutral]),
                     StableBandWidthPercentiles=np.quantile([np.expm1(r['LogHalfWidth']) for r in rows], [.1, .5, .9]).tolist(),
                     Calibration={str(cls): calibration(labels3 == cls, probabilities3[:, cls]) for cls in range(3)}),
        TradingValidation=PROTOCOL['TradingValidation'],
        Limitations=['Already inspected current-vintage historical reconstruction',
                     'Binary challenger is a separate diagnostic fit, not an existing production output',
                     'Selected families came from ternary past validation, not binary optimization',
                     'Exact-zero returns excluded; no claim about paths within the five sessions',
                     'Overlapping horizons and correlated instruments reduce effective sample size',
                     'No threshold chosen from this diagnostic; all confidence slices remain exploratory'],
        InputHashes={str(path.relative_to(root)): sha256(path) for path in sorted(root.rglob('*')) if path.is_file() and path.suffix in {'.json', '.jsonl'}},
        ScriptSha256=sha256(Path(__file__)),
    )
    for name, payload in [('report.json', report), ('binary-models.json', fits)]:
        (output / name).write_text(json.dumps(payload, indent=2, allow_nan=False) + '\n')
    (output / 'binary-predictions.jsonl').write_text(''.join(json.dumps(row, allow_nan=False) + '\n' for row in records))
    print(json.dumps({key: report[key] for key in ['Status', 'BinaryCount', 'Binary', 'PrimaryExistingMeanAccuracyImprovement', 'DiagnosticBinaryBrierImprovement', 'DiagnosticSelective']}, indent=2))
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--campaign', type=Path, required=True, help='Extracted retained dossier with data/ and output/')
    parser.add_argument('--output', type=Path, required=True, help='New audit directory')
    args = parser.parse_args()
    run(args.campaign.resolve(), args.output.resolve())


if __name__ == '__main__':
    main()

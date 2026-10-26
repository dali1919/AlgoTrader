"""Score the frozen external sample and verify unchanged original control outputs."""
import argparse
import bisect
import importlib.util
import json
from pathlib import Path
spec = importlib.util.spec_from_file_location('paired', Path(__file__).with_name('analyze-fundamental-study.py'))
paired = importlib.util.module_from_spec(spec)
spec.loader.exec_module(paired)


def price_label(bars, decision, horizon, cost, boundaries):
    index = next(index for index, bar in enumerate(bars) if bar['AvailableAt'] == decision)
    if index + horizon >= len(bars):
        raise ValueError('Unmatured operational label')
    value = bars[index + horizon]['Close'] / bars[index + 1]['Open'] * (1 - cost / 10000) - 1
    return bisect.bisect_left(boundaries, value)


def compare(original, current):
    key = lambda row: (row['Symbol'], row['DecisionAt'], row['TargetId'])
    before, after = {key(row): row for row in original}, {key(row): row for row in current}
    if len(before) != len(original) or len(after) != len(current) or before.keys() != after.keys():
        raise ValueError('Control row identities changed')
    maximum = 0.0
    for identity, old in before.items():
        new = after[identity]
        if old['Class'] != new['Class'] or old['Mode'] != new['Mode']:
            raise ValueError('Control labels or serving modes changed')
        for field in ('Technical', 'Fundamental', 'Grid', 'Learned'):
            maximum = max(maximum, max(abs(a - b) for a, b in zip(old[field], new[field], strict=True)))
    if maximum > 1e-12:
        raise ValueError(f'Control probabilities changed: {maximum}')
    return {'rows': len(before), 'maximumProbabilityError': maximum}


def summarize(rows):
    if not rows:
        return {'rows': 0, 'learnedRows': 0, 'status': 'NoFundamentalCoverage;TechnicalFallbackArchivedSeparately'}
    metrics = {name: paired.metrics(rows, name) for name in ('Technical', 'Fundamental', 'Grid', 'Learned')}
    return {'rows': len(rows), 'learnedRows': sum(row['Mode'] == 'LearnedFusion' for row in rows), 'metrics': metrics,
            'logLossGain': 1 - metrics['Learned']['LogLoss'] / metrics['Technical']['LogLoss'],
            'brierGain': 1 - metrics['Learned']['Brier'] / metrics['Technical']['Brier']}


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    for name in ('universe', 'external', 'regression', 'original', 'output'):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    universe = json.loads(args.universe.read_text())
    rows = json.loads((args.external / 'learned-fusion/observations.json').read_text())
    regression = json.loads((args.regression / 'learned-fusion/observations.json').read_text())
    original = json.loads((args.original / 'observations.json').read_text())
    external = [row for row in rows if row['Cohort'] == 'ExternalAsset']
    controls = [row for row in rows if row['Cohort'] == 'Development']
    result = {'External': summarize(external), 'ByAsset': {}, 'BySector': {}, 'ByFold': {},
              'RegressionVsOriginal': compare(original, regression),
              'ExpandedControlVsRegression': compare([row for row in regression if row['Horizon'] == 'Medium'], controls),
              'Validation': 'RetrospectiveExternalConvenienceSample;NotPortfolioProfitabilityOrProspectiveEvidence'}
    request = json.loads((args.external / 'plan.json').read_text())['Request']
    protocol = request['Horizons'][0]
    series = {item['Symbol']: item['Bars'] for item in json.loads(Path(request['PriceSeriesPath']).read_text())}
    def label(symbol, decision):
        return price_label(series[symbol], decision, protocol['HorizonSessions'], protocol['RoundTripCostBps'], protocol['Boundaries'])
    for row in rows:
        if label(row['Symbol'], row['DecisionAt']) != row['Class']:
            raise ValueError('Independent return-label reconstruction disagrees with native output')
    operational = list(external)
    external_symbols = set(request['ExternalSymbols'])
    for fold in request['Folds']:
        fallback_file = args.external / ('Medium-' + fold['Id']) / 'technical-fallbacks.json'
        if not fallback_file.exists():
            continue
        for row in json.loads(fallback_file.read_text()):
            if row['Symbol'] in external_symbols:
                operational.append({'Symbol': row['Symbol'], 'DecisionAt': row['AsOf'], 'Class': label(row['Symbol'], row['AsOf']),
                                    'Technical': row['Probabilities'], 'Learned': row['Probabilities'], 'Mode': 'TechnicalOnlyFundamentalCoverage'})
    if len({(row['Symbol'], row['DecisionAt']) for row in operational}) != len(operational):
        raise ValueError('Duplicate operational predictions')
    scores = {name: paired.metrics(operational, name) for name in ('Technical', 'Learned')}
    result['RegisteredExternalOperational'] = {'rows': len(operational), 'technicalCoverageFallbackRows': len(operational) - len(external),
        'metrics': scores, 'logLossGain': 1 - scores['Learned']['LogLoss'] / scores['Technical']['LogLoss'],
        'brierGain': 1 - scores['Learned']['Brier'] / scores['Technical']['Brier'],
        'labelAudit': 'AllNativePairedClassesMatchedIndependentNextOpenNetReturnReconstruction'}
    for item in universe['issuers']:
        if item['cohort'] == 'External':
            result['ByAsset'][item['symbol']] = summarize([row for row in external if row['Symbol'] == item['symbol']])
    for sector in sorted({item['sector'] for item in universe['issuers']}):
        symbols = {item['symbol'] for item in universe['issuers'] if item['sector'] == sector}
        result['BySector'][sector] = summarize([row for row in external if row['Symbol'] in symbols])
    for fold in sorted({row['Fold'] for row in external}):
        result['ByFold'][fold] = summarize([row for row in external if row['Fold'] == fold])
    args.output.write_text(json.dumps(result, indent=2))
    print(json.dumps({key: result[key] for key in ('External', 'RegressionVsOriginal', 'ExpandedControlVsRegression')}, indent=2))

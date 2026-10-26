"""Audit expanded fitting coverage and separate fresh from previously examined external assets."""
import argparse
import collections
import datetime as dt
import importlib.util
import json
from pathlib import Path

spec = importlib.util.spec_from_file_location('macro_analysis', Path(__file__).with_name('analyze-macro-meta.py'))
macro_analysis = importlib.util.module_from_spec(spec); spec.loader.exec_module(macro_analysis)


def json_array(path):
    decoder = json.JSONDecoder()
    with path.open() as source:
        buffer = ''; position = 0; started = False
        while True:
            while position < len(buffer) and (buffer[position].isspace() or buffer[position] == ','):
                position += 1
            if not started and position < len(buffer):
                if buffer[position] != '[': raise ValueError('Expected a retained JSON array')
                position += 1; started = True; continue
            if position < len(buffer) and buffer[position] == ']': return
            try:
                value, end = decoder.raw_decode(buffer, position)
            except json.JSONDecodeError:
                more = source.read(262144)
                if not more: raise ValueError('Incomplete retained JSON evidence')
                buffer = buffer[position:] + more; position = 0; continue
            yield value; position = end
            if position >= 262144: buffer = buffer[position:]; position = 0


def registered_test_counts(plan):
    cutoff = dt.datetime.fromisoformat(plan['EvaluationCutoff'])
    first = dt.datetime.fromisoformat(plan['ObservationStart'])
    horizon = plan['Horizons'][0]['HorizonSessions']
    folds = [(dt.datetime.fromisoformat(fold['TestStart']), dt.datetime.fromisoformat(fold['TestEnd']))
             for fold in plan['Folds'] if not fold.get('IsOofHistoryOnly', False)]
    counts = {}
    for series in json.loads(Path(plan['PriceSeriesPath']).read_text()):
        bars = series['Bars']; count = 0
        for index in range(219, len(bars) - horizon):
            decision = dt.datetime.fromisoformat(bars[index]['AvailableAt'])
            known = dt.datetime.fromisoformat(bars[index + horizon]['AvailableAt'])
            if decision >= first and known <= cutoff and any(start <= decision < end for start, end in folds):
                count += 1
        counts[series['Symbol']] = count
    return counts


def analyze(base, meta, universe):
    plan = json.loads((base / 'plan.json').read_text())['Request']
    development = set(plan['DevelopmentSymbols']); external = set(plan['ExternalSymbols'])
    fresh = set(universe['freshExternalSymbols'])
    assert development == set(universe['developmentSymbols']) and not development & external and fresh <= external
    rows = json.loads((meta / 'observations.json').read_text())
    registered = registered_test_counts(plan)
    evaluation = {fold['Id'] for fold in plan['Folds'] if not fold.get('IsOofHistoryOnly', False)}
    assert {row['Fold'] for row in rows} == evaluation
    reference = macro_analysis.analyze(meta)
    groups = dict(Development=development, ExternalAll=external, FreshExternal=fresh, PreviouslyExaminedExternal=external - fresh)
    fields = dict(Technical='Technical', Fundamental='Fundamental', Macro='Macro', TwoExperts='TechnicalFundamental', ThreeExperts='TechnicalFundamentalMacro')
    results = {}
    for name, symbols in groups.items():
        eligible = [row for row in rows if row['Symbol'] in symbols]
        covered = [row for row in eligible if row['TechnicalFundamentalMacro'] is not None]
        registered_rows = sum(registered.get(symbol, 0) for symbol in symbols)
        results[name] = dict(Symbols=sorted(symbols), SymbolsWithPairedRows=sorted({row['Symbol'] for row in eligible}),
                             RegisteredPriceTestRows=registered_rows, BasePairedRows=len(eligible), CoveredRows=len(covered),
                             FundamentalCoverage=len(eligible) / registered_rows if registered_rows else 0,
                             EndToEndCoverage=len(covered) / registered_rows if registered_rows else 0,
                             Coverage=len(covered) / len(eligible) if eligible else 0,
                             Metrics={model: macro_analysis.metrics(covered, field) for model, field in fields.items()} if covered else None)
    support = []
    for fold in plan['Folds']:
        if fold.get('IsOofHistoryOnly', False): continue
        path = meta / fold['Id']; model = json.loads((path / 'three-expert.model.json').read_text())
        assert set(model['DevelopmentSymbols']) == development
        inputs = json.loads((path / 'meta-inputs.json').read_text())
        assert all(row['Input']['Technical']['Symbol'] in development for row in inputs)
        fitting = [row for row in inputs if row['Input']['Technical']['DecisionAt'] < model['CalibrationStart'] and row['LabelAvailableAt'] < model['CalibrationStart']]
        assert len(fitting) == sum(model['TrainingClassCounts'])
        dates = sorted({row['Input']['Technical']['DecisionAt'] for row in fitting})
        support.append(dict(Fold=fold['Id'], FittingRows=len(fitting), FittingDates=len(dates), FittingSymbols=sorted({row['Input']['Technical']['Symbol'] for row in fitting}), FirstFittingDecision=dates[0],
                            LastFittingDecision=dates[-1], InverseTemperature=model['InverseTemperature']))
    coverage = {}
    for row in json_array(base / 'feature-snapshots.json'):
        entry = coverage.setdefault(row['Symbol'], dict(SnapshotRows=0, FullyCoveredRows=0, FirstComplete=None, LastComplete=None))
        entry['SnapshotRows'] += 1
        if all(value is not None for value in row['Values']):
            entry['FullyCoveredRows'] += 1
            entry['FirstComplete'] = min(entry['FirstComplete'] or row['DecisionAt'], row['DecisionAt'])
            entry['LastComplete'] = max(entry['LastComplete'] or row['DecisionAt'], row['DecisionAt'])
    return dict(ObservationStart=plan['ObservationStart'], Cohorts=results, MetaFittingSupport=support,
                FundamentalFeatureCoverage=coverage, IndependentNativeMetricCheckAndBootstrap=reference,
                PredictiveValidation='NotEstablished', Promoted=False)


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    for name in ('base', 'meta', 'universe', 'output'): parser.add_argument(name, type=Path)
    args = parser.parse_args()
    result = analyze(args.base, args.meta, json.loads(args.universe.read_text()))
    with args.output.open('x') as handle: json.dump(result, handle, indent=2)
